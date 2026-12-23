using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal partial class Wizard {
    static void ChooseAdb(AdbSourcePicker source,string name){
        source.View.UpdateLayout();
        var radio=(RadioButton)source.View.FindName(name);
        Assert(radio.IsVisible&&radio.IsEnabled,"selectable ADB source "+name+" visible="+radio.IsVisible+" enabled="+radio.IsEnabled);
        radio.IsChecked=true;
    }
    static void AwaitAdb(Func<bool> ready,string note){
        for(int i=0;i<350&&!ready();i++)Spin(15);
        Assert(ready(),note);
    }
    sealed class Trickle : MemoryStream {
        public override int Read(byte[] buffer,int offset,int count){
            if(Position==Length)return 0;
            Thread.Sleep(550);
            return base.Read(buffer,offset,Math.Min(count,560));
        }
    }
    static void TestSourceChanges(string root,byte[] archive){
        var urls=new List<string>();
        var rates=new List<long>();
        using(var slow=new Trickle())
        using(var dest=new MemoryStream()){
            slow.Write(new byte[1120],0,1120);slow.Position=0;
            PlatformTools.ReadResponse(slow,dest,archive.Length,CancellationToken.None,(percent,rate)=>{
                if(percent==0)rates.Add(rate);
            });
        }
        Assert(rates.Count==2&&rates.All(x=>x>0),"speed updates twice below one percent on a slow stream");
        var prompt=new ToolsDialog(false);
        Offscreen(prompt.View);
        Assert(prompt.Source.Mode==AdbSource.Auto,"portable defaults to automatic");
        try{
            foreach(string name in new[]{"China","Global"}){
                urls.Clear();
                ChooseAdb(prompt.Source,name);
                PlatformTools.TestDownload=(url,cancel,report)=>{urls.Add(url);throw new WebException("failed");};
                LocaleClick(prompt.Get<Button>("Fetch"));
                AwaitAdb(()=>!prompt.Busy,"manual "+name+" failed cleanly");
                Assert(urls.SequenceEqual(new[]{name=="China"?AdbChina:AdbGlobal})&&
                       prompt.Get<TextBlock>("Status").Text==L.T("Ui.Tools.SourceError")&&!PlatformTools.Ready,
                       "manual mode never retries on another source");
            }
            urls.Clear();
            ChooseAdb(prompt.Source,"Automatic");
            int cancelled=0;
            using(var finish=new ManualResetEvent(false)){
                PlatformTools.TestDownload=(url,token,report)=>{
                    urls.Add(url);
                    if(url==AdbChina){
                        report(21);
                        if(!token.WaitHandle.WaitOne(5000))throw new TimeoutException();
                        Interlocked.Increment(ref cancelled);
                        report(92); // A callback and a valid response that arrived too late.
                    }else finish.WaitOne(5000);
                    return archive;
                };
                LocaleClick(prompt.Get<Button>("Fetch"));
                AwaitAdb(()=>prompt.Get<ProgressBar>("Progress").Value==21,"portable slow response shows progress");
                ChooseAdb(prompt.Source,"Global");
                AwaitAdb(()=>prompt.Get<TextBlock>("Status").Text==L.T("Ui.Tools.ConnectingGlobal"),"manual switch reports Global without a false failure");
                Assert(cancelled==1&&prompt.Get<ProgressBar>("Progress").Value==0&&
                       prompt.Get<ProgressBar>("Progress").IsIndeterminate&&!PlatformTools.Ready,
                       "late previous response cannot update progress or install ADB");
                prompt.View.UpdateLayout();
                Save((FrameworkElement)prompt.View.Content,"adb-portable-switch");
                finish.Set();
                AwaitAdb(()=>!prompt.Busy,"portable switches while downloading");
                Assert(PlatformTools.Ready&&!prompt.View.IsVisible&&urls.SequenceEqual(new[]{AdbChina,AdbGlobal}),
                       "one verified package installed after a live source change");
            }
            Removal.RemoveAdb();
            urls.Clear();
            var save=new ToolsDialog(true);Offscreen(save.View);
            ChooseAdb(save.Source,"Global");
            PlatformTools.TestDownload=(url,token,report)=>{urls.Add(url);return archive;};
            save.Acquire(null,root);
            AwaitAdb(()=>!save.Busy,"manual offline archive saved");
            string saved=Path.Combine(root,PlatformTools.ArchiveName);
            Assert(urls.SequenceEqual(new[]{AdbGlobal})&&File.ReadAllBytes(saved).SequenceEqual(archive)&&!PlatformTools.Ready,
                   "offline export honors Global without installing");
            save.View.Close();
            urls.Clear();
            var page=new Wizard();page.ShowTools();Offscreen(page.win);
            ChooseAdb(page.adbSource,"Global");
            page.ChangeLanguage("en");
            Assert(page.adbSource.Mode==AdbSource.Global&&((RadioButton)page.adbSource.View.FindName("Global")).Content.ToString()=="Global",
                   "guide retains manual source through a language change");
            PlatformTools.TestDownload=(url,token,report)=>{
                urls.Add(url);
                report(url==AdbChina?11:5);
                token.WaitHandle.WaitOne(5000);token.ThrowIfCancellationRequested();return archive;
            };
            page.AcquireTools(null);
            AwaitAdb(()=>page.Find<ProgressBar>("Progress").Value==5,"deferred installation starts on Global");
            ChooseAdb(page.adbSource,"China");
            AwaitAdb(()=>page.Find<ProgressBar>("Progress").Value==11,"deferred installation switches to China");
            page.win.UpdateLayout();
            Save((FrameworkElement)page.win.Content,"adb-guide-switch");
            LocaleClick(page.stopTools);
            AwaitAdb(()=>!page.busy,"cancel from guide");
            Assert(!PlatformTools.Ready&&urls.SequenceEqual(new[]{AdbGlobal,AdbChina})&&page.right.IsEnabled&&page.needsTools,
                   "cancel after switching restores the guide without writing ADB");
            page.win.Close();L.Select("zh-CN");
        }finally{PlatformTools.TestDownload=null;}
    }
    // Exercise HttpWebRequest.Abort against a real, stalled response. The
    // synthetic server binds only to a temporary port on this test machine.
    static void TestStalledResponse(string root,byte[] archive){
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        string local="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/adb.zip";
        string dest=Directory.CreateDirectory(Path.Combine(root,"stalled")).FullName;
        var urls=new List<string>();
        var server=Task.Run(()=>{
            using(var peer=listener.AcceptTcpClient())
            using(var wire=peer.GetStream()){
                wire.ReadTimeout=8000;
                var buffer=new byte[4096];
                wire.Read(buffer,0,buffer.Length);
                var header=System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 10240\r\nConnection: close\r\n\r\n");
                wire.Write(header,0,header.Length);
                wire.Write(buffer,0,1024);
                try{while(wire.ReadByte()!=-1){}}
                catch(IOException){} // Request aborted by a source change.
            }
        });
        var save=new ToolsDialog(true);Offscreen(save.View);
        try{
            PlatformTools.TestDownload=(url,token,report)=>{
                urls.Add(url);
                return url==AdbChina?PlatformTools.ReadGoogle(local,token,report):archive;
            };
            save.Acquire(null,dest);
            AwaitAdb(()=>save.Get<ProgressBar>("Progress").Value==10,"real HTTP response stalled after headers and 1 KB");
            var elapsed=Stopwatch.StartNew();
            ChooseAdb(save.Source,"Global");
            AwaitAdb(()=>!save.Busy,"live switch aborts blocked HTTP read");
            Assert(elapsed.ElapsedMilliseconds<5000&&urls.SequenceEqual(new[]{AdbChina,AdbGlobal})&&
                   File.ReadAllBytes(Path.Combine(dest,PlatformTools.ArchiveName)).SequenceEqual(archive)&&
                   Directory.GetFiles(dest).Length==1&&!PlatformTools.Ready,"switch does not wait for HTTP timeout or save a partial ZIP");
        }finally{
            listener.Stop();save.View.Close();PlatformTools.TestDownload=null;
            if(!server.Wait(9000))throw new TimeoutException("loopback server did not stop");
        }
    }
    static void TestInstallerSources(string root){
        var setup=new Setup();
        setup.Get<TextBox>("Folder").Text=Path.Combine(root,"app");
        setup.ShowPage(2);Offscreen(setup.View);
        try{
            Assert(setup.Source.Mode==AdbSource.Auto&&setup.Source.View.IsVisible,"setup defaults to Auto");
            setup.SetArchive(Path.Combine(root,PlatformTools.ArchiveName));
            Assert(!setup.Source.View.IsVisible,"setup hides selector on offline import");
            setup.SetArchive(null);
            var auto=setup.Get<CheckBox>("AutoAdb");
            auto.IsChecked=false;auto.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Assert(!setup.Source.View.IsVisible,"deferral hides download sources");
            auto.IsChecked=true;auto.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            var urls=new List<string>();
            ChooseAdb(setup.Source,"Global");
            PlatformTools.TestDownload=(url,token,report)=>{
                urls.Add(url);
                report(url==AdbChina?37:15);
                token.WaitHandle.WaitOne(5000);token.ThrowIfCancellationRequested();
                throw new TimeoutException();
            };
            LocaleClick(setup.Get<Button>("Next"));
            AwaitAdb(()=>setup.Get<ProgressBar>("AdbBar").Value==15,"setup skips China on manual Global");
            ChooseAdb(setup.Source,"China");
            AwaitAdb(()=>setup.Get<ProgressBar>("AdbBar").Value==37,"setup switches immediately during download");
            setup.View.UpdateLayout();Save((FrameworkElement)setup.View.Content,"adb-setup-switch");
            LocaleClick(setup.Get<Button>("AdbStop"));
            AwaitAdb(()=>!setup.Fetching,"cancel without closing setup");
            Assert(setup.View.IsVisible&&setup.Get<Button>("AdbImport").IsVisible&&setup.Get<Button>("Next").IsEnabled&&
                   !PlatformTools.Ready&&Installation.Root==""&&urls.SequenceEqual(new[]{AdbGlobal,AdbChina}),
                   "cancelled installer supports offline retry with no install or fallback");
            urls.Clear();
            PlatformTools.TestDownload=(url,token,report)=>{urls.Add(url);return new byte[]{0};};
            LocaleClick(setup.Get<Button>("Next"));
            AwaitAdb(()=>!setup.Fetching,"installer rejects corrupt manual download");
            Assert(urls.SequenceEqual(new[]{AdbChina})&&setup.Get<TextBlock>("Error").Text==L.T("Ui.Tools.SourceError"),
                   "manual China verification failure never contacts Global");
        }finally{setup.View.Close();PlatformTools.TestDownload=null;}
    }
    static void TestAdbSafeguards(){
        ImportTestTools();
        string exe=Path.Combine(Bridge.Bin,"adb.exe"),dll=Path.Combine(Bridge.Bin,"AdbWinApi.dll");
        File.WriteAllBytes(dll,new byte[new FileInfo(dll).Length]);
        try{Removal.RemoveAdb();throw new Exception("accepted changed DLL");}catch(IOException){}
        Assert(File.Exists(exe)&&File.ReadAllBytes(dll).All(x=>x==0),"same-size modified DLL aborts before deleting anything");
        ImportTestTools();
        using(File.Open(dll,FileMode.Open,FileAccess.Read,FileShare.Read)){
            try{Removal.RemoveAdb();throw new Exception("ignored lock");}catch(IOException){}
            Assert(File.Exists(exe)&&File.Exists(dll),"locked component preserves the complete set");
        }
        var finalCommand=File.Open(exe,FileMode.Open,FileAccess.Read,FileShare.Read);
        var releasing=Task.Run(()=>{Thread.Sleep(300);finalCommand.Dispose();});
        Removal.RemoveAdb();
        Assert(releasing.Wait(2000)&&!File.Exists(exe)&&!File.Exists(dll),"cleanup waits for the last ADB client to release its files");
        ImportTestTools();
        File.Delete(dll);Removal.RemoveAdb();
        Assert(PlatformTools.PartNames.All(name=>!File.Exists(Path.Combine(Bridge.Bin,name))),
               "missing member does not prevent removal of the remaining verified files");
        ImportTestTools();
        foreach(var language in new[]{"zh-CN","en"}){
            L.Select(language);
            var prompt=AdbRemovalPrompt(true);Offscreen(prompt.View);
            Assert(((TextBlock)prompt.View.FindName("Detail")).Text.Contains(L.T("Ui.Adb.Shared"))&&
                   !((CheckBox)prompt.View.FindName("Purge")).IsVisible,"coexisting installation warning without purge option "+language);
            Save((FrameworkElement)prompt.View.Content,"remove-adb-shared-"+language);
            prompt.View.Close();
        }
        L.Select("zh-CN");
    }
    static int AdbManagementTests(){
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        string id=Guid.NewGuid().ToString("N"),root=Path.Combine(dir,"adb-management-"+id);
        Installation.Key=@"Software\SuiShouMirror-Tests-"+id;
        Profile.Portable=profileHome=Path.Combine(root,"portable");
        memoryPath=Path.Combine(profileHome,"last-phone.txt");
        Directory.CreateDirectory(profileHome);
        Installation.Desktop=Path.Combine(root,"desktop");
        Installation.Menu=Path.Combine(root,"menu");
        string runtime=Bridge.Bin=Path.Combine(profileHome,"scrcpy-5.1-x64");
        Directory.CreateDirectory(runtime);
        L.Select("zh-CN");
        var archive=File.ReadAllBytes(Path.Combine(dir,PlatformTools.ArchiveName));
        TestSourceChanges(root,archive);
        TestStalledResponse(root,archive);
        TestInstallerSources(root);
        TestAdbSafeguards();
        // Two real servers from different copies on private loopback sockets.
        // Do not pair, enumerate devices or stop a user's server.
        Environment.SetEnvironmentVariable("ADB_MDNS_AUTO_CONNECT","0");
        Environment.SetEnvironmentVariable("ANDROID_SDK_HOME",root);
        Environment.SetEnvironmentVariable("ANDROID_USER_HOME",Path.Combine(root,".android"));
        Directory.CreateDirectory(Path.Combine(root,".android"));
        var keep=new[]{memoryPath,Path.Combine(profileHome,"game-layouts.v2"),Path.Combine(runtime,"scrcpy.exe"),
                       Path.Combine(runtime,"my-adb.exe"),Path.Combine(runtime,"notes.txt")};
        foreach(string path in keep)File.WriteAllText(path,"keep");
        using(var peer=new AdbSession()){
            Bridge.Bin=Path.Combine(root,"other");
            ImportTestTools();
            peer.Start();
            var check=peer.Bind(new ProcessStartInfo(Path.Combine(Bridge.Bin,"adb.exe"),"server-status"){
                WorkingDirectory=Bridge.Bin,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true});
            Bridge.Bin=runtime;
            Bridge.Server.Start();
            using(var mine=Process.GetProcessById(Bridge.Server.ServerId))
            using(var other=Process.GetProcessById(peer.ServerId)){
                var app=new Wizard();
                app.win.WindowStartupLocation=WindowStartupLocation.Manual;
                app.win.Left=-14000;app.win.Top=-14000;app.win.ShowInTaskbar=false;app.win.ShowActivated=false;
                bool confirmed=false,succeeded=false,timedOut=false;
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
                var timeout=Stopwatch.StartNew();
                timer.Tick+=delegate{
                    if(timeout.Elapsed.TotalSeconds>20){
                        timedOut=true;timer.Stop();Application.Current.Shutdown();return;
                    }
                    var result=app.win.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.IsVisible);
                    if(result==null)return;
                    if(result.Title==L.T("Ui.Adb.Removed"))succeeded=true;
                    if(result.Title==L.T("Ui.Adb.Failed"))result.Close();
                };
                Action<Action<Window>> onDialog=action=>app.win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,(Action)delegate{
                    action(app.win.OwnedWindows.Cast<Window>().Single(w=>w.IsVisible));
                });
                app.win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,(Action)delegate{
                    app.busy=true;
                    onDialog(dialog=>{
                        Assert(dialog.Title==L.T("Ui.Adb.Busy"),"in-use guard before cleanup");
                        dialog.Close();
                    });
                    app.RequestAdbRemoval();app.busy=false;
                    onDialog(dialog=>LocaleClick((Button)dialog.FindName("Cancel")));
                    app.RequestAdbRemoval();
                    Assert(!app.quit&&!app.removalOpen&&!mine.HasExited&&PlatformTools.Ready,"cancel leaves ADB and application running");
                    onDialog(help=>{
                        var label=(TextBlock)help.FindName("RemovalLabel");
                        Assert(label.Text==L.T("Ui.Adb.Remove"),"portable Help offers removal");
                        LocaleClick((Button)help.FindName("HelpUninstall"));
                        onDialog(dialog=>{
                            if(dialog.Title!=L.T("Ui.Adb.Confirm")){dialog.Close();return;}
                            confirmed=true;
                            LocaleClick((Button)dialog.FindName("Accept"));
                        });
                    });
                    timer.Start();
                    app.Help();
                });
                app.RunWindow(Application.Current);
                timer.Stop();
                Assert(!timedOut&&confirmed&&succeeded&&app.quit&&app.closed&&mine.HasExited,"confirmed Help action stops only the private process and exits");
                Assert(PlatformTools.PartNames.All(n=>!File.Exists(Path.Combine(runtime,n)))&&
                       keep.All(path=>File.ReadAllText(path)=="keep")&&File.ReadAllBytes(Path.Combine(root,PlatformTools.ArchiveName)).SequenceEqual(archive),
                       "only three verified ADB files removed, settings, layouts, runtime and ZIP retained");
                using(var client=Process.Start(check)){
                    Assert(!other.HasExited&&client.WaitForExit(4000)&&client.ExitCode==0&&
                           client.StandardOutput.ReadToEnd().Contains("executable_absolute_path"),"independent ADB still responds after removal");
                }
            }
        }
        return 0;
    }
}
