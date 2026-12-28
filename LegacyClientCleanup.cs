using System;
using System.IO;
using System.Security;

// Shared by setup, in-place updates and portable launches. This is a migration
// allow-list, not an executable source. Never follow directory junctions or
// remove a user's library, configuration, downloaded installer or unknown file.
internal static class LegacyClientCleanup {
    const string Older="scrcpy-smooth-15.exe",Later="scrcpy-smooth-16.exe",Notice="scrcpy-smooth-NOTICE.txt";
    internal static bool Known(string name,string sha256){
        if(name==Notice)
            return sha256=="313B934C1B8EACF53B71B0D6D846123FD821CF6CC509E98D0D8FD5EB6912CCF0"||
                   sha256=="B6682E05182B236CA172F22E53CF9B6CE81E3922011AC29734767FD4522527E8";
        if(name!=Older&&name!=Later)return false;
        // The third fingerprint was also recognized by the old uninstaller.
        return (name==Older&&sha256=="CA07AF6E6C77F2C40DA43548C26C57A04D42A5EFD218F6EB80ACCBEFF05536D7")||
               (name==Later&&sha256=="697788984A58CCC0C9B0B48D25D04BA2A57B7A2FAD9C84E6B2EFA895DD9A522E")||
               sha256=="2EC8A170E8D18C3193522CD5139F11D7B1251D4A104AE4A0046E92A9DFCA0B99";
    }
    internal static void Run(string root){
        if(string.IsNullOrEmpty(root))return;
        CleanFolder(root);
        CleanFolder(Path.Combine(root,"custom"));
    }
    internal static void CleanFolder(string folder){
        // A previous process may still have a file open or the AV may have
        // quarantined it. Leave it alone and retry on the next successful start.
        try{
            if(!Directory.Exists(folder))return;
            for(var d=new DirectoryInfo(folder);d!=null;d=d.Parent)
                if((d.Attributes&FileAttributes.ReparsePoint)!=0)return;
            foreach(string name in new[]{Older,Later,Notice}){
                TryRemove(folder,name,name);
                if(name==Notice)continue;
                // Old atomic extraction could leave a complete .<guid>.tmp
                // beside the client after a power loss. Require the same hash.
                foreach(var temp in Directory.EnumerateFiles(folder,name+".*.tmp")){
                    var file=Path.GetFileName(temp);
                    Guid id;
                    if(file.Length==name.Length+37&&Guid.TryParseExact(file.Substring(name.Length+1,32),"N",out id))
                        TryRemove(folder,file,name);
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(SecurityException){}
    }
    static void TryRemove(string folder,string file,string name){
        try{
            var info=new FileInfo(Path.Combine(folder,file));
            if(!info.Exists||(info.Attributes&FileAttributes.ReparsePoint)!=0||info.Length>2000000)return;
            using(var source=new FileStream(info.FullName,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                if(Known(name,Installation.Digest(source)))File.Delete(info.FullName);
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(SecurityException){}
    }
}
