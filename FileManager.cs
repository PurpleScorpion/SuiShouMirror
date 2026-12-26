using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

internal partial class Wizard {
    readonly Dictionary<string,FileManager> managers=new Dictionary<string,FileManager>();
    readonly Dictionary<string,Task<PhoneFiles>> fileDevices=new Dictionary<string,Task<PhoneFiles>>();
    bool TransferPolling {get{return managers.Values.Any(m=>m.NeedsConnection);}}
    // A restored queue owns a window even if the user never opened the file browser.
    // Only actual dialogs take precedence over new commands on the main window.
    bool CanOpenMainDialog(){
        var dialog=win.OwnedWindows.Cast<Window>().LastOrDefault(w=>w.IsVisible&&!managers.Values.Any(m=>m.Window==w));
        if(dialog!=null){dialog.Activate();return false;}
        return win.IsEnabled&&!quit&&!closed&&!removingAdb;
    }
    void OpenFiles(){
        if(selected!=null&&!selected.Info.Blocked)ConnectFiles(selected,true);
    }
    static string FileConnection(Phone p){return p.Id+"#"+p.Transport;}
    void UpdateFileDevices(Snapshot scan){
#if TEST
        if(!started)return;
#endif
        if(managers.Count==0&&!TransferHistory.Any)return;
        var connections=new HashSet<string>(scan.Phones.Where(p=>!p.Info.Blocked).Select(FileConnection));
        foreach(var key in fileDevices.Keys.Where(s=>!connections.Contains(s)).ToList())fileDevices.Remove(key);
        foreach(var fm in managers.Values.ToArray()){
            var mobile=fm.Mobile.Store as PhoneFiles;
            if(mobile==null)continue;
            if(!connections.Contains(mobile.Connection))fm.Disconnect();
            Task<PhoneFiles> stale;
            if(fm.Offline&&fileDevices.TryGetValue(mobile.Connection,out stale)&&stale.Status==TaskStatus.RanToCompletion&&stale.Result==mobile)
                fileDevices.Remove(mobile.Connection);
        }
        foreach(var p in scan.Phones.Where(p=>!p.Info.Blocked))ConnectFiles(p,false);
    }
    async void ConnectFiles(Phone device,bool show){
        string link=FileConnection(device);
        Task<PhoneFiles> found;
        if(!fileDevices.TryGetValue(link,out found)){
            found=Task.Run(()=>{var phone=new PhoneFiles(device);phone.Identify();return phone;});
            fileDevices.Add(link,found);
        }else if(!show&&!found.IsCompleted)return;
        try{
            var remote=await found;
            Task<PhoneFiles> current;
            if(quit||closed||!fileDevices.TryGetValue(link,out current)||current!=found||
                !snapshot.Phones.Any(p=>FileConnection(p)==link&&!p.Info.Blocked))return;
            string key=remote.DeviceKey,title=Model(device)+"   ·   "+DeviceAddress(device);
            FileManager fm;
            if(!managers.TryGetValue(key,out fm)){
                var history=new TransferHistory(key);
                if(!show&&!File.Exists(history.PathName))return;
                string local=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
                if(!Directory.Exists(local))local=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                fm=new FileManager(title,local,remote,PhoneFiles.Root,history);
                fm.Window.Owner=win;fm.Window.Icon=win.Icon;
                fm.Window.Closed+=delegate{managers.Remove(key);};
                managers.Add(key,fm);
            }else if(fm.Offline)fm.Reconnect(key,remote,title);
            if(!show)return;
            if(!fm.Window.IsVisible)fm.Window.Show();
            if(fm.Window.WindowState==WindowState.Minimized)fm.Window.WindowState=WindowState.Normal;
            fm.Window.Activate();
        }catch(Exception ex){
            if(found.IsFaulted)fileDevices.Remove(link);
            if(show)Note(L.T("Ui.FileManager.CouldntOpenFiles")+ex.GetBaseException().Message);
        }
    }
}

internal sealed partial class FileManager {
    public readonly Window Window;
    internal readonly Pane PC,Mobile;
    public sealed class Pane {
        public Border View;
        public FileStore Store;
        public string Folder,Root;
        public ListBox Entries;
        public bool Loading,Ready;
        sealed class Location {
            public string Anchor;
            public int Offset;
            public string[] Selection;
        }
        readonly Dictionary<string,Location> locations=new Dictionary<string,Location>(StringComparer.Ordinal);
        internal static ScrollViewer Scroller(DependencyObject parent){
            if(parent is ScrollViewer)return (ScrollViewer)parent;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
                var child=Scroller(VisualTreeHelper.GetChild(parent,i));
                if(child!=null)return child;
            }
            return null;
        }
        public void Remember(){
            if(!Ready)return;
            var scroll=Scroller(Entries);
            int offset=scroll==null?0:(int)scroll.VerticalOffset;
            if(locations.Count>=128&&!locations.ContainsKey(Folder))locations.Remove(locations.Keys.First());
            locations[Folder]=new Location{Offset=offset,Anchor=offset<Entries.Items.Count?((FileItem)Entries.Items[offset]).Path:null,
                Selection=Selection.Select(i=>i.Path).ToArray()};
        }
        public void Restore(List<FileItem> items,string previous){
            Location saved;
            locations.TryGetValue(Folder,out saved);
            int offset=0;
            var child=items.FirstOrDefault(i=>i.Folder&&i.Path==previous);
            if(saved!=null){
                int at=items.FindIndex(i=>i.Path==saved.Anchor);
                offset=at<0?saved.Offset:at;
                var keys=new HashSet<string>(saved.Selection);
                Entries.SelectedItems.Clear();
                foreach(var i in items.Where(i=>keys.Contains(i.Path)))Entries.SelectedItems.Add(i);
            }
            if(child!=null&&!Entries.SelectedItems.Contains(child))Entries.SelectedItem=child;
            Entries.UpdateLayout();
            var viewer=Scroller(Entries);
            if(viewer!=null)viewer.ScrollToVerticalOffset(offset);
            if(child!=null){
                Entries.UpdateLayout();
                if(viewer==null||items.IndexOf(child)<viewer.VerticalOffset||
                   items.IndexOf(child)>=viewer.VerticalOffset+viewer.ViewportHeight)Entries.ScrollIntoView(child);
            }
        }
        public T Get<T>(string id) where T:FrameworkElement{return (T)View.FindName(id);}
        public Button Button(string name){return Get<Button>(name);}
        public List<FileItem> Selection {get{return Entries.SelectedItems.Cast<FileItem>().ToList();}}
    }
    readonly CancellationTokenSource life=new CancellationTokenSource();
    CancellationTokenSource active;
    Action accept,refreshPrompt;
    Func<string> resultText;
    Pane dragging;
    List<FileItem> dragged;
    bool closing;
    T Get<T>(string id) where T:FrameworkElement{return (T)Window.FindName(id);}
    Button B(string id){return Get<Button>(id);}
    bool Busy {get{return active!=null||accept!=null||life.IsCancellationRequested;}}
    public FileManager(string title,string local,FileStore remote,string root,TransferHistory history=null){
        journal=history;
        using(var stream=Bridge.Resource("files.xaml"))Window=L.Load(stream);
        Window.MaxHeight=SystemParameters.WorkArea.Height;Window.MaxWidth=SystemParameters.WorkArea.Width;
        Window.MinHeight=Math.Min(Window.MinHeight,Window.MaxHeight);Window.MinWidth=Math.Min(Window.MinWidth,Window.MaxWidth);
        Window.Title=L.T("Ui.FileManager.Files")+title;
        Get<TextBlock>("PhoneName").Text=title;
        PC=Create(new LocalFiles(),local,false);
        Mobile=Create(remote,root,true);
        Window.SourceInitialized+=delegate{
            var source=(System.Windows.Interop.HwndSource)PresentationSource.FromVisual(Window);
            if(source!=null)source.AddHook(DeviceChange);
        };
        restoring=true;SetupQueue();restoring=false;
        B("Dismiss").Click+=delegate{Dismiss();};
        B("Accept").Click+=delegate{Confirm();};
        Window.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(accept!=null&&(e.Key==Key.Escape||e.Key==Key.Enter)){
                e.Handled=true;
                if(e.Key==Key.Escape)Dismiss();
                else if(Get<TextBox>("Input").IsVisible||B("Accept").IsKeyboardFocused)Confirm();
            }
        };
        Window.Loaded+=delegate{
            if(jobs.Count==0)Status(L.T("Ui.FileManager.Ready"),L.T("Ui.FileManager.DoubleClickAFolderToOpen"));
            else PaintQueue();
            Load(PC,local);Load(Mobile,root);
        };
        Window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
            if((active!=null||batch!=null)&&!Window.Dispatcher.HasShutdownStarted){
                e.Cancel=true;closing=true;
                Window.Dispatcher.BeginInvoke((Action)Suspend);return;
            }
        };
        Window.Closed+=delegate{timer.Stop();Persist();life.Cancel();};
        Restore();
    }
    void Status(string title,string detail,bool error=false){
        resultText=null;
        Get<Grid>("Counts").Visibility=Get<Grid>("Metrics").Visibility=Visibility.Collapsed;
        Get<TextBlock>("Status").Visibility=Get<TextBlock>("Detail").Visibility=Visibility.Visible;
        var label=Get<TextBlock>("Status");
        label.Text=title;label.Foreground=error?Brushes.PeachPuff:Brushes.White;
        var line=Get<TextBlock>("Detail");line.Text=detail;line.ToolTip=detail;
    }
    void Dismiss(){
        accept=refreshPrompt=null;Get<Grid>("Overlay").Visibility=Visibility.Collapsed;
        Get<Grid>("Panes").IsEnabled=true;
    }
    void Confirm(){var run=accept;Dismiss();if(run!=null)run();}
    void Prompt(Func<string> title,Func<string> body,string value,string actionKey,Action<string> callback){
        if(Busy)return;
        var input=Get<TextBox>("Input");
        input.Text=value??"";input.Visibility=value==null?Visibility.Collapsed:Visibility.Visible;
        refreshPrompt=()=>{
            Get<TextBlock>("PromptTitle").Text=title();Get<TextBlock>("PromptBody").Text=body();
            B("Accept").Content=L.T(actionKey);
            if(actionKey=="Ui.FileManager.Create"&&input.Text==value){
                value=L.T("Ui.Files.NewFolder");input.Text=value;input.SelectAll();
            }
        };
        refreshPrompt();
        B("Accept").Background=value==null?Brushes.Firebrick:Brushes.Teal;
        Get<Grid>("Panes").IsEnabled=false;Get<Grid>("Overlay").Visibility=Visibility.Visible;
        accept=()=>callback(input.Text);
        if(value==null)B("Dismiss").Focus();else{input.Focus();input.SelectAll();}
    }
    Pane Create(FileStore store,string root,bool mobile){
        var p=new Pane{View=(Border)((DataTemplate)Window.Resources["Pane"]).LoadContent(),Store=store,Folder=root,Root=root};
        Grid.SetColumn(p.View,mobile?2:0);Get<Grid>("Panes").Children.Add(p.View);
        p.Entries=p.Get<ListBox>("Entries");
        if(mobile)p.Get<System.Windows.Shapes.Path>("Device").Data=Geometry.Parse("M6 1 H17 Q19 1 19 3 V20 Q19 22 17 22 H6 Q4 22 4 20 V3 Q4 1 6 1 Z M10 18 H13");
        p.Button("Send").Click+=delegate{SendSelection(p);};
        p.Button("Refresh").Click+=delegate{Load(p,p.Folder);};
        p.Button("Up").Click+=delegate{GoUp(p);};
        p.Button("Create").Click+=delegate{Edit(p,true);};
        p.Button("Rename").Click+=delegate{Edit(p,false);};
        p.Button("Delete").Click+=delegate{Remove(p);};
        var address=p.Get<TextBox>("Address");
        address.KeyDown+=delegate(object s,KeyEventArgs e){
            if(e.Key==Key.Enter){e.Handled=true;Load(p,address.Text);}
            if(e.Key==Key.Escape)address.Text=p.Folder;
        };
        p.Entries.SelectionChanged+=delegate{Update(p);};
        p.Entries.MouseDoubleClick+=delegate(object s,MouseButtonEventArgs e){
            if(e.ChangedButton==MouseButton.Left&&Row(p,e.OriginalSource)!=null)Enter(p);
        };
        p.Entries.KeyDown+=delegate(object s,KeyEventArgs e){
            if(e.Key==Key.Return)Enter(p);
            else if(e.Key==Key.Back)GoUp(p);
            else if(e.Key==Key.Delete)Remove(p);
            else if(e.Key==Key.F2)Edit(p,false);
            else if(e.Key==Key.F5)Load(p,p.Folder);
            else return;
            e.Handled=true;
        };
        p.View.PreviewKeyDown+=delegate(object s,KeyEventArgs e){
            if((e.SystemKey==Key.Up||e.SystemKey==Key.Left)&&(Keyboard.Modifiers&ModifierKeys.Alt)!=0){GoUp(p);e.Handled=true;}
        };
        p.View.PreviewMouseDown+=delegate(object s,MouseButtonEventArgs e){
            if(e.ChangedButton==MouseButton.XButton1){GoUp(p);e.Handled=true;}
        };
        LabelPane(p,mobile);
        BindDrag(p);
        return p;
    }
    void LabelPane(Pane p,bool mobile){
        string root=p.Root;
        var store=p.Store;
        p.Get<StackPanel>("Places").Children.Clear();
        p.Get<TextBlock>("Label").Text=mobile?L.T("Ui.FileManager.PhoneStorage"):L.T("Ui.FileManager.ThisPC");
        p.Button("Send").Content=mobile?L.T("Ui.FileManager.SendToPC"):L.T("Ui.FileManager.SendToPhone");
        p.Get<TextBlock>("DropText").Text=mobile?L.T("Ui.FileManager.DropToCopyToPhone"):L.T("Ui.FileManager.DropToCopyToPC");
        p.Button("Send").ToolTip=mobile?L.T("Ui.FileManager.YouCanAlsoDragToThe"):L.T("Ui.FileManager.YouCanAlsoDragToThe2");
        if(mobile){
            Place(p,L.T("Ui.FileManager.Root"),()=>Load(p,root));
            foreach(string path in new[]{"Download","DCIM","Pictures","Movies"}){
                string child=store.Child(root,path);
                Place(p,path=="Download"?L.T("Ui.FileManager.Downloads"):path=="DCIM"?L.T("Ui.FileManager.Camera"):path=="Pictures"?L.T("Ui.FileManager.Pictures"):L.T("Ui.FileManager.Videos"),()=>Load(p,child));
            }
        }else{
            Place(p,L.T("Ui.FileManager.Drives"),()=>Load(p,""));
            Place(p,L.T("Ui.FileManager.Desktop"),()=>Load(p,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)));
            Place(p,L.T("Ui.FileManager.Downloads"),()=>Load(p,root));
            Place(p,L.T("Ui.FileManager.Documents"),()=>Load(p,Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
            Place(p,L.T("Ui.FileManager.OpenFolder"),delegate{
                if(!p.Ready||p.Folder=="")return;
                try{Process.Start("explorer.exe","\""+p.Folder+"\"");}catch(Exception ex){Status(L.T("Ui.FileManager.CantOpenFolder"),ex.Message,true);}
            });
        }
    }
    internal void LanguageChanged(string oldCode){
        Window.Title=L.T("Ui.FileManager.Files")+Get<TextBlock>("PhoneName").Text;
        foreach(var p in new[]{PC,Mobile}){
            LabelPane(p,p==Mobile);Update(p);
            var empty=p.Get<TextBlock>("Empty");
            empty.Text=L.Relabel(oldCode,empty.Text);
            if(p==PC&&p.Folder==""){
                var address=p.Get<TextBox>("Address");
                if(L.Relabel(oldCode,address.Text)==L.T("Ui.FileManager.ThisPC"))address.Text=L.T("Ui.FileManager.ThisPC");
            }
            p.Entries.Items.Refresh();
        }
        foreach(var j in jobs.Concat(recent)){
            j.Direction=j.Stage!=null?L.T("Ui.FileManager.PhoneFileExplorer"):
                (j.Target==Mobile.Store?L.T("Ui.FileManager.PCPhone"):L.T("Ui.FileManager.PhonePC"))+"    ·    "+j.Parent;
            j.Error=L.Diagnostic(j.Error);
            j.Refresh();
        }
        if(refreshPrompt!=null)refreshPrompt();
        var status=Get<TextBlock>("Status");
        status.Text=resultText==null?L.Relabel(oldCode,status.Text):resultText();
        var detail=Get<TextBlock>("Detail");
        detail.Text=L.Diagnostic(detail.Text);detail.ToolTip=detail.Text;
        planningError=L.Diagnostic(planningError);saveError=L.Diagnostic(saveError);
        B("QueueButton").Content=L.T("Ui.Files.Transfers")+(jobs.Count>0?"  "+jobs.Count:"");
        if(active!=null)B("Cancel").Content=L.T("Ui.Files.CancelTransfer");
        Get<TextBlock>("ModeHint").Text=Limit==1?L.T("Ui.FileManager.OneFileAtATimeActive"):L.T("Ui.FileManager.UpTo3FilesAtOnce");
        if(showing)ViewHistory(past);
        else if(batch!=null||jobs.Any(j=>j.ActiveRecord))PaintQueue();
    }
    void Place(Pane p,string text,Action action){
        var btn=new Button{Content=text,Background=Brushes.Transparent,Padding=new Thickness(L.Chinese?8:5,5,L.Chinese?8:5,5)};
        btn.Click+=delegate{action();};
        p.Get<StackPanel>("Places").Children.Add(btn);
    }
    void GoUp(Pane p){
        if(p==Mobile&&p.Store is PhoneFiles){
            if(p.Folder!=p.Root)Load(p,p.Folder.Substring(0,p.Folder.LastIndexOf('/')));
        }else if(p.Folder!=""){
            var parent=Directory.GetParent(p.Folder);
            Load(p,parent==null?"":parent.FullName);
        }
    }
    internal void Enter(Pane p){
        var item=p.Entries.SelectedItem as FileItem;
        if(item!=null&&item.Folder)Load(p,item.Path);
    }
    void Update(Pane p){
        bool ok=p.Ready&&p.Folder!=""&&!p.Loading;
        int count=p.Entries.SelectedItems.Count;
        p.Get<TextBlock>("Count").Text=p.Loading?L.T("Ui.FileManager.Loading"):count==0?L.F("Ui.FileManager.Items",p.Entries.Items.Count):L.F("Ui.FileManager.Selected",count);
        p.Button("Create").IsEnabled=ok&&batch==null;
        p.Button("Rename").IsEnabled=ok&&count==1&&batch==null;
        p.Button("Delete").IsEnabled=ok&&count>0&&batch==null;
        p.Button("Up").IsEnabled=!p.Loading&&p.Folder!=""&&(p!=Mobile||p.Folder!=p.Root);
        p.Button("Send").IsEnabled=ok&&count>0&&CanReceive(p==PC?Mobile:PC);
    }
    bool CanReceive(Pane p){return p!=null&&p.Ready&&p.Folder!=""&&!p.Loading&&!Busy&&!planning&&!staging&&!closing&&!offline&&(batch==null||!batch.IsCancellationRequested);}
    IntPtr DeviceChange(IntPtr hwnd,int message,IntPtr change,IntPtr info,ref bool handled){
        // WM_DEVICECHANGE: arrival / removal of a drive while the disk list is open.
        if(message==0x219&&(change.ToInt64()==0x8000||change.ToInt64()==0x8004))
            Window.Dispatcher.BeginInvoke((Action)(()=>{
                if(!life.IsCancellationRequested&&PC.Ready&&PC.Folder=="")Load(PC,"");
            }));
        return IntPtr.Zero;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool GetVolumeNameForVolumeMountPoint(string root,System.Text.StringBuilder name,int capacity);
    static int HiddenDrives(){
        const string key=@"\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
        int mask=0;
        foreach(string hive in new[]{"HKEY_CURRENT_USER","HKEY_LOCAL_MACHINE"})
            foreach(string policy in new[]{"NoDrives","NoViewOnDrive"}){
                object value=Microsoft.Win32.Registry.GetValue(hive+key,policy,0);
                if(value is int)mask|=(int)value;
            }
        return mask;
    }
    internal static FileItem Disk(string root,DriveType type,int hidden,Func<bool> accessible){
        if((type!=DriveType.Fixed&&type!=DriveType.Removable)||(hidden&(1<<(char.ToUpperInvariant(root[0])-'A')))!=0||!accessible())return null;
        return new FileItem{Folder=true,DriveLabel=type==DriveType.Removable?"Ui.FileManager.RemovableDrive":"Ui.FileManager.LocalDisk",Path=root};
    }
    internal static List<FileItem> Disks(){
        var result=new List<FileItem>();
        int hidden=HiddenDrives();
        foreach(var drive in DriveInfo.GetDrives()){
            try{
                var item=Disk(drive.Name,drive.DriveType,hidden,()=>{
                    var volume=new System.Text.StringBuilder(64);
                    if(!drive.IsReady||!GetVolumeNameForVolumeMountPoint(drive.Name,volume,volume.Capacity))return false;
                    using(var entries=Directory.EnumerateFileSystemEntries(drive.Name).GetEnumerator())entries.MoveNext();
                    return true;
                });
                if(item!=null)result.Add(item);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return result;
    }
    async void Load(Pane p,string path){
        if(Busy||p.Loading)return;
        p.Loading=true;
        var empty=p.Get<TextBlock>("Empty");var address=p.Get<TextBox>("Address");
        try{
            if(p==Mobile){
                path=path.TrimEnd('/');
                if(p.Store is PhoneFiles)PhoneFiles.Quote(path);
            }else if(path!=""){
                if(path.Length<3||!char.IsLetter(path[0])||path[1]!=':'||(path[2]!='\\'&&path[2]!='/')||path.IndexOf('"')>=0)
                    throw new IOException(L.T("Ui.FileManager.EnterAFullFolderPathOn"));
                path=Path.GetFullPath(path);
            }
            p.View.IsEnabled=false;
            Update(PC);Update(Mobile);
            if(!p.Ready){empty.Visibility=Visibility.Visible;empty.Text=L.T("Ui.FileManager.LoadingFiles");}
            var items=await Task.Run(()=>p==PC&&path==""?Disks():p.Store.List(path,life.Token));
            if(life.IsCancellationRequested)return;
            p.Remember();
            string previous=p.Ready?p.Folder:null;
            p.Folder=path;p.Ready=true;
            var ordered=items.Where(i=>!System.Text.RegularExpressions.Regex.IsMatch(i.Name,@"^\.ssm-r-[0-9a-f]{32}\.part$")).OrderByDescending(x=>x.Folder).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
            p.Entries.ItemsSource=ordered;
            p.Restore(ordered,previous);
            empty.Text=p==PC&&path==""?L.T("Ui.FileManager.NoLocalDrivesAvailableRefreshTo"):L.T("Ui.FileManager.EmptyFolderDropFilesOrFolders");
            empty.Visibility=items.Count==0?Visibility.Visible:Visibility.Collapsed;
        }catch(Exception ex){
            Status(L.T("Ui.FileManager.CantOpenFolder"),ex.GetBaseException().Message,true);
            if(!p.Ready||path==p.Folder){
                p.Ready=false;p.Entries.ItemsSource=null;
                empty.Visibility=Visibility.Visible;empty.Text=L.T("Ui.FileManager.CouldntLoadCheckTheConnectionAnd");
            }
        }finally{
            address.Text=p.Folder==""?L.T("Ui.FileManager.ThisPC"):p.Folder;
            address.CaretIndex=address.Text.Length;address.ScrollToHorizontalOffset(double.MaxValue);
            p.Loading=false;p.View.IsEnabled=true;Update(PC);Update(Mobile);
        }
    }
    void Edit(Pane p,bool create){
        if(batch!=null||!CanReceive(p)||(!create&&p.Selection.Count!=1))return;
        var item=create?null:p.Selection[0];
        Prompt(()=>create?L.T("Ui.Files.NewFolder"):L.T("Ui.Files.Rename"),()=>p.Folder,create?L.T("Ui.Files.NewFolder"):item.Name,create?"Ui.FileManager.Create":"Ui.Tray.Save",name=>{
            if(!create&&item.Name==name)return;
            Execute(p,L.T("Ui.FileManager.Saving"),token=>{
                FileStore.Validate(name);
                string dest=p.Store.Child(p.Folder,name);
                if(create)p.Store.Make(dest,token);
                else p.Store.Move(item.Path,dest,item.Folder,false,token);
            },()=>L.T("Ui.FileManager.Saved")+name);
        });
    }
    void Remove(Pane p){
        if(batch!=null||!CanReceive(p)||p.Selection.Count==0)return;
        var items=p.Selection;
        Prompt(()=>L.F("Ui.FileManager.PermanentlyDeleteTheSelection",items.Count),()=>(p==Mobile?L.T("Ui.FileManager.Phone"):L.T("Ui.FileManager.PC"))+p.Folder+"\n"+
            L.T("Ui.FileManager.ThisActionAlsoDeletesTheContents")+string.Join(L.Chinese?"、":", ",items.Take(3).Select(e=>e.Name)),null,"Ui.FileManager.DeletePermanently",
            _=>Execute(p,L.T("Ui.FileManager.Deleting"),token=>{
                foreach(var item in items){token.ThrowIfCancellationRequested();p.Store.Delete(item.Path,item.Folder,token);}
            },()=>L.F("Ui.FileManager.Deleted",items.Count)));
    }
    void SendSelection(Pane p){
        if(CanReceive(p)&&p.Selection.Count>0)Send(p.Store,p.Selection,p==PC?Mobile:PC);
    }
    void Send(FileStore source,List<FileItem> items,Pane destination){
        if(!CanReceive(destination)||items.Count==0)return;
        var policy=Get<RadioButton>("Skip").IsChecked==true?Conflict.Skip:
            Get<RadioButton>("Replace").IsChecked==true?Conflict.Replace:Conflict.Keep;
        Enqueue(source,items,destination.Store,destination.Folder,policy);
    }
    void Begin(string title){
        active=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        Get<Grid>("Panes").IsEnabled=false;Get<Border>("Policy").IsEnabled=false;
        B("Cancel").Content=L.T("Ui.Files.CancelTransfer");B("Cancel").Visibility=Visibility.Visible;B("QueueButton").IsEnabled=false;
        SyncHistoryActions();
        var bar=Get<ProgressBar>("Progress");
        bar.IsIndeterminate=true;bar.Visibility=Visibility.Visible;
        Status(title,L.T("Ui.FileManager.Preparing"));
    }
    void End(){
        active.Dispose();active=null;
        B("Cancel").Visibility=Get<ProgressBar>("Progress").Visibility=Visibility.Collapsed;
        Get<Grid>("Panes").IsEnabled=true;Get<Border>("Policy").IsEnabled=true;B("QueueButton").IsEnabled=true;
        SyncHistoryActions();
        Update(PC);Update(Mobile);
        if(closing)Window.Close();
    }
    async void Execute(Pane destination,string title,Action<CancellationToken> work,Func<string> done){
        if(Busy)return;
        Begin(title);
        var folder=destination.Folder;
        try{
            await Task.Run(()=>work(active.Token));
            Status(done(),folder);resultText=done;
        }catch(OperationCanceledException){Status(L.T("Ui.FileManager.Canceled"),L.T("Ui.FileManager.CompletedItemsWillBeKept"));}
        catch(Exception ex){
            Status(L.T("Ui.FileManager.CouldntFinish"),ex.GetBaseException().Message,true);
        }finally{
            End();
            if(!closing&&!life.IsCancellationRequested){
                Load(destination,folder);
            }
        }
    }
    static ListBoxItem Row(Pane p,object origin){
        var element=origin as DependencyObject;
        return element==null?null:ItemsControl.ContainerFromElement(p.Entries,element) as ListBoxItem;
    }
    void BindDrag(Pane p){
        Point? start=null;ListBoxItem pressed=null;
        p.Entries.PreviewMouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){
            pressed=Row(p,e.OriginalSource);
            start=pressed!=null&&e.ClickCount==1&&p.Folder!=""?(Point?)e.GetPosition(p.Entries):null;
            if(start.HasValue&&pressed.IsSelected&&p.Selection.Count>1&&Keyboard.Modifiers==ModifierKeys.None){
                e.Handled=true;pressed.CaptureMouse();
            }
        };
        p.Entries.PreviewMouseLeftButtonUp+=delegate{
            if(pressed!=null&&pressed.IsMouseCaptured){
                pressed.ReleaseMouseCapture();
                if(start.HasValue)p.Entries.SelectedItem=pressed.DataContext;
            }
            start=null;pressed=null;
        };
        p.Entries.PreviewMouseMove+=delegate(object s,MouseEventArgs e){
            if(dragging!=null||!start.HasValue||e.LeftButton!=MouseButtonState.Pressed||!CanReceive(p))return;
            Vector delta=e.GetPosition(p.Entries)-start.Value;
            if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            start=null;
            if(pressed==null||!pressed.IsSelected)return;
            pressed=null;Mouse.Capture(null);
            dragging=p;dragged=p.Selection;
            try{
                if(p==PC)DragDrop.DoDragDrop(p.Entries,new DataObject(DataFormats.FileDrop,dragged.Select(x=>x.Path).ToArray()),DragDropEffects.Copy);
                else FileDrag.Start(()=>Export(dragged));
            }catch(Exception ex){Status(L.T("Ui.FileManager.DragAndDropFailed"),ex.GetBaseException().Message,true);}
            finally{
                dragging=null;dragged=null;
                foreach(var pane in new[]{PC,Mobile})pane.Get<Border>("DropHint").Visibility=Visibility.Collapsed;
            }
        };
        DragEventHandler preview=delegate(object s,DragEventArgs e){
            bool allow=CanReceive(p)&&(e.AllowedEffects&DragDropEffects.Copy)!=0&&
                (dragging!=null?dragging!=p:p==Mobile&&e.Data.GetDataPresent(DataFormats.FileDrop));
            e.Effects=allow?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;
            p.Get<Border>("DropHint").Visibility=allow?Visibility.Visible:Visibility.Collapsed;
        };
        p.Entries.DragEnter+=preview;p.Entries.DragOver+=preview;
        p.Entries.DragLeave+=delegate{p.Get<Border>("DropHint").Visibility=Visibility.Collapsed;};
        p.Entries.Drop+=delegate(object sender,DragEventArgs e){
            preview(sender,e);p.Get<Border>("DropHint").Visibility=Visibility.Collapsed;
            if(e.Effects!=DragDropEffects.Copy)return;
            if(dragging!=null){Send(dragging.Store,dragged,p);return;}
            try{
                var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(paths!=null)Send(PC.Store,paths.Select(LocalFiles.Item).ToList(),p);
            }catch(Exception ex){e.Effects=DragDropEffects.None;Status(L.T("Ui.FileManager.CouldntReadTheDroppedFiles"),ex.Message,true);}
        };
    }
    internal string[] Export(List<FileItem> items){
        if(Busy||batch!=null||jobs.Any(j=>j.ActiveRecord||j.Status==JobStatus.Removing)){
            Status(L.T("Ui.FileManager.FinishTheCurrentTransferFirst"),L.T("Ui.FileManager.YouCanAlsoDragFilesTo"));return null;
        }
        string folder=FileDrag.StagingFolder();
        staging=true;bool delivered=false;
        try{
            var frame=new DispatcherFrame();
            exportFrame=frame;
            Enqueue(Mobile.Store,items,PC.Store,folder,Conflict.Keep);
            if(batch!=null)Dispatcher.PushFrame(frame);
            if(batch!=null||planningError!=null||jobs.Any(j=>j.Status!=JobStatus.Done)){
                ShowQueue(true);return null;
            }
            Status(L.T("Ui.FileManager.FilesReady"),L.T("Ui.FileManager.FinishCopyingInFileExplorer"));
            string[] result=Directory.GetFileSystemEntries(folder);
            delivered=true;
            foreach(var job in jobs){job.Stage=null;job.Refresh();}
            Persist();
            return result;
        }catch(Exception ex){Status(L.T("Ui.FileManager.DragAndDropFailed"),ex.GetBaseException().Message,true);return null;}
        finally{
            exportFrame=null;staging=false;SyncHistoryActions();
            if(delivered||!jobs.Any(j=>j.Stage==folder&&j.Status!=JobStatus.Canceled))FileDrag.ScheduleCleanup(folder);
            Update(PC);Update(Mobile);
        }
    }
}
