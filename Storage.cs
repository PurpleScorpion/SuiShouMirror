using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Interop;
using System.Threading.Tasks;

internal partial class Wizard {
    bool removalOpen,removingAdb;
    static AppPrompt AdbRemovalPrompt(bool shared){
        string message=L.T("Ui.Adb.Detail");
        if(shared)message+="\n"+L.T("Ui.Adb.Shared");
        return new AppPrompt(PromptKind.RemoveAdb,message);
    }
    bool CanRemoveAdb(){
        var other=win.OwnedWindows.Cast<Window>().LastOrDefault(w=>w.IsVisible);
        if(other==null&&!Projecting&&!busy&&transfer==null&&managers.Count==0)return true;
        new AppPrompt(PromptKind.AdbBusy,L.T("Ui.Adb.BusyDetail")).Show(other??win);
        return false;
    }
    async void RequestAdbRemoval(){
        if(removalOpen||quit||closed||Installation.Installed)return;
        removalOpen=true;
        try{
            if(!CanRemoveAdb()||AdbRemovalPrompt(Installation.Root!="").Show(win)!=PromptChoice.Accept)return;
            if(quit||closed||!CanRemoveAdb())return;
            // Keep the application mutex until the private server and its files
            // are gone. A disposed AdbSession must never be reused in this app.
            removingAdb=true;
            poll.Stop();watch.Stop();Lock(true);win.IsEnabled=false;
            Note(L.T("Ui.Adb.Removing"),false);
            Exception failure=null;
            try{
                await Task.Run(()=>{
                    Bridge.Server.Dispose();
                    Removal.RemoveAdb();
                });
            }catch(Exception ex){failure=ex;}
            if(closed||quit)return;
            win.IsEnabled=true;
            if(failure==null)new AppPrompt(PromptKind.AdbRemoved,L.T("Ui.Adb.Done")).Show(win);
            else new AppPrompt(PromptKind.AdbFailed,L.F("Ui.Adb.FailedDetail",failure.Message)).Show(win);
        }finally{
            removalOpen=false;
            if(removingAdb){removingAdb=false;ExitTray();}
        }
    }
    void RequestRemoval(){
        if(removalOpen||quit||closed)return;
        removalOpen=true;
        try{
            var modal=win.OwnedWindows.Cast<Window>().LastOrDefault(w=>w.IsVisible);
            if(modal!=null||Projecting||busy||transfer!=null){
                new AppPrompt(PromptKind.RemovalInfo,L.T("Ui.Storage.FinishMirroringDownloadsAndAnyOther")).Show(modal??win);
                return;
            }
            if(QueueRemoval(win))ExitTray();
        }catch(Exception e){new AppPrompt(PromptKind.RemovalError,e.GetBaseException().Message).Show(win);}
        finally{removalOpen=false;}
    }
    static bool QueueRemoval(Window owner){
        string active=Installation.Active;
        if(!Profile.Same(active,Installation.Self)){
            string message=Installation.Installed?L.T("Ui.Storage.UninstallThisVersionInControlPanel"):
                L.T("Ui.Storage.ThisIsThePortableVersionRight");
            new AppPrompt(PromptKind.RemovalInfo,message).Show(owner);
            return false;
        }
        var plan=new Removal(Path.GetTempPath());
        var prompt=new AppPrompt(PromptKind.Uninstall,plan.Locations);
        if(prompt.Show(owner)!=PromptChoice.Accept)return false;
        string digest=Installation.Digest(active);
        if(digest!=Installation.Get("File:"+Path.GetFileName(active)))throw new IOException(L.T("Ui.Storage.TheExecutableDoesntMatchTheInstallation"));
        // The installed image stays locked until the main process exits. Pass the confirmed
        // target through the child process's stdin, then let it wait for the application mutex.
        string copy=Path.Combine(Path.GetTempPath(),"SuiShouMirror-Uninstall-"+Guid.NewGuid().ToString("N")+".exe");
        File.Copy(active,copy,false);
        using(var worker=Process.Start(new ProcessStartInfo(copy,"--remove-confirm"){
            WorkingDirectory=Path.GetTempPath(),UseShellExecute=false,RedirectStandardInput=true,CreateNoWindow=true
        })){
            if(worker==null)throw new IOException(L.T("Ui.Storage.CouldntStartTheUninstaller"));
            using(var input=worker.StandardInput.BaseStream){
                var data=System.Text.Encoding.UTF8.GetBytes(active+"\n"+digest+"\n"+LocalPid+"\n"+(prompt.Purge?"purge":"keep")+"\n"+plan.Fingerprint);
                input.Write(data,0,data.Length);
            }
        }
        return true;
    }
    // Keep the mutex through confirmation and disk changes, never through the result dialog.
    static int RunRemoval(System.Threading.Mutex gate,Func<string> operation){
        string status;
        bool failed=false;
        try{status=operation();}
        catch(Exception e){status=e.GetBaseException().Message;failed=true;}
        finally{gate.ReleaseMutex();}
        if(status!=null)new AppPrompt(failed?PromptKind.RemovalError:PromptKind.Removed,status).Show(null);
        return failed?1:0;
    }
    static string FinishRemoval(){
        string active=Installation.Active;
        int parent;
        string choice;
        var plan=new Removal(Path.GetTempPath());
        using(var input=new StreamReader(Console.OpenStandardInput(),System.Text.Encoding.UTF8)){
            if(!Console.IsInputRedirected||!File.Exists(active)||Profile.Same(active,Installation.Self)||
               !Profile.Same(input.ReadLine(),active)||input.ReadLine()!=Installation.Digest(Installation.Self)||
               !int.TryParse(input.ReadLine(),out parent)||parent<=0||
               !new[]{"purge","keep"}.Contains(choice=input.ReadLine())||input.ReadLine()!=plan.Fingerprint)
                throw new IOException(L.T("Ui.Storage.NoConfirmedUninstallRequestFoundTry"));
        }
        // Releasing the mutex can precede Windows unlocking the executable.
        try{
            using(var caller=Process.GetProcessById(parent))
                if(!caller.WaitForExit(10000))throw new IOException(L.T("Ui.Storage.TheAppIsStillClosingTry"));
        }catch(ArgumentException){ /* Already exited. */ }
        if(Installation.Digest(active)!=Installation.Digest(Installation.Self))
            throw new IOException(L.T("Ui.Storage.TheInstalledVersionChangedTryUninstalling"));
        return plan.Run(active,choice=="purge");
    }
    static void ReleaseWorker(){
        if(!Removal.IsWorker(Installation.Self)||!Profile.Same(Installation.Here,Path.GetTempPath().TrimEnd('\\')))return;
        try{
            // Fixed script, no paths or commands interpolated into its source.
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoLogo -NoProfile -NonInteractive -Command -"){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                WorkingDirectory=Path.GetTempPath()
            };
            info.EnvironmentVariables["SSM_WORKER_PID"]=LocalPid.ToString();
            info.EnvironmentVariables["SSM_WORKER_NAME"]=Path.GetFileName(Installation.Self);
            info.EnvironmentVariables["SSM_WORKER_HASH"]=Installation.Digest(Installation.Self);
            using(var source=Bridge.Resource("remove-worker.ps1"))
            using(var worker=Process.Start(info))
            using(var input=worker.StandardInput.BaseStream){
                source.CopyTo(input);input.WriteByte(10);input.WriteByte(10);
            }
        }catch(Exception){
            new AppPrompt(PromptKind.RemovalInfo,L.T("Ui.Storage.WindowsCouldntDeleteThisTemporaryUninstaller")+Installation.Self).Show(null);
        }
    }
    static Button SmallAction(string title,Action action=null,bool primary=false){
        var b=Btn(title,action,primary);
        b.MinHeight=32;b.FontSize=13;b.Padding=new Thickness(11,5,11,5);
        return b;
    }
    void OpenProfileFolder(){
        string current=Path.GetDirectoryName(memoryPath);
        Directory.CreateDirectory(current);
        Process.Start(new ProcessStartInfo(current){UseShellExecute=true,Verb="open"});
    }
    FrameworkElement ConfigCard(Window owner){
        string current=Path.GetDirectoryName(memoryPath),target=current;
        var area=new StackPanel();
        var heading=new DockPanel();
        var reset=SmallAction(L.T("Ui.Storage.UseDefault"));
        reset.Background=Brushes.Transparent;reset.MinHeight=23;reset.Padding=new Thickness(2,0,2,0);
        DockPanel.SetDock(reset,Dock.Right);heading.Children.Add(reset);
        heading.Children.Add(Txt(L.T("Ui.Storage.ConfigFolder")+(Installation.Installed?L.T("Ui.Storage.Installed"):L.T("Ui.Storage.Portable")),15,"143E39",true));area.Children.Add(heading);
        var path=Txt("",13,"456561");path.TextTrimming=TextTrimming.CharacterEllipsis;
        path.TextWrapping=TextWrapping.NoWrap;path.Margin=new Thickness(0,5,0,9);area.Children.Add(path);
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        var state=Txt("",13,"99531F");state.TextWrapping=TextWrapping.Wrap;
        var save=SmallAction(L.T("Ui.Storage.SaveLocation"),null,true);
        save.Margin=new Thickness(8,0,0,0);
        Action display=()=>{
            state.Foreground=C("99531F");path.Text=target;path.ToolTip=target;
            reset.Visibility=Profile.Same(target,profileHome)?Visibility.Collapsed:Visibility.Visible;
            state.Text=Profile.Same(current,target)?"":L.T("Ui.Storage.SelectSaveLocationToCopyYour");
            state.Visibility=save.Visibility=state.Text==""?Visibility.Collapsed:Visibility.Visible;
        };
        Action<Exception> error=e=>{state.Foreground=C("99531F");state.Text=L.T("Ui.Storage.CouldntApplyTheChangeOriginalSettings")+e.Message;state.Visibility=Visibility.Visible;};
        reset.Click+=delegate{target=profileHome;display();};
        var choose=SmallAction(L.T("Ui.Storage.ChangeLocation"),()=>{
            try{
                string folder=Profile.Pick(owner,target,L.T("Ui.Storage.ChooseAFolderForSettingsAnd"));
                if(folder!=null){target=Profile.Normalize(folder);display();}
            }catch(Exception e){error(e);}
        });
        choose.Background=Brushes.White;choose.HorizontalAlignment=HorizontalAlignment.Left;row.Children.Add(choose);
        row.Children.Add(save);area.Children.Add(row);area.Children.Add(state);display();
        save.Click+=delegate{
            if(Profile.Same(current,target))return;
            try{
                bool conflict=Profile.Conflict(current,target);
                if(conflict&&new AppPrompt(PromptKind.Migrate,target).Show(owner)!=PromptChoice.Accept)return;
                Profile.Change(profileHome,current,target,conflict);
                memoryPath=Path.Combine(target,"last-phone.txt");
                current=target;display();
                state.Text=L.T("Ui.Storage.SavedInTheNewLocationOriginal");state.Foreground=C("08796B");state.Visibility=Visibility.Visible;
            }catch(Exception e){error(e);}
        };
        return Box(area,"EFF6F4",13);
    }

    Window CleanupDialog(IEnumerable<string> locations=null,Window owner=null){
        var dialog=new Window{Title=L.T("Ui.Storage.AppCleanUpOldVersions"),Owner=owner??win,Width=662,Height=510,
            MaxHeight=SystemParameters.WorkArea.Height,MaxWidth=SystemParameters.WorkArea.Width,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            AllowsTransparency=true,ShowInTaskbar=false,Background=Brushes.Transparent,FontFamily=win.FontFamily,UseLayoutRounding=true};
        dialog.Resources[typeof(Button)]=win.Resources[typeof(Button)];SetupButtonFocus(dialog);
        var panel=new DockPanel{Margin=new Thickness(24,20,24,22)};
        var head=new DockPanel{Background=Brushes.Transparent};
        head.MouseLeftButtonDown+=delegate{if(Mouse.LeftButton==MouseButtonState.Pressed)dialog.DragMove();};
        var exit=SmallAction("×",()=>dialog.Close());exit.FontSize=19;exit.Width=32;exit.Padding=new Thickness(0);exit.IsCancel=true;exit.ToolTip=L.T("Ui.Help.Close");
        DockPanel.SetDock(exit,Dock.Right);head.Children.Add(exit);
        head.Children.Add(Txt(L.T("Ui.Help.CleanUp"),22,"153D38",true));DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
        var intro=Txt(L.F("Ui.Storage.SearchTheAppFolderDesktopDownloads",DisplayVersion),13,"486961");
        intro.TextWrapping=TextWrapping.Wrap;intro.Margin=new Thickness(0,8,0,14);
        DockPanel.SetDock(intro,Dock.Top);panel.Children.Add(intro);
        var items=new StackPanel();
        var stock=new List<CheckBox>();
        var roots=new List<string>(locations??OldPackage.Locations());
        var footer=new DockPanel{Margin=new Thickness(0,15,0,0)};
        var total=Txt("",13,"41665F",true);
        var notice=Txt("",13,"885019");notice.TextWrapping=TextWrapping.Wrap;
        var add=SmallAction(L.T("Ui.Storage.AddFolder"));
        var clean=SmallAction(L.T("Ui.Storage.MoveToRecycleBin"),null,true);clean.Margin=new Thickness(10,0,0,0);
        var again=SmallAction(L.T("Ui.Storage.Refresh"));again.Margin=new Thickness(10,0,0,0);
        DockPanel.SetDock(clean,Dock.Right);footer.Children.Add(clean);
        DockPanel.SetDock(again,Dock.Right);footer.Children.Add(again);
        DockPanel.SetDock(add,Dock.Right);footer.Children.Add(add);footer.Children.Add(total);
        DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
        DockPanel.SetDock(notice,Dock.Bottom);panel.Children.Add(notice);
        panel.Children.Add(new ScrollViewer{Content=items,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false});
        var card=Box(panel,"FFFFFF",0);card.CornerRadius=new CornerRadius(18);card.Margin=new Thickness(14);
        card.Effect=new System.Windows.Media.Effects.DropShadowEffect{ShadowDepth=3,BlurRadius=18,Opacity=.22};
        var surface=new Grid();surface.Children.Add(card);dialog.Content=surface;
        Func<OldPackage[]> selectedFiles=()=>stock.Where(c=>c.IsChecked==true).Select(c=>(OldPackage)c.Tag).ToArray();
        Action summary=()=>{
            var selected=selectedFiles();clean.IsEnabled=selected.Length>0;
            total.Text=L.F("Ui.Storage.Selected",selected.Length,stock.Count)+"    "+(selected.Sum(p=>p.Bytes)/1048576d).ToString("0.0",L.Culture)+" MB";
        };
        Func<Task> refresh=async ()=>{
            add.IsEnabled=again.IsEnabled=clean.IsEnabled=false;total.Text=L.T("Ui.Storage.CheckingFileVersions");
            stock.Clear();items.Children.Clear();
            var failed=new List<string>();
            try{
                var files=await Task.Run(()=>OldPackage.Scan(roots,DisplayVersion,failed));
                if(!dialog.IsVisible)return;
                foreach(var file in files){
                    var box=new StackPanel();
                    box.Children.Add(Txt(Path.GetFileName(file.PathName)+"    ·    "+file.Kind+"    "+(file.Bytes/1048576d).ToString("0.0",L.Culture)+" MB",14,"18433C",true));
                    var detail=Txt(file.PathName,12,"526F69");detail.TextWrapping=TextWrapping.Wrap;box.Children.Add(detail);
                    var check=new CheckBox{Tag=file,Content=box,IsChecked=false,Cursor=Cursors.Hand,VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(10,0,0,0)};
                    check.Checked+=delegate{summary();};check.Unchecked+=delegate{summary();};
                    stock.Add(check);items.Children.Add(Box(check,"F1F7F5",12));
                }
                if(files.Count==0)items.Children.Add(Box(Txt(L.T("Ui.Storage.NoOldVersionsFound"),15,"146F61",true),"EFF7F4",22));
                if(failed.Count>0)notice.Text=L.T("Ui.Storage.SomeFoldersCouldntBeRead");
            }catch(Exception e){notice.Text=e.Message;}
            finally{add.IsEnabled=again.IsEnabled=true;summary();}
        };
        again.Click+=async delegate{notice.Text="";await refresh();};
        add.Click+=async delegate{
            string folder=Profile.Pick(dialog,Installation.Here,L.T("Ui.Storage.ChooseAFolderToCheck"));
            if(folder!=null){roots.Add(folder);notice.Text=L.T("Ui.Storage.Added")+folder;await refresh();}
        };
        clean.Click+=async delegate{
            var set=selectedFiles();if(set.Length==0)return;
            if(new AppPrompt(PromptKind.Cleanup,L.F("Ui.Storage.SelectedFiles",set.Length)).Show(dialog)!=PromptChoice.Accept)return;
            int removed=0;
            foreach(var file in set)try{if(file.Recycle(DisplayVersion))removed++;}catch(Exception){}
            notice.Text=L.F("Ui.Storage.MovedToRecycleBin",removed)+(removed==set.Length?"":L.T("Ui.Storage.OtherFilesChangedAreInUse"));
            await refresh();
        };
        dialog.Loaded+=async delegate{await refresh();};
        return dialog;
    }
}
