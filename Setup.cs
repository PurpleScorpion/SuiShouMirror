using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Input;

#if !TEST
[assembly: AssemblyTitle("随手投屏安装向导")]
[assembly: AssemblyDescription("随手投屏 Windows 安装版")]
#endif
internal sealed class Setup {
    internal readonly Window View;
    int page;
    internal readonly LanguageMenu language;
    bool languageChanged,needsTools,closing;
    string archive;
    CancellationTokenSource download;
    internal readonly AdbSourcePicker Source=new AdbSourcePicker();
    internal bool Fetching {get{return download!=null;}}
    bool AutoAdb {get{return Get<CheckBox>("AutoAdb").IsChecked==true;}}
    internal Func<Stream> Payload=()=>Assembly.GetExecutingAssembly().GetManifestResourceStream("portable.exe");
    readonly Version version=Version.Parse(Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
    internal T Get<T>(string id) where T:FrameworkElement{return (T)View.FindName(id);}
    static Brush ColorOf(string hex){return (Brush)new BrushConverter().ConvertFromString("#"+hex);}
    internal Setup(){
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("setup.xaml"))View=L.Load(s);
        View.MaxWidth=SystemParameters.WorkArea.Width;View.MaxHeight=SystemParameters.WorkArea.Height;
        Get<StackPanel>("SourceRow").Children.Add(Source.View);
        Source.Changed+=delegate{if(!Fetching)Get<TextBlock>("Error").Text="";};
        Get<Button>("AdbStop").Click+=delegate{if(Fetching)download.Cancel();};
        language=new LanguageMenu(View,"InstallerLanguage",ChooseLanguage);
        string root=Installation.Root;
        Get<TextBox>("Folder").Text=root==""?Installation.DefaultDir:root;
        if(root!=""){
            Get<CheckBox>("Desktop").IsChecked=File.Exists(Installation.Link(Installation.Desktop));
            Get<CheckBox>("Menu").IsChecked=File.Exists(Installation.Link(Installation.Menu));
        }
        foreach(var name in new[]{"DragBar","Rail"})Get<Grid>(name).MouseLeftButtonDown+=delegate{if(Mouse.LeftButton==MouseButtonState.Pressed)View.DragMove();};
        Get<Button>("CloseSetup").Click+=delegate{View.Close();};
        Get<Button>("Cancel").Click+=delegate{View.Close();};
        Get<Button>("Back").Click+=delegate{ShowPage(page-1);};
        Get<Button>("Browse").Click+=delegate{
            var field=Get<TextBox>("Folder");
            var selected=Profile.Pick(View,field.Text,L.T("Ui.Setup.ChooseAnInstallationFolderUseAn"));
            if(selected!=null){
                try{
                    if(!Profile.Same(selected,Installation.Root)&&!Profile.Same(Path.GetFileName(selected),"SuiShouMirror")&&
                        Directory.EnumerateFileSystemEntries(selected).Any())selected=Path.Combine(selected,"SuiShouMirror");
                    field.Text=selected;field.ScrollToEnd();
                }catch(Exception e){Get<TextBlock>("Error").Text=e.Message;}
            }
        };
        Get<Button>("AdbTerms").Click+=delegate{
            try{Process.Start(new ProcessStartInfo(PlatformTools.Terms){UseShellExecute=true});}
            catch{Error(L.T("Ui.Tools.OpenFailed"));}
        };
        Get<Button>("AdbImport").Click+=delegate{
            var choose=new Microsoft.Win32.OpenFileDialog{Filter="ZIP (*.zip)|*.zip",CheckFileExists=true};
            if(choose.ShowDialog(View)==true)SetArchive(choose.FileName);
        };
        Get<Button>("AdbOnline").Click+=delegate{SetArchive(null);};
        Get<CheckBox>("AutoAdb").Click+=delegate{Get<TextBlock>("Error").Text="";RefreshTools();};
        View.Closing+=(sender,e)=>{
            if(!Fetching)return;
            e.Cancel=true;closing=true;
            download.Cancel();
        };
        Get<Button>("Next").Click+=delegate{Next();};
        View.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)View.Close();};
        ShowPage(0);
    }
    bool Desktop {get{return Get<CheckBox>("Desktop").IsChecked==true;}}
    bool Menu {get{return Get<CheckBox>("Menu").IsChecked==true;}}
    string Folder {get{return Get<TextBox>("Folder").Text;}}
    void ChooseLanguage(string choice){
        L.Select(choice);languageChanged=true;ShowPage(page);
        if(page==3)SaveLanguage();
    }
    void SaveLanguage(){
        if(!languageChanged)return;
        try{L.Save(Folder,L.Choice);}
        catch(Exception e){Get<TextBlock>("Error").Text=L.T("Ui.Wizard.CouldntSaveYourLanguagePreference")+e.Message;}
    }
    internal void ShowPage(int index){
        language.Refresh();
        View.Title=L.F("Ui.Setup.AppVSetup",version);
        Get<TextBlock>("Version").Text="v"+version+L.T("Ui.Setup.Installer");
        Get<TextBlock>("LocationHint").Text=Installation.Root==""?L.T("Ui.Setup.ForAFirstInstallChooseAn"):L.T("Ui.Setup.ExistingInstallationFoundItWillBe");
        page=index;
        var steps=Get<StackPanel>("Steps");steps.Children.Clear();
        var labels=new[]{L.T("Ui.Setup.InstallFolder"),L.T("Ui.Setup.Shortcuts"),L.T("Ui.Setup.Confirm"),L.T("Ui.Setup.Complete")};
        for(int i=0;i<labels.Length;i++){
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,17)};
            var dot=new Border{Width=27,Height=27,CornerRadius=new CornerRadius(14),
                Background=ColorOf(i==page?"A5F1D7":"265F5D")};
            dot.Child=new TextBlock{Text=i<page?"✓":(i+1).ToString(),FontWeight=FontWeights.Bold,
                Foreground=ColorOf(i==page?"085849":"DEF9EF"),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            row.Children.Add(dot);
            row.Children.Add(new TextBlock{Text=labels[i],Margin=new Thickness(11,0,0,0),VerticalAlignment=VerticalAlignment.Center,
                FontWeight=i==page?FontWeights.Bold:FontWeights.Normal,Foreground=ColorOf(i==page?"FFFFFF":"C3E3DE")});
            steps.Children.Add(row);
        }
        Get<TextBlock>("Error").Text="";
        Get<TextBlock>("Heading").Text=new[]{L.T("Ui.Setup.ChooseInstallFolder"),L.T("Ui.Setup.CreateShortcuts"),L.T("Ui.Setup.ReadyToInstallApp"),L.T("Ui.Setup.Complete")}[index];
        Get<StackPanel>("Location").Visibility=index==0?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("Options").Visibility=index==1?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("Summary").Visibility=index>=2?Visibility.Visible:Visibility.Collapsed;
        Get<TextBlock>("SummaryPath").Text=Folder;
        Get<TextBlock>("SummaryLinks").Text=L.T("Ui.Setup.Shortcuts2")+(Desktop&&Menu?L.T("Ui.Setup.DesktopStartMenu"):Desktop?L.T("Ui.FileManager.Desktop"):Menu?L.T("Ui.Setup.StartMenu"):L.T("Ui.Setup.None"));
        Get<TextBlock>("SummaryLabel").Text=index==3?L.F("Ui.Setup.AppVIsInstalledHere",version):L.T("Ui.Setup.ReviewYourChoicesAndSelectInstall");
        Get<TextBlock>("SummaryHint").Text=index==3?L.T("Ui.Setup.UninstallFromHelpOrControlPanel"):L.T("Ui.Setup.AdbReady");
        Get<Button>("Next").Content=index==3?L.T("Ui.Setup.OpenApp"):index==2?L.T("Ui.Setup.Install"):L.T("Ui.Setup.Next");
        Get<Button>("Back").Visibility=index==1||index==2?Visibility.Visible:Visibility.Collapsed;
        Get<Button>("Cancel").Content=index==3?L.T("Ui.AppPrompt.Finish"):L.T("Ui.Tray.Cancel");
        if(page==2)needsTools=!PlatformTools.Ready;
        RefreshTools();
        Get<ScrollViewer>("Scroll").ScrollToTop();
    }
    internal void SetArchive(string path){
        archive=path;
        Get<CheckBox>("AutoAdb").IsChecked=true;
        Get<TextBlock>("Error").Text="";
        RefreshTools();
    }
    void RefreshTools(){
        bool confirm=page==2,required=confirm&&needsTools,local=archive!=null;
        Get<StackPanel>("AdbOptions").Visibility=required?Visibility.Visible:Visibility.Collapsed;
        Get<CheckBox>("AutoAdb").IsEnabled=!Fetching;
        Get<StackPanel>("AdbActions").Visibility=required&&!Fetching?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("SourceRow").Visibility=required&&!local&&AutoAdb?Visibility.Visible:Visibility.Collapsed;
        Get<Button>("AdbStop").Visibility=Fetching&&!local?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("AdbProgress").Visibility=Fetching?Visibility.Visible:Visibility.Collapsed;
        Get<Border>("Plan").Margin=new Thickness(0,required?0:14,0,0);
        Get<TextBlock>("SummaryLabel").Visibility=required?Visibility.Collapsed:Visibility.Visible;
        Get<TextBlock>("SummaryHint").Visibility=required?Visibility.Collapsed:Visibility.Visible;
        if(page==3&&PlatformTools.Ready)Get<TextBlock>("SummaryHint").Text=L.T("Ui.Setup.AdbDone");
        if(!confirm)return;
        Get<CheckBox>("AutoAdb").Visibility=local?Visibility.Collapsed:Visibility.Visible;
        var file=Get<TextBlock>("AdbFile");
        file.Visibility=local?Visibility.Visible:Visibility.Collapsed;
        file.Text=local?L.F("Ui.Setup.AdbLocal",Path.GetFileName(archive)):"";file.ToolTip=archive;
        Get<TextBlock>("AdbConsent").Text=L.T(local?"Ui.Tools.OfflineDetail":AutoAdb?"Ui.Setup.AdbConsent":"Ui.Setup.AdbLater");
        Get<Button>("AdbOnline").Visibility=local?Visibility.Visible:Visibility.Collapsed;
        Get<Button>("AdbTerms").Visibility=local?Visibility.Collapsed:Visibility.Visible;
        Get<Button>("Next").Content=L.T(required&&!local&&AutoAdb?"Ui.Setup.AdbAccept":"Ui.Setup.Install");
        foreach(var id in new[]{"Back","Next","InstallerLanguage"})Get<Button>(id).IsEnabled=!Fetching;
    }
    void Error(string message){
        Get<TextBlock>("Error").Text=message;
        Get<ScrollViewer>("Scroll").ScrollToBottom();
    }
    async Task<bool> PrepareTools(){
        if(PlatformTools.Ready)return true;
        if(!needsTools){needsTools=true;RefreshTools();Error(L.T("Ui.Setup.AdbCheck"));return false;}
        if(archive==null&&!AutoAdb)return true;
        var op=download=new CancellationTokenSource();
        Get<TextBlock>("Error").Text="";
        var state=Get<TextBlock>("AdbStatus");
        state.Text=archive==null?"":L.T("Ui.Setup.AdbPrepare");
        var bar=Get<ProgressBar>("AdbBar");bar.IsIndeterminate=true;bar.Value=0;
        RefreshTools();
        try{
            await Source.Acquire(archive,op.Token,value=>{
                if(download!=op||op.IsCancellationRequested)return;
                state.Text=value.Message;
                bar.IsIndeterminate=value.Percent<0;bar.Value=Math.Max(0,value.Percent);
                if(value.Percent==100)Get<Button>("AdbStop").Visibility=Visibility.Collapsed;
            });
            return !closing&&!op.IsCancellationRequested;
        }catch(Exception ex){
            if(!closing&&!op.IsCancellationRequested)Error(PlatformTools.Error(ex,Source.Mode));
            return false;
        }finally{
            download=null;op.Dispose();RefreshTools();
        }
    }
    async void Next(){
        if(Fetching||closing)return;
        try{
            if(page==0){
                string dir=Profile.Normalize(Folder);
                Installation.Validate(dir,version);
                Get<TextBox>("Folder").Text=dir;
            }else if(page==2){
                using(var gate=new Mutex(false,Installation.Gate)){
                    bool acquired;
                    try{acquired=gate.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
                    if(!acquired)throw new IOException(L.T("Ui.Setup.AppIsRunningInstallingOrUninstalling"));
                    try{
                        Installation.Validate(Profile.Normalize(Folder),version);
                        if(!await PrepareTools())return;
                        using(var file=Payload())
                            Installation.Install(file,Folder,version,Desktop,Menu);
                    }finally{gate.ReleaseMutex();}
                }
            }else if(page==3){
                Process.Start(new ProcessStartInfo(Installation.Active){WorkingDirectory=Folder,UseShellExecute=true});
                View.Close();return;
            }
            ShowPage(page+1);
            if(page==3)SaveLanguage();
        }catch(Exception e){
            Error(e.GetBaseException().Message);
        }finally{if(closing)View.Close();}
    }
#if !TEST
    [STAThread]public static int Main(string[] args){
        L.Select(L.ReadChoice(Installation.Root==""?Profile.Portable:Installation.Root));
        if(args.Length>0&&args[0]=="--upgrade"){
            if(args.Length!=3)return 1;
            try{
                var assembly=Assembly.GetExecutingAssembly();
                return Upgrade.Run(args[1],args[2],Version.Parse(assembly.GetName().Version.ToString(3)),
                    ()=>assembly.GetManifestResourceStream("portable.exe"));
            }catch(Exception){return 1;}
        }
        var app=Profile.CreateApp();var wizard=new Setup();
        return app.Run(wizard.View);
    }
#endif
}
