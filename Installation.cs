using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.Cryptography;
using Microsoft.Win32;

internal static class Installation {
#if TEST
    internal static readonly string Gate=@"Local\SuiShouMirror-Test-"+Guid.NewGuid().ToString("N");
#else
    internal const string Gate=@"Local\SuiShouMirror-v1";
#endif
    internal static string Key=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PurpleScorpion.SuiShouMirror";
    internal static string Desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    internal static string Menu=Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    internal static readonly string Self=Assembly.GetExecutingAssembly().Location;
    internal static readonly string Here=Path.GetDirectoryName(Self);
    internal static string Get(string name){
        using(var key=Registry.CurrentUser.OpenSubKey(Key))return key==null?"":key.GetValue(name) as string??"";
    }
    internal static string Root {get{return Get("InstallLocation");}}
    internal static string Active {get{return Get("DisplayIcon");}}
    internal static bool Installed {get{return Profile.Same(Here,Root);}}
    internal static string DefaultDir {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","SuiShouMirror");}}
    internal static string Digest(Stream s){
        using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(s)).Replace("-","");
    }
    internal static string Digest(string file){using(var f=File.OpenRead(file))return Digest(f);}
    // Keep the shortcut name from the first install. Older installations were all Chinese.
    // Never use an arbitrary registry value as a file name when upgrading or uninstalling.
    static bool EnglishLinks {get{return Root==""?!L.Chinese:Get("ShortcutLanguage")=="en";}}
    internal static string Link(string dir){return Path.Combine(dir,EnglishLinks?"SuiShouMirror.lnk":"随手投屏.lnk");}
    static string Target(string link){
        if(!File.Exists(link))return "";
        Profile.Plain(link);
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        return (string)shell.CreateShortcut(link).TargetPath;
    }
    internal static bool Owned(string link){
        string target=Target(link);
        return target!=""&&Profile.Same(Path.GetDirectoryName(target),Root)&&
               (Profile.Same(target,Active)||Get("File:"+Path.GetFileName(target))!="");
    }
    static void Shortcut(string dir,string exe,bool enabled){
        string path=Link(dir);
        if(File.Exists(path)&&!Owned(path)){
            if(enabled)throw new IOException(L.T("Ui.Installation.ADifferentShortcutHasThisName")+path);
            return;
        }
        if(!enabled){if(File.Exists(path))File.Delete(path);return;}
        Directory.CreateDirectory(dir);
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link=shell.CreateShortcut(path);
        link.TargetPath=exe;link.WorkingDirectory=Path.GetDirectoryName(exe);
        link.Arguments="";link.IconLocation=exe+",0";link.Description=L.T("Ui.Wizard.ProductName");
        link.Save();
    }
    internal static void Validate(string folder,Version version){
        string root=Root;
        if(root!=""&&!Profile.Same(folder,root))
            throw new IOException(L.F("Ui.Installation.AlreadyInstalledInToChangeThe",root));
        Version previous;
        if(Version.TryParse(Get("DisplayVersion"),out previous)&&version<previous)
            throw new IOException(L.T("Ui.Installation.ANewerVersionIsInstalledUse"));
        if(Profile.Same(folder,Profile.Portable))throw new IOException(L.T("Ui.Installation.ThisFolderStoresPortableSettingsChoose"));
        if(root==""&&Directory.Exists(folder)){
            foreach(var path in Directory.EnumerateFileSystemEntries(folder)){
                Profile.Plain(path);
                string name=Path.GetFileName(path);
                if(File.Exists(path)&&(name==Profile.Location||Profile.Files.Contains(name)))continue;
                if(Directory.Exists(path)&&name.StartsWith("随手投屏配置备份-"))continue;
                throw new IOException(L.T("Ui.Installation.ChooseAnEmptyFolderOrCreate"));
            }
        }
    }
    internal static void Activate(string exe,Version version,bool desktop,bool menu){
        string dir=Path.GetDirectoryName(exe);
        if(!Profile.Same(Root,dir)&&Root!="")throw new IOException(L.T("Ui.Installation.InstallationPathsDontMatch"));
        Profile.Plain(exe);
        var id=AssemblyName.GetAssemblyName(exe);
        if(id.Name!="随手投屏 v"+version.ToString(3)||id.Version.ToString(3)!=version.ToString(3))
            throw new InvalidDataException(L.T("Ui.Installation.InstallerPayloadVersionMismatch"));
        string digest=Digest(exe);
        bool englishLinks=EnglishLinks;
        string[] links={Link(Desktop),Link(Menu)};
        var saved=links.Select(p=>File.Exists(p)&&Owned(p)?File.ReadAllBytes(p):null).ToArray();
        var existed=links.Select(p=>File.Exists(p)).ToArray();
        // Restore both shell links and every touched registry value if a write fails mid-upgrade.
        string[] fields={"DisplayName","ShortcutLanguage","Publisher","InstallLocation","DisplayVersion","DisplayIcon",
                         "UninstallString","NoModify","NoRepair","File:"+Path.GetFileName(exe)};
        object[] original=null;
        using(var before=Registry.CurrentUser.OpenSubKey(Key))
            if(before!=null)original=fields.Select(name=>before.GetValue(name)).ToArray();
        bool changing=false;
        try{
            Shortcut(Desktop,exe,desktop);Shortcut(Menu,exe,menu);
            using(var key=Registry.CurrentUser.CreateSubKey(Key)){
                changing=true;
                key.SetValue("ShortcutLanguage",englishLinks?"en":"zh-CN");
                key.SetValue("DisplayName",L.T("Ui.Wizard.ProductName"));
                key.SetValue("Publisher","PurpleScorpion");
                key.SetValue("InstallLocation",dir);
                key.SetValue("DisplayVersion",version.ToString(3));
                key.SetValue("DisplayIcon",exe);
                key.SetValue("UninstallString","\""+exe+"\" --uninstall");
                key.SetValue("NoModify",1);key.SetValue("NoRepair",1);
                key.SetValue("File:"+Path.GetFileName(exe),digest);
            }
        }catch{
            if(changing){
                if(original==null)Registry.CurrentUser.DeleteSubKey(Key,false);
                else using(var key=Registry.CurrentUser.OpenSubKey(Key,true)){
                    for(int i=0;i<fields.Length;i++){
                        if(original[i]==null)key.DeleteValue(fields[i],false);
                        else key.SetValue(fields[i],original[i]);
                    }
                }
            }
            for(int i=0;i<links.Length;i++){
                if(saved[i]!=null)File.WriteAllBytes(links[i],saved[i]);
                else if(!existed[i]&&File.Exists(links[i])&&Profile.Same(Target(links[i]),exe))File.Delete(links[i]);
            }
            throw;
        }
        // Only after activation commits. A failed update must leave its old runtime usable.
        LegacyClientCleanup.Run(PlatformTools.Folder);
    }
    internal static void Promote(string exe,Version version){
        Version old;
        if(!Profile.Same(Path.GetDirectoryName(exe),Root)||Profile.Same(Active,exe)||
           !Version.TryParse(Get("DisplayVersion"),out old)||version<=old)return;
        Activate(exe,version,Owned(Link(Desktop)),Owned(Link(Menu)));
    }
    internal static string Stage(Stream app,string path,Version version,out bool created){
        created=false;
        Profile.Probe(path);
        string exe=Path.Combine(path,"随手投屏 v"+version.ToString(3)+".exe");
        string temp=Path.Combine(path,".install-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))app.CopyTo(file);
            var id=AssemblyName.GetAssemblyName(temp);
            if(id.Name!=Path.GetFileNameWithoutExtension(exe)||id.Version.ToString(3)!=version.ToString(3))
                throw new InvalidDataException(L.T("Ui.Installation.InstallerPayloadVersionMismatch"));
            if(!File.Exists(exe)){File.Move(temp,exe);created=true;}
            else{
                Profile.Plain(exe);
                if(Digest(temp)!=Digest(exe))throw new IOException(L.T("Ui.Installation.ADifferentExecutableHasTheSame"));
            }
            return exe;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static void Install(Stream app,string path,Version version,bool desktop,bool menu){
        string dir=Profile.Normalize(path);
        Validate(dir,version);
        foreach(var link in new[]{desktop?Link(Desktop):null,menu?Link(Menu):null})
            if(link!=null&&File.Exists(link)&&!Owned(link))throw new IOException(L.T("Ui.Installation.ADifferentShortcutHasThisName2")+link);
        bool restore=Root==""&&(Profile.Files.Any(n=>File.Exists(Path.Combine(dir,n)))||File.Exists(Path.Combine(dir,Profile.Location)));
        bool created;
        string exe=Stage(app,dir,version,out created);
        try{
            if(Root==""&&!restore){
                var source=Profile.Resolve(Profile.Portable);
                Profile.CopyMissing(source,dir);
            }
            Activate(exe,version,desktop,menu);
        }catch{
            if(created&&File.Exists(exe)&&!Profile.Same(Active,exe))File.Delete(exe);
            throw;
        }
    }
    internal static void Remove(string expected,Action cleanup=null){
        if(expected==""||!Profile.Same(Active,expected))throw new IOException(L.T("Ui.Installation.InstallationDetailsChangedReopenTheUninstaller"));
        string dir=Root;
        if(!Profile.Same(dir,Path.GetDirectoryName(expected)))throw new IOException(L.T("Ui.Installation.InconsistentInstallationDetails"));
        var files=new List<string>();
        using(var key=Registry.CurrentUser.OpenSubKey(Key)){
            foreach(var name in key.GetValueNames().Where(n=>n.StartsWith("File:随手投屏 v",StringComparison.OrdinalIgnoreCase))){
                string leaf=name.Substring(5);
                if(Path.GetFileName(leaf)!=leaf||!leaf.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))continue;
                string file=Path.Combine(dir,leaf);
                if(!File.Exists(file))continue;
                Profile.Plain(file);
                if(Digest(file)==Get(name))files.Add(file);
            }
        }
        if(!files.Any(path=>Profile.Same(path,expected)))throw new IOException(L.T("Ui.Installation.InstalledFilesChangedTheAppAnd"));
        if(cleanup!=null)cleanup();
        foreach(string link in new[]{Link(Menu),Link(Desktop)})if(Owned(link))File.Delete(link);
        foreach(var file in files.OrderBy(p=>Profile.Same(p,expected)))File.Delete(file);
        Registry.CurrentUser.DeleteSubKey(Key);
        if(Directory.Exists(dir)&&!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir,false);
    }
}
