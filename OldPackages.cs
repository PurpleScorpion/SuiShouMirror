using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

internal sealed class OldPackage {
    internal string PathName,Kind,Tag,Hash;
    internal long Bytes;
    static readonly Regex Names=new Regex(@"^(?:随手投屏 (?<v>v\d+\.\d+\.\d+)(?<setup> 安装版)?|SuiShouMirror-(?<v>v\d+\.\d+\.\d+)-win-x64(?<setup>-setup)?)(?: \(\d+\))?\.(?<ext>exe|zip)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static bool Portable(ZipArchive zip,string tag){
        if(zip.Entries.Count!=3)return false;
        var app=zip.GetEntry("便携版/随手投屏 "+tag+".exe");
        var notes=zip.GetEntry("便携版/使用前请读.txt");
        if(app==null||notes==null||zip.GetEntry("便携版/许可与第三方声明.txt")==null||
           app.Length<1024*1024||app.Length>96000000||notes.Length>65536)return false;
        using(var file=app.Open())
        using(var read=new StreamReader(notes.Open())){
            string text=read.ReadToEnd();
            return text.Contains("随手投屏 "+tag)&&text.Contains(Installation.Digest(file));
        }
    }
    internal static OldPackage Inspect(string file,string current,string active){
        try{
            var match=Names.Match(Path.GetFileName(file));
            string tag=match.Groups["v"].Value;
            if(!match.Success||!MirrorRelease.Newer(current,tag)||Profile.Same(file,Installation.Self)||Profile.Same(file,active))return null;
            var f=new FileInfo(file);
            if(!f.Exists||f.Length<1024*1024||f.Length>100000000||(f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.ReadOnly))!=0)return null;
            bool installer=match.Groups["setup"].Success;
            string kind;
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(match.Groups["ext"].Value.Equals("zip",StringComparison.OrdinalIgnoreCase)){
                    if(installer)return null;
                    using(var zip=new ZipArchive(stream,ZipArchiveMode.Read,true))if(!Portable(zip,tag))return null;
                    kind=L.T("Ui.OldPackages.PortableZIP");
                }else{
                    var running=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file));
                    try{if(running.Length>0)return null;}
                    finally{foreach(var process in running)process.Dispose();}
                    var id=AssemblyName.GetAssemblyName(file);
                    string expected="随手投屏 "+tag+(installer?" 安装版":"");
                    if(id.Name!=expected||"v"+id.Version.ToString(3)!=tag||
                        FileVersionInfo.GetVersionInfo(file).FileDescription!=(installer?"随手投屏安装向导":"随手投屏"))return null;
                    kind=installer?L.T("Ui.OldPackages.Installer"):L.T("Ui.OldPackages.OldApp");
                }
                stream.Position=0;
                return new OldPackage{PathName=file,Bytes=stream.Length,Tag=tag,Kind=kind,Hash=Installation.Digest(stream)};
            }
        }catch(Exception){return null;}
    }
    internal static IEnumerable<string> Locations(){
        string downloads=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
            "{374DE290-123F-4565-9164-39C4925E467B}",null) as string;
        return new[]{Installation.Here,Installation.Root,Installation.Desktop,
            downloads??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"),
            Path.Combine(Profile.Portable,"Updates")}.Where(p=>!string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase);
    }
    internal static List<OldPackage> Scan(IEnumerable<string> roots,string current,List<string> failures){
        var items=new List<OldPackage>();
        string active=Installation.Active;
        foreach(var folder in roots.Distinct(StringComparer.OrdinalIgnoreCase)){
            try{
                if(!Directory.Exists(folder))continue;
                foreach(string file in Directory.EnumerateFiles(folder)){
                    var found=Inspect(file,current,active);
                    if(found!=null)items.Add(found);
                }
            }catch(IOException){failures.Add(folder);}catch(UnauthorizedAccessException){failures.Add(folder);}
        }
        return items.OrderByDescending(i=>MirrorRelease.Number(i.Tag)).ToList();
    }
    internal bool Unchanged(string current){
        var now=Inspect(PathName,current,Installation.Active);
        return now!=null&&now.Hash==Hash;
    }
    // Ask the Windows shell to recycle only this selected file. Never fall back to File.Delete.
    internal bool Recycle(string current){
        if(!Unchanged(current)||new DriveInfo(Path.GetPathRoot(PathName)).DriveType!=DriveType.Fixed)return false;
        FileSystem.DeleteFile(PathName,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin,UICancelOption.ThrowException);
        return !File.Exists(PathName);
    }
}
