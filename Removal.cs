using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Reflection;
using System.Diagnostics;
using System.Collections.Generic;

// Only remove known files, never a directory tree. User-selected folders can contain other data.
internal sealed class Removal {
    readonly string install,local,temp;
    readonly List<string> custom=new List<string>();
    readonly List<string> kept=new List<string>();
    internal Removal(string temporary){
        install=Profile.Normalize(Installation.Root);
        local=Profile.Normalize(Profile.Portable);
        temp=Path.GetFullPath(temporary);
        foreach(var home in new[]{install,local}){
            if(!SafeFolder(home))continue;
            string pointer=Path.Combine(home,Profile.Location);
            if(!File.Exists(pointer))continue;
            Profile.Plain(pointer);
            string path=Profile.Resolve(home);
            if(!Profile.Same(path,install)&&!Profile.Same(path,local)&&!custom.Contains(path,StringComparer.OrdinalIgnoreCase))
                custom.Add(path);
        }
    }
    internal string Locations {get{return string.Join("\n",new[]{install,local}.Concat(custom));}}
    internal string Fingerprint {
        get{using(var data=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Locations)))return Installation.Digest(data);}
    }
    static bool SafeFolder(string path){
        if(!Directory.Exists(path))return false;
        for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)
            if((d.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        return true;
    }
    static bool PlainFile(string path){
        return File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
    }
    // A directory selected by the user is not exclusively ours. Verify format as well as filename.
    static bool Preference(string path){
        if(new FileInfo(path).Length>4194304)return false;
        string name=Path.GetFileName(path);
        if(name==Profile.LayoutFile||name=="game-layouts.v1"||name=="game-layouts.v2"){
            try{GameBook.Load(path);return true;}catch(Exception){return false;}
        }
        var lines=File.ReadAllLines(path);
        if(name==L.FileName)return lines.Length==1&&(L.Codes.Contains(lines[0])||lines[0]==L.Auto);
        if(name=="hotkey.txt")return Shortcut.KnownFile(lines);
        if(name=="last-phone.txt")return lines.Length==2&&Regex.IsMatch(lines[0],@"^([A-F0-9]{64})?$")&&lines[1].Length<=100;
        if(name=="mouse.txt")return Profile.MouseSettings(lines);
        if(name==SoundProfile.FileName){SoundProfile sound;return SoundProfile.Parse(lines,out sound);}
        if(name=="updates.txt")return lines.Length==4&&Regex.IsMatch(lines[0],"^(on|off)$")&&
            Regex.IsMatch(lines[1],@"^(\d{8})?$")&&lines.Skip(2).All(line=>Regex.IsMatch(line,@"^(v\d+\.\d+\.\d+)?$"));
        return false;
    }
    static void Preferences(string folder,bool external){
        if(!SafeFolder(folder))return;
        foreach(var name in Profile.Files){
            string path=Path.Combine(folder,name);
            if(PlainFile(path)&&Preference(path))File.Delete(path);
        }
        if(!external){
            string pointer=Path.Combine(folder,Profile.Location);
            if(PlainFile(pointer))File.Delete(pointer);
        }
    }
    static bool MirrorProgram(string path){
        if(!PlainFile(path)||new FileInfo(path).Length>100000000)return false;
        try{
            var id=AssemblyName.GetAssemblyName(path);
            return id.Name=="随手投屏 v"+id.Version.ToString(3)&&FileVersionInfo.GetVersionInfo(path).FileDescription=="随手投屏";
        }catch(BadImageFormatException){return false;}catch(FileLoadException){return false;}
    }
    internal static bool IsWorker(string path){
        return Regex.IsMatch(Path.GetFileName(path),@"^SuiShouMirror-Uninstall-[a-f0-9]{32}\.exe$");
    }
    void OldWorkers(){
        if(!SafeFolder(temp))return;
        foreach(var path in Directory.EnumerateFiles(temp,"SuiShouMirror-Uninstall-*.exe")){
            if(Profile.Same(path,Installation.Self)||!IsWorker(path))continue;
            try{if(MirrorProgram(path))File.Delete(path);}
            catch(IOException){kept.Add(path);}catch(UnauthorizedAccessException){kept.Add(path);}
        }
    }
    void EmptyFolder(string folder){
        if(!SafeFolder(folder))return;
        if(Directory.EnumerateFileSystemEntries(folder).Any()){kept.Add(folder);return;}
        Directory.Delete(folder,false);
    }
    // The portable edition has no installation record. Never run the full
    // uninstaller or enumerate unrelated programs, preferences or adb keys.
    internal static void RemoveAdb(){
        string folder=PlatformTools.Folder;
#if TEST
        if(Profile.Same(folder,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SuiShouMirror","scrcpy-5.1-x64")))throw new InvalidOperationException("Test runtime must be isolated");
#endif
        RetryAdbCleanup(delegate{
            if(!SafeFolder(folder))throw new IOException(L.T("Ui.Adb.Unsafe"));
            var files=new List<string>();
            foreach(string name in PlatformTools.PartNames.Reverse()){
                string path=Path.Combine(folder,name);
                FileAttributes flags;
                try{flags=File.GetAttributes(path);}
                catch(FileNotFoundException){continue;}
                if((flags&(FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.ReadOnly))!=0||
                    !PlatformTools.OwnedFile(path))throw new IOException(L.F("Ui.Adb.Unknown",name));
                // Check all three before deleting any. A locked DLL should
                // leave the executable usable after the next launch.
                using(File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
                files.Add(path);
            }
            foreach(var path in files){
                if(!SafeFolder(folder)||!PlatformTools.OwnedFile(path))
                    throw new IOException(L.F("Ui.Adb.Unknown",Path.GetFileName(path)));
                File.Delete(path);
                if(File.Exists(path))throw new IOException(L.T("Ui.Adb.InUse"));
            }
        });
    }
    // Closing a mapping releases its control process asynchronously. A mapped
    // executable may briefly return ERROR_ACCESS_DENIED instead of a sharing
    // violation. Never terminate an external process to release a file lock.
    internal static void RetryAdbCleanup(Action cleanup){
        for(int attempt=0;;attempt++){
            try{cleanup();return;}
            catch(UnauthorizedAccessException ex){
                if((ex.HResult&65535)!=5)throw;
                if(attempt>=20)throw new IOException(L.T("Ui.Adb.InUse"),ex);
            }catch(IOException ex){
                int code=ex.HResult&65535;
                if(code!=32&&code!=33)throw;
                if(attempt>=20)throw new IOException(L.T("Ui.Adb.InUse"),ex);
            }
            System.Threading.Thread.Sleep(100);
        }
    }
    void Components(){
        var folder=Path.Combine(local,"scrcpy-5.1-x64");
        if(!SafeFolder(folder))return;
        foreach(var path in Directory.EnumerateFiles(folder)){
            if(PlainFile(path)&&PlatformTools.OwnedFile(path))File.Delete(path);
        }
        RemoveRuntime(Path.Combine(folder,"custom"));
        RemoveRuntime(folder);
    }
    void RemoveRuntime(string folder){
        if(!SafeFolder(folder))return;
        using(var stream=Bridge.Resource("scrcpy.zip"))
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){
            foreach(var item in zip.Entries){
                if(item.Name==""||item.Name.EndsWith(".bat")||item.Name.EndsWith(".vbs"))continue;
                var path=Path.Combine(folder,item.Name);
                if(!PlainFile(path)||new FileInfo(path).Length!=item.Length)continue;
                using(var data=item.Open())if(Installation.Digest(path)==Installation.Digest(data))File.Delete(path);
            }
        }
        foreach(var path in Directory.EnumerateFiles(folder)){
            if(!PlainFile(path))continue;
            var name=Path.GetFileName(path);
            if(Regex.IsMatch(name,@"^scrcpy-smooth-\d+\.exe$")){
                if(new FileInfo(path).Length>2000000)continue;
                using(var resource=Bridge.Resource("scrcpy-smooth.exe")){
                    var digest=Installation.Digest(path);
                    if(digest==Installation.Digest(resource)||digest=="2EC8A170E8D18C3193522CD5139F11D7B1251D4A104AE4A0046E92A9DFCA0B99")
                        File.Delete(path);
                }
            }else if(name=="QRCoder-LICENSE.txt"||name=="scrcpy-smooth-NOTICE.txt")File.Delete(path);
        }
        EmptyFolder(folder);
    }
    void Updates(string folder,bool cache){
        if(!SafeFolder(folder))return;
        foreach(var path in Directory.EnumerateFiles(folder)){
            string name=Path.GetFileName(path);
            if(!PlainFile(path))continue;
            if(Regex.IsMatch(name,@"^\.ssm-[a-f0-9]{32}\.part$"))File.Delete(path);
            else if(Regex.IsMatch(name,@"^随手投屏 v\d+\.\d+\.\d+( \(\d+\))?\.exe$")&&
                (cache||Installation.Get("File:"+name)=="")&&MirrorProgram(path))File.Delete(path);
        }
        if(cache)EmptyFolder(folder);
    }
    internal string Run(string active,bool purge){
        if(!SafeFolder(install))throw new IOException(L.T("Ui.Removal.UninstallStoppedTheInstallationPathContains"));
        Installation.Remove(active,delegate{
            Components();
            Updates(Path.Combine(local,"Updates"),true);
            Updates(install,false);
            OldWorkers();
            if(purge){
                TransferHistory.Purge();
                foreach(var path in custom)Preferences(path,true);
                Preferences(install,false);
                Preferences(local,false);
            }
            if(!Profile.Same(local,install)&&SafeFolder(local)){
                if(!Directory.EnumerateFileSystemEntries(local).Any())Directory.Delete(local,false);
                else if(purge)kept.Add(local);
            }
        });
        if(purge&&Directory.Exists(install))kept.Add(install);
        string status=purge?L.T("Ui.Removal.RemovedTheInstalledAppShortcutsAnd"):L.T("Ui.Removal.RemovedTheInstalledAppAndShortcuts");
        if(kept.Count>0)status+=L.T("Ui.Removal.TheseLocationsStillContainOtherFiles")+string.Join("\n",kept.Distinct());
        return status;
    }
}
