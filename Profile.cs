using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Windows.Interop;
using System.Windows;
using System.Windows.Forms;

internal static class Profile {
    internal static System.Windows.Application CreateApp(){
        var app=new System.Windows.Application();
        using(var stream=typeof(Profile).Assembly.GetManifestResourceStream("scrollbars.xaml"))
            app.Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream));
        return app;
    }
    internal const string LayoutFile="game-layouts.v3";
    internal static readonly string[] Files={LayoutFile,"game-layouts.v2","game-layouts.v1","hotkey.txt","mouse.txt","sound-profile.v1","updates.txt","last-phone.txt",L.FileName};
    // Keep settings migration and uninstall in sync as optional flags are added.
    // User-selected folders may also contain an unrelated file named mouse.txt.
    // Recognize older six-line files during upgrades and uninstall. New
    // settings end after the navigation preference and ignore the old flag.
    internal static bool MouseSettings(string[] lines){
        return lines.Length>=3&&lines.Length<=6&&(lines[0]=="virtual"||lines[0]=="direct")
            &&lines[1].Length>0&&lines[1].All(c=>c>='0'&&c<='9')
            &&lines[2].Length>0&&lines[2].All(c=>c>='0'&&c<='9')
            &&(lines.Length<4||lines[3]=="local"||lines[3]=="relative")
            &&(lines.Length<5||lines[4]=="nav"||lines[4]=="no-nav")
            &&(lines.Length<6||lines[5]=="auto"||lines[5]=="manual");
    }
    internal static string Portable=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SuiShouMirror");
    internal const string Location="config-location.txt";
    internal static string Normalize(string value){
        string path=(value??"").Trim().Trim('"');
        if(path.Length<3||!char.IsLetter(path[0])||path[1]!=':'||(path[2]!='\\'&&path[2]!='/')||path.IndexOf(':',2)>=0)
            throw new IOException(L.T("Ui.Profile.ChooseAFullFolderPathOn"));
        path=Path.GetFullPath(path);
        if(path.Length>210||path.TrimEnd('\\').Length<=2)throw new IOException(L.T("Ui.Profile.ChooseAShorterPathToA"));
        return path.TrimEnd('\\');
    }
    internal static bool Same(string a,string b){
        return string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    }
    internal static string Resolve(string home){
        string pointer=Path.Combine(home,Location);
        if(!File.Exists(pointer))return home;
        string saved=File.ReadAllText(pointer).Trim();
        return saved=="."?home:Normalize(saved);
    }
    internal static string Pick(Window owner,string path,string title){
        using(var picker=new FolderBrowserDialog{Description=title,SelectedPath=path,ShowNewFolderButton=true}){
            return picker.ShowDialog(new WindowOwner(owner))==DialogResult.OK?picker.SelectedPath:null;
        }
    }
    sealed class WindowOwner:System.Windows.Forms.IWin32Window{
        public IntPtr Handle {get;private set;}
        public WindowOwner(Window window){Handle=new WindowInteropHelper(window).Handle;}
    }
    internal static void Probe(string path,string source=null){
        Directory.CreateDirectory(path);
        string test=Path.Combine(path,".ssm-"+Guid.NewGuid().ToString("N")+".tmp");
        using(var file=new FileStream(test,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){
            if(source!=null&&File.Exists(Path.Combine(source,Path.GetFileName(test))))throw new IOException(L.T("Ui.Profile.ThisFolderIsAlreadyInUse"));
        }
    }
    internal static void Plain(string path){
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException(L.T("Ui.Profile.ALinkWasSkippedToProtect"));
    }
    // Only application preferences are copied. Runtime binaries and ADB keys are not part of a profile.
    internal static void CopyMissing(string source,string dest){
        if(Same(source,dest))return;
        foreach(string name in Files){
            string old=Path.Combine(source,name),next=Path.Combine(dest,name);
            if(!File.Exists(old)||File.Exists(next))continue;
            Plain(old);File.Copy(old,next,false);
        }
    }
    internal static bool Conflict(string from,string to){
        return !Same(from,to)&&Files.Any(name=>File.Exists(Path.Combine(to,name)));
    }
    // Point to the destination only after every copy succeeds. Restore conflicting files on failure.
    internal static void Change(string home,string from,string dest,bool allowBackup){
        dest=Normalize(dest);
        if(Same(from,dest))return;
        Probe(dest,from);Probe(home);
        string pointer=Path.Combine(home,Location),temp=pointer+"."+Guid.NewGuid().ToString("N")+".tmp";
        var moved=new List<string>();var copied=new List<string>();
        string backup=Path.Combine(dest,"随手投屏配置备份-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        try{
            foreach(string name in Files){
                string path=Path.Combine(dest,name);
                if(!File.Exists(path))continue;
                if(!allowBackup)throw new IOException(L.T("Ui.Profile.TheDestinationAlreadyContainsSettingsConfirm"));
                Plain(path);Directory.CreateDirectory(backup);
                File.Move(path,Path.Combine(backup,name));moved.Add(name);
            }
            foreach(string name in Files){
                string old=Path.Combine(from,name),path=Path.Combine(dest,name);
                if(!File.Exists(old))continue;
                Plain(old);File.Copy(old,path,false);copied.Add(path);
            }
            File.WriteAllText(temp,Same(dest,home)?".":dest,new UTF8Encoding(false));
            if(File.Exists(pointer)){Plain(pointer);File.Replace(temp,pointer,null);}
            else File.Move(temp,pointer);
        }catch{
            foreach(var path in copied)File.Delete(path);
            foreach(var name in moved)File.Move(Path.Combine(backup,name),Path.Combine(dest,name));
            throw;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
