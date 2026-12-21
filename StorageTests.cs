using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

internal partial class Wizard {
    static IEnumerable<T> Elements<T>(DependencyObject root) where T:DependencyObject{
        if(root is T)yield return (T)root;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var el in Elements<T>(VisualTreeHelper.GetChild(root,i)))yield return el;
    }
    static int StorageTests(){
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        string id=Guid.NewGuid().ToString("N");
        string folder=Path.Combine(dir,"storage-"+id);
        string portable=Path.Combine(folder,"便携");
        string moved=Path.Combine(folder,"配置 库");
        string install=Path.Combine(folder,"自定义 安装路径");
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
            var setup=new Setup{Payload=content};
            var win=setup.View;
            win.WindowStartupLocation=WindowStartupLocation.Manual;
            win.Left=-14000;win.Top=-14000;win.ShowActivated=false;win.Show();Spin(100);
            setup.Get<TextBox>("Folder").Text=install;
            Action next=()=>{setup.Get<Button>("Next").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));win.UpdateLayout();};
            for(int i=0;i<4;i++){
                win.UpdateLayout();Save((FrameworkElement)win.Content,"installer-"+i);
                string error=setup.Get<TextBlock>("Error").Text;
                Assert(error==""&&setup.Get<ScrollViewer>("Scroll").ScrollableHeight==0,"installer step "+i+" "+error);
                if(i<3)next();
            }
            win.Close();
            string app=Path.Combine(install,WindowCaption+".exe");
            Assert(Installation.Active==app&&File.Exists(app)&&Installation.Get("UninstallString")=="\""+app+"\" --uninstall","installed and registered under test key");
            Assert(File.Exists(Path.Combine(install,"game-layouts.v2"))&&Profile.Resolve(install)==install,"installed settings next to EXE");
            Func<string,string> target=path=>{
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                return shell.CreateShortcut(Installation.Link(path)).TargetPath;
            };
            Assert(target(Installation.Desktop)==app&&target(Installation.Menu)==app,"desktop and menu shortcuts target installed exe");
            foreach(int mode in new[]{0,1,2,3}){
                using(var stream=content())Installation.Install(stream,install,version,(mode&1)!=0,(mode&2)!=0);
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
                cleanup.UpdateLayout();Save((FrameworkElement)cleanup.Content,"cleanup");
                var check=Elements<CheckBox>(cleanup).Single();
                var recycle=PanelButton(cleanup,"移至回收站");
                Assert(check.IsChecked==false&&!recycle.IsEnabled,"cleanup starts with nothing selected");
                check.IsChecked=true;Assert(recycle.IsEnabled,"selecting a version enables cleanup");
                cleanup.Close();wizard.win.Close();
                Assert(File.Exists(prior),"closing cleanup without confirmation leaves old executable intact");
            }
            string extra=Path.Combine(install,"personal.txt");
            File.WriteAllText(extra,"untouched");
            var confirm=new AppPrompt(PromptKind.Uninstall,install);
            confirm.View.WindowStartupLocation=WindowStartupLocation.Manual;
            confirm.View.Left=-14000;confirm.View.Top=-14000;confirm.View.ShowActivated=false;
            confirm.View.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                Save((FrameworkElement)confirm.View.Content,"uninstall");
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
            Installation.Remove(app);
            return 0;
        }catch(Exception e){
            Console.WriteLine(e.GetType().FullName+" code="+e.HResult.ToString("X")+" "+e.Message);
            Console.WriteLine(e.StackTrace);return 1;
        }finally{Registry.CurrentUser.DeleteSubKey(Installation.Key,false);}
    }
}
