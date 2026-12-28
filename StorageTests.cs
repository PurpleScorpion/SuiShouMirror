using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

internal partial class Wizard {
    static IEnumerable<T> Elements<T>(DependencyObject root) where T:DependencyObject{
        if(root is T)yield return (T)root;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var el in Elements<T>(VisualTreeHelper.GetChild(root,i)))yield return el;
    }
    // A second wait on the same thread would succeed even if the mutex was never released.
    static bool WithInstallerGate(Action operation){
        return Task.Run(delegate{
            using(var probe=new Mutex(false,Installation.Gate)){
                if(!probe.WaitOne(0))return false;
                try{operation();return true;}finally{probe.ReleaseMutex();}
            }
        }).GetAwaiter().GetResult();
    }
    static void CheckRemovalResult(string install,Version version,Func<Stream> content,bool fail){
        using(var gate=new Mutex(false,Installation.Gate)){
            Assert(gate.WaitOne(0),"uninstaller owns test gate");
            bool inspected=false;
            var dispatcher=Application.Current.Dispatcher;
            dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                var view=Application.Current.Windows.OfType<Window>().Single(w=>w.IsVisible&&
                    w.Title==(fail?"未能完成卸载":"已卸载随手投屏"));
                Assert(view.ShowInTaskbar&&view.Owner==null&&view.Icon!=null&&!view.Topmost,"standalone uninstall result has taskbar icon and normal stacking");
                Assert(((TextBlock)view.FindName("Countdown")).IsVisible!=fail,"countdown only on clean success");
                if(!fail)Save((FrameworkElement)view.Content,"removed");
                Assert(WithInstallerGate(delegate{
                    if(!fail)using(var stream=content())Installation.Install(stream,install,version,false,false);
                }),"installer lock released while result still open");
                Assert(view.IsVisible&&File.Exists(Installation.Active),"installation works without closing result");
                inspected=true;
                if(fail)view.Close();
            });
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            int code=RunRemoval(gate,delegate{
                Assert(!WithInstallerGate(delegate{}),"installation remains blocked during changes");
                if(fail)throw new IOException("模拟卸载失败");
                Installation.Remove(Installation.Active);
                return "已移除安装版、快捷方式，键位布局和其他配置已保留。";
            });
            Assert(inspected&&code==(fail?1:0),"uninstall status returned after release");
            if(!fail)Assert(elapsed.Elapsed.TotalSeconds>=9,"clean success closes automatically");
        }
    }
    static int StorageTests(){
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        string id=Guid.NewGuid().ToString("N");
        string folder=Path.Combine(dir,"storage-"+id);
        string portable=Path.Combine(folder,"便携");
        string moved=Path.Combine(folder,"配置 库");
        string install=Path.Combine(folder,"自定义 安装路径");
        string previousRuntime=Bridge.Bin;
        Bridge.Bin=Path.Combine(folder,"tools");
        Installation.Key=@"Software\SuiShouMirror-Tests-"+id;
        Installation.Desktop=Path.Combine(folder,"Desktop");
        Installation.Menu=Path.Combine(folder,"Programs");
        Profile.Portable=profileHome=portable;
        memoryPath=Path.Combine(portable,"last-phone.txt");
        Directory.CreateDirectory(portable);
        var version=MirrorRelease.Number(DisplayVersion);
        string package=Path.Combine(dir,WindowCaption+" 安装版.exe");
        var payload=Assembly.ReflectionOnlyLoad(File.ReadAllBytes(package));
        Func<Stream> content=()=>payload.GetManifestResourceStream("portable.exe");
        using(var zip=System.IO.Compression.ZipFile.OpenRead(Path.Combine(dir,WindowCaption+".zip")))
        using(var app=zip.GetEntry("便携版/"+WindowCaption+".exe").Open())
        using(var f=content())Assert(Installation.Digest(f)==Installation.Digest(app),"installer payload equals portable");
        try{
            foreach(string name in Profile.Files)File.WriteAllText(Path.Combine(portable,name),"content-"+name);
            File.WriteAllText(Path.Combine(portable,"other.txt"),"keep");
            Profile.Change(portable,portable,moved,false);
            Assert(Profile.Resolve(portable)==moved&&Directory.GetFiles(moved).Length==Profile.Files.Length&&
                Profile.Files.All(n=>File.ReadAllText(Path.Combine(moved,n))==File.ReadAllText(Path.Combine(portable,n))),"migrate only known files, preserve originals, switch on restart");
            File.WriteAllText(Path.Combine(moved,"hotkey.txt"),"off");
            bool conflict=false;
            try{Profile.Change(portable,moved,portable,false);}catch(IOException){conflict=true;}
            Assert(conflict&&Profile.Resolve(portable)==moved&&File.ReadAllText(Path.Combine(portable,"hotkey.txt"))!="off","do not replace existing configuration without confirmation");
            Profile.Change(portable,moved,portable,true);
            Assert(Profile.Resolve(portable)==portable&&File.ReadAllText(Path.Combine(portable,"hotkey.txt"))=="off"&&Directory.GetDirectories(portable).Length==1,"restore default with backup");
            string blocked=Path.Combine(folder,"conflict");
            Directory.CreateDirectory(Path.Combine(blocked,"mouse.txt"));
            File.WriteAllText(Path.Combine(blocked,"game-layouts.v2"),"preserved");
            bool rolledBack=false;
            try{Profile.Change(portable,portable,blocked,true);}catch(IOException){rolledBack=true;}catch(UnauthorizedAccessException){rolledBack=true;}
            Assert(rolledBack&&Profile.Resolve(portable)==portable&&File.ReadAllText(Path.Combine(blocked,"game-layouts.v2"))=="preserved"&&
                !File.Exists(Path.Combine(blocked,"hotkey.txt")),"partial migration restores conflicting files and original profile");
            for(int page=0;page<4;page++){
                var testSetup=new Setup{Payload=content};
                var view=testSetup.View;
                view.WindowStartupLocation=WindowStartupLocation.Manual;view.Left=-14000;view.Top=-14000;view.ShowActivated=false;
                testSetup.ShowPage(page);view.Show();view.UpdateLayout();
                var close=testSetup.Get<Button>("CloseSetup");
                foreach(var x in new[]{4.0,16.0,28.0}){
                    var pos=close.TranslatePoint(new Point(x,16),view);
                    var hit=(DependencyObject)view.InputHitTest(pos);
                    while(hit!=null&&hit!=close)hit=VisualTreeHelper.GetParent(hit);
                    Assert(hit==close,"setup X receives pointer at "+x+" page "+page);
                }
                close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert(!view.IsVisible&&Installation.Root=="","closing setup cancels without install "+page);
            }
            int requests=0;
            var sourceUrls=new List<string>();
            PlatformTools.TestDownload=(url,token,progress)=>{
                System.Threading.Interlocked.Increment(ref requests);
                sourceUrls.Add(url);
                if(url==AdbChina)throw new System.Net.WebException("offline");
                return File.ReadAllBytes(Path.Combine(dir,PlatformTools.ArchiveName));
            };
            var failing=new Setup{Payload=content};
            failing.Get<TextBox>("Folder").Text=install;
            failing.ShowPage(2);
            Offscreen(failing.View);
            var success=PlatformTools.TestDownload;
            PlatformTools.TestDownload=(url,token,report)=>{sourceUrls.Add(url);throw new System.Net.WebException("offline");};
            LocaleClick(failing.Get<Button>("Next"));
            for(int k=0;k<250&&failing.Fetching;k++)Spin(20);
            Assert(!failing.Fetching&&failing.Get<TextBlock>("Error").Text==L.T("Ui.Tools.DownloadError")&&Installation.Root==""&&!PlatformTools.Ready&&
                failing.Get<Button>("AdbImport").IsEnabled&&sourceUrls.SequenceEqual(new[]{AdbChina,AdbGlobal}),
                "failure of both sources leaves setup uncommitted with offline retry");
            sourceUrls.Clear();
            failing.SetArchive(Path.Combine(dir,"Check.exe"));
            LocaleClick(failing.Get<Button>("Next"));
            for(int k=0;k<250&&failing.Fetching;k++)Spin(20);
            Assert(!PlatformTools.Ready&&Installation.Root==""&&sourceUrls.Count==0&&failing.Get<TextBlock>("Error").Text==L.T("Ui.Tools.BadZip"),"bad offline ZIP blocks install without a request");
            failing.SetArchive(null);
            PlatformTools.TestDownload=(url,token,report)=>{token.WaitHandle.WaitOne(4000);token.ThrowIfCancellationRequested();return new byte[0];};
            LocaleClick(failing.Get<Button>("Next"));
            Assert(failing.Fetching,"installer download is cancellable");
            LocaleClick(failing.Get<Button>("CloseSetup"));
            for(int k=0;k<250&&failing.Fetching;k++)Spin(20);
            Assert(!failing.Fetching&&!failing.View.IsVisible&&Installation.Root==""&&!PlatformTools.Ready,"close cancels before install");
            PlatformTools.TestDownload=success;
            var setup=new Setup{Payload=content};
            var win=setup.View;
            win.WindowStartupLocation=WindowStartupLocation.Manual;
            win.Left=-14000;win.Top=-14000;win.ShowActivated=false;win.Show();Spin(100);
            setup.Get<TextBox>("Folder").Text=@"D:\Apps\SuiShouMirror";
            win.UpdateLayout();Save((FrameworkElement)win.Content,"location");
            setup.Get<TextBox>("Folder").Text=install;
            Action next=()=>{setup.Get<Button>("Next").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));win.UpdateLayout();};
            for(int i=0;i<4;i++){
                win.UpdateLayout();Save((FrameworkElement)win.Content,"installer-"+i);
                string error=setup.Get<TextBlock>("Error").Text;
                Assert(error==""&&setup.Get<ScrollViewer>("Scroll").ScrollableHeight==0,"installer step "+i+" "+error+" scroll "+setup.Get<ScrollViewer>("Scroll").ScrollableHeight);
                if(i==2){
                    Assert(!PlatformTools.Ready&&requests==0&&setup.Get<StackPanel>("AdbOptions").IsVisible,"no ADB fetch until confirm");
                    setup.Get<TextBox>("Folder").Text=@"D:\Apps\SuiShouMirror";
                    setup.ShowPage(2);win.UpdateLayout();Save((FrameworkElement)win.Content,"setup-tools");
                    setup.Get<TextBox>("Folder").Text=install;setup.ShowPage(2);
                }
                if(i<3)next();
                if(i==2){
                    for(int j=0;j<250&&setup.Fetching;j++)Spin(20);
                    Assert(requests==2&&sourceUrls.SequenceEqual(new[]{AdbChina,AdbGlobal})&&PlatformTools.Ready&&!setup.Fetching,"installer recovers from China outage via global");
                }
            }
            win.Close();
            string app=Path.Combine(install,WindowCaption+".exe");
            // Test only the registered Help action, never remove the test runner.
            using(var key=Registry.CurrentUser.OpenSubKey(Installation.Key,true)){
                key.SetValue("InstallLocation",Installation.Here);
                try{
                    var helpOwner=new Wizard();Offscreen(helpOwner.win);
                    var help=helpOwner.HelpDialog(action=>{});
                    Offscreen(help);
                    Assert(((TextBlock)help.FindName("RemovalLabel")).Text==L.T("Ui.Help.Uninstall"),
                           "installed Help retains the full uninstaller");
                    help.Close();helpOwner.win.Close();
                }finally{key.SetValue("InstallLocation",install);}
            }
            Assert(Installation.Active==app&&File.Exists(app)&&Installation.Get("UninstallString")=="\""+app+"\" --uninstall","installed and registered under test key");
            Assert(File.Exists(Path.Combine(install,"game-layouts.v2"))&&Profile.Resolve(install)==install,"installed settings next to EXE");
            Func<string,string> target=path=>{
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                return shell.CreateShortcut(Installation.Link(path)).TargetPath;
            };
            Assert(target(Installation.Desktop)==app&&target(Installation.Menu)==app,"desktop and menu shortcuts target installed exe");
            string notice=Path.Combine(Bridge.Bin,"scrcpy-smooth-NOTICE.txt");
            Directory.CreateDirectory(Bridge.Bin);
            File.WriteAllText(notice,string.Format(LegacyNotice,"15"));
            foreach(int mode in new[]{0,1,2,3}){
                using(var stream=content())Installation.Install(stream,install,version,(mode&1)!=0,(mode&2)!=0);
                Assert(!File.Exists(notice),"manual setup removed legacy notice");
                Assert(File.Exists(Installation.Link(Installation.Desktop))==((mode&1)!=0)&&File.Exists(Installation.Link(Installation.Menu))==((mode&2)!=0),"shortcut choices "+mode);
            }
            var files=OldPackage.Scan(new[]{dir}, "v99.0.0",new List<string>());
            Assert(files.Any(f=>f.PathName==package&&f.Kind=="安装包")&&files.Any(f=>f.PathName==Path.Combine(dir,WindowCaption+".zip")),"detect verified installer and archive");
            Assert(OldPackage.Inspect(app,"v99.0.0",app)==null&&OldPackage.Inspect(package,DisplayVersion,"")==null,"exclude active and current version");
            string temp=Path.Combine(folder,"随手投屏 v1.0.0.exe");File.Copy(app,temp);
            Assert(OldPackage.Inspect(temp,DisplayVersion,"")==null,"reject renamed executable");
            string old=Environment.GetEnvironmentVariable("SSM_TEST_OLD_EXE");
            if(!string.IsNullOrEmpty(old)){
                string prior=Path.Combine(install,Path.GetFileName(old));
                File.Copy(old,prior);
                var info=AssemblyName.GetAssemblyName(prior);
                Installation.Activate(prior,info.Version,true,true);
                Assert(Installation.Active==prior&&target(Installation.Desktop)==prior,"simulate previous installation");
                Installation.Promote(app,version);
                Assert(Installation.Active==app&&target(Installation.Menu)==app&&target(Installation.Desktop)==app,"online upgrade retargets shortcuts");
                var copy=Path.Combine(folder,Path.GetFileName(old));File.Copy(old,copy);
                var item=OldPackage.Inspect(copy,DisplayVersion,"");
                Assert(item!=null&&item.Unchanged(DisplayVersion),"recognize older genuine application");
                File.AppendAllText(copy,"modified");
                Assert(!item.Unchanged(DisplayVersion),"reject file changed since preview");
                Assert(!item.Recycle(DisplayVersion)&&File.Exists(copy),"changed copy stays untouched");
                if(Environment.GetEnvironmentVariable("SSM_RECYCLE_TEST")=="1"){
                    var scratch=Directory.CreateDirectory(Path.Combine(folder,"recycle-test")).FullName;
                    string generated=Path.Combine(scratch,Path.GetFileName(old));
                    File.Copy(old,generated,false);
                    var testCopy=OldPackage.Inspect(generated,DisplayVersion,"");
                    Assert(testCopy.Recycle(DisplayVersion)&&!File.Exists(generated)&&File.Exists(old),"shell recycles isolated test copy only");
                }
                var wizard=new Wizard();
                wizard.win.WindowStartupLocation=WindowStartupLocation.Manual;wizard.win.Left=-13000;wizard.win.Top=-13000;wizard.win.ShowActivated=false;
                wizard.win.Show();
                var cleanup=wizard.CleanupDialog(new[]{install});
                cleanup.ShowActivated=false;cleanup.Show();
                for(int i=0;i<100&&!Elements<CheckBox>(cleanup).Any();i++)Spin(50);
                foreach(var label in Elements<TextBlock>(cleanup))
                    if(label.Text.StartsWith(install+"\\",StringComparison.OrdinalIgnoreCase))
                        label.Text=@"D:\Apps\SuiShouMirror\"+Path.GetFileName(label.Text);
                cleanup.UpdateLayout();Save((FrameworkElement)cleanup.Content,"cleanup");
                var check=Elements<CheckBox>(cleanup).Single();
                var recycle=PanelButton(cleanup,"移至回收站");
                Assert(check.IsChecked==false&&!recycle.IsEnabled,"cleanup starts with nothing selected");
                check.IsChecked=true;Assert(recycle.IsEnabled,"selecting a version enables cleanup");
                cleanup.Close();wizard.win.Close();
                Assert(File.Exists(prior),"closing cleanup without confirmation leaves old executable intact");
                Installation.Activate(prior,info.Version,true,false);
                File.WriteAllText(notice,string.Format(LegacyNotice,"16"));
                var oldHash=Installation.Digest(prior);
                bool created,blockedUpdate=false;
                using(var stream=content())Assert(Installation.Stage(stream,install,version,out created)==app&&!created&&
                    Installation.Active==prior&&target(Installation.Desktop)==prior,"staging leaves recovery target intact");
                try{Upgrade.Commit(app,version,prior,new string('0',64));}catch(InvalidDataException){blockedUpdate=true;}
                Assert(blockedUpdate&&Installation.Active==prior&&File.Exists(prior),"changed prior record blocks upgrade");
                Assert(File.Exists(notice),"failed upgrade preserves prior runtime");
                Upgrade.Commit(app,version,prior,oldHash);
                Assert(!File.Exists(notice),"confirmed update cleans legacy runtime");
                Assert(Installation.Active==app&&target(Installation.Desktop)==app&&!File.Exists(Installation.Link(Installation.Menu))&&
                    !File.Exists(prior)&&Installation.Get("File:"+Path.GetFileName(prior))==""&&
                    Installation.Get("UninstallString")=="\""+app+"\" --uninstall","commit switches existing shortcuts, uninstall and only the prior registered file");
                Assert(File.Exists(copy)&&File.Exists(Path.Combine(install,"game-layouts.v2")),"preserve unrelated downloads and layouts");
                Installation.Activate(app,version,true,true);
            }
            string extra=Path.Combine(install,"personal.txt");
            File.WriteAllText(extra,"untouched");
            var confirm=new AppPrompt(PromptKind.Uninstall,@"D:\Apps\SuiShouMirror"+"\n"+@"C:\Users\Demo\AppData\Local\SuiShouMirror");
            confirm.View.WindowStartupLocation=WindowStartupLocation.Manual;
            confirm.View.Left=-14000;confirm.View.Top=-14000;confirm.View.ShowActivated=false;
            confirm.View.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                Save((FrameworkElement)confirm.View.Content,"uninstall");
                var choice=(CheckBox)confirm.View.FindName("Purge");
                Assert(confirm.Purge&&((Button)confirm.View.FindName("Accept")).Content.ToString()=="彻底卸载","purge explicitly shown");
                choice.IsChecked=false;
                confirm.View.UpdateLayout();Save((FrameworkElement)confirm.View.Content,"keep-settings");
                Assert(!confirm.Purge&&((Button)confirm.View.FindName("Accept")).Content.ToString()=="保留配置并卸载","can retain settings");
                ((Button)confirm.View.FindName("Cancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            Assert(confirm.Show(null)==PromptChoice.Cancel&&File.Exists(app)&&Installation.Active==app,"cancel keeps installation and registration");
            string keyName="File:"+Path.GetFileName(app);
            using(var key=Registry.CurrentUser.OpenSubKey(Installation.Key,true)){
                key.SetValue(keyName,"changed");bool rejected=false;
                try{Installation.Remove(app);}catch(IOException){rejected=true;}
                Assert(rejected&&Installation.Active==app&&File.Exists(Installation.Link(Installation.Menu)),"reject mismatched install before touching shortcuts");
                key.SetValue(keyName,Installation.Digest(app));
            }
            Installation.Remove(app);
            Assert(File.ReadAllText(extra)=="untouched","unrelated file is preserved");
            File.Delete(extra);
            Assert(Installation.Root==""&&!File.Exists(app)&&!File.Exists(Installation.Link(Installation.Desktop))&&
                !File.Exists(Installation.Link(Installation.Menu))&&File.Exists(Path.Combine(install,"game-layouts.v2")),"uninstall keeps config, removes owned program and shortcuts");
            File.WriteAllText(Path.Combine(install,"hotkey.txt"),"1,81");
            using(var stream=content())Installation.Install(stream,install,version,false,false);
            Assert(File.ReadAllText(Path.Combine(install,"hotkey.txt"))=="1,81","reinstall keeps previous preferences");
            CheckRemovalResult(install,version,content,true);
            CheckRemovalResult(install,version,content,false);
            Assert(File.ReadAllText(Path.Combine(install,"hotkey.txt"))=="1,81","reinstall during completion preserves preferences");
            var keptPrompt=new AppPrompt(PromptKind.Removed,"已卸载。\n仍有备份。");
            Assert(((TextBlock)keptPrompt.View.FindName("Countdown")).Visibility==Visibility.Collapsed,"paths retained for review do not time out");
            keptPrompt.View.Close();
            var workTemp=Directory.CreateDirectory(Path.Combine(folder,"temp")).FullName;
            var local=Profile.Portable=Path.Combine(folder,"LocalData");
            var bin=Directory.CreateDirectory(Path.Combine(local,"scrcpy-5.1-x64")).FullName;
            var cache=Directory.CreateDirectory(Path.Combine(local,"Updates")).FullName;
            var custom=Directory.CreateDirectory(Path.Combine(folder,"自选位置")).FullName;
            var oldWorker=Path.Combine(workTemp,"SuiShouMirror-Uninstall-"+id+".exe");
            File.Copy(app,oldWorker);File.Copy(app,Path.Combine(cache,WindowCaption+".exe"));
            foreach(var file in Profile.Files)File.Delete(Path.Combine(install,file));
            File.WriteAllText(Path.Combine(install,"hotkey.txt"),"1,81");
            foreach(string suffix in new[]{"","\nlocal","\nrelative\nnav","\nlocal\nno-nav\nauto","\nrelative\nnav\nmanual"})
                Assert(Profile.MouseSettings(("virtual\n800\n400"+suffix).Split('\n')),"recognize mouse configuration length "+(3+suffix.Count(c=>c=='\n')));
            foreach(string suffix in new[]{"\nlocal\nnotes","\nrelative\nnav\nprivate","\nlocal\nnav\nauto\nextra"})
                Assert(!Profile.MouseSettings(("virtual\n800\n400"+suffix).Split('\n')),"reject an unknown mouse configuration");
            File.WriteAllText(Path.Combine(install,"mouse.txt"),"direct\n800\n400\nrelative\nnav");
            File.WriteAllText(Path.Combine(local,"mouse.txt"),"virtual\n800\n400\nlocal\nno-nav\nmanual");
            File.WriteAllText(Path.Combine(local,"updates.txt"),"on\n20261221\n\n\n");
            File.WriteAllText(Path.Combine(local,"last-phone.txt"),"\nPhone");
            File.WriteAllText(Path.Combine(install,Profile.Location),custom);
            File.WriteAllText(Path.Combine(custom,"mouse.txt"),"personal notes");
            new SoundProfile(PlaybackMode.Custom,325,260).Save(install);
            File.WriteAllText(Path.Combine(custom,SoundProfile.FileName),"keep this file");
            var game=Path.Combine(custom,"game-layouts.v2");
            GameBook.Load(game).Save(game);
            var currentGame=Path.Combine(custom,Profile.LayoutFile);
            var layouts=GameBook.Load(game);layouts.Current.DynamicStick=true;layouts.Save(currentGame);
            var friend=Path.Combine(custom,"我的备份.json");
            File.WriteAllText(friend,"keep");
            using(var data=Bridge.Resource("scrcpy.zip"))
            using(var runtime=new System.IO.Compression.ZipArchive(data,System.IO.Compression.ZipArchiveMode.Read)){
                foreach(var entry in runtime.Entries){
                    if(entry.Name==""||entry.Name.EndsWith(".bat")||entry.Name.EndsWith(".vbs"))continue;
                    using(var src=entry.Open())using(var dst=File.Create(Path.Combine(bin,entry.Name)))src.CopyTo(dst);
                }
            }
            var originalBin=Bridge.Bin;
            Bridge.Bin=bin;
            try{
                ImportTestTools();
                Bridge.UseLocalLibraries=true;
                Bridge.PrepareFiles();
            }finally{Bridge.UseLocalLibraries=false;Bridge.Bin=originalBin;}
            var removal=new Removal(workTemp);
            Assert(removal.Locations.Contains(custom),"confirm includes selected external folder");
            removal.Run(app,true);
            Assert(!Directory.Exists(install)&&!Directory.Exists(local)&&!File.Exists(oldWorker)&&Installation.Root=="","full removal clears program folders, component cache, updates and helper");
            Assert(File.ReadAllText(Path.Combine(custom,SoundProfile.FileName))=="keep this file","remove only recognized sound settings");
            Assert(!File.Exists(game)&&!File.Exists(currentGame)&&File.Exists(friend)&&File.ReadAllText(Path.Combine(custom,"mouse.txt"))=="personal notes",
                "external v2 and dynamic layouts deleted, unrelated and same-name files preserved");
            var english=new Setup{Payload=content};
            Offscreen(english.View);
            english.Get<TextBox>("Folder").Text=install;
            LocaleClick(english.Get<Button>("Next"));
            SelectLanguage(english.language,"en");
            Assert(english.Get<TextBox>("Folder").Text==install&&english.Get<TextBlock>("Heading").Text=="Create shortcuts"
                &&!File.Exists(Path.Combine(install,L.FileName)),"language change preserves installer state without writing before install");
            LocaleClick(english.Get<Button>("Next"));
            LocaleClick(english.Get<Button>("Next"));
            Assert(requests==2&&!english.Get<StackPanel>("AdbOptions").IsVisible,"cached ADB does not require another download");
            Assert(english.Get<TextBlock>("Error").Text==""&&L.ReadChoice(install)=="en"&&Installation.Get("DisplayName")=="SuiShouMirror",
                "installer passes language to first launch and Control Panel");
            english.View.Close();
            string shortcut=Installation.Link(Installation.Desktop);
            Assert(Path.GetFileName(shortcut)=="SuiShouMirror.lnk"&&File.Exists(shortcut),"English desktop shortcut");
            L.Select("zh-CN");
            Assert(Installation.Link(Installation.Desktop)==shortcut&&Installation.Owned(shortcut),"changing language retains installed shortcut");
            new Removal(workTemp).Run(app,true);
            Assert(!File.Exists(shortcut)&&!Directory.Exists(install)&&Installation.Root=="","remove English links and preference in a different language");
            File.Delete(Path.Combine(Bridge.Bin,"adb.exe"));
            PlatformTools.TestDownload=(url,token,report)=>{throw new Exception("offline install made a network request");};
            var offlineSetup=new Setup{Payload=content};
            Offscreen(offlineSetup.View);
            offlineSetup.Get<TextBox>("Folder").Text=install;
            offlineSetup.ShowPage(2);
            offlineSetup.SetArchive(Path.Combine(dir,"scrcpy-win64-v5.1.zip"));
            LocaleClick(offlineSetup.Get<Button>("Next"));
            for(int j=0;j<250&&offlineSetup.Fetching;j++)Spin(20);
            Assert(PlatformTools.Ready&&Installation.Active==app&&offlineSetup.Get<TextBlock>("Error").Text=="","install with offline ZIP and no network");
            offlineSetup.View.Close();
            new Removal(workTemp).Run(app,true);
            return 0;
        }catch(Exception e){
            Console.WriteLine(e.GetType().FullName+" code="+e.HResult.ToString("X")+" "+e.Message);
            Console.WriteLine(e.StackTrace);return 1;
        }finally{Bridge.Bin=previousRuntime;PlatformTools.TestDownload=null;Registry.CurrentUser.DeleteSubKey(Installation.Key,false);}
    }
}
