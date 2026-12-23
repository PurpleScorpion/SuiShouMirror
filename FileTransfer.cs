using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

internal sealed class FileItem {
    string name;
    internal string DriveLabel;
    public string Name {
        get{return DriveLabel==null?name:L.T(DriveLabel)+" ("+Path.Substring(0,2)+")";}
        set{name=value;}
    }
    public string Path;
    public bool Folder {get;set;}
    public long Size;
    public DateTime Modified;
    public string Date {get{return Modified==default(DateTime)?"":Modified.ToString("yyyy-MM-dd HH:mm",L.Culture);}}
    public string Length {get{return Folder?"—":Units(Size);}}
    public string Kind {get{
        if(Folder)return L.T("Ui.FileTransfer.Folder");
        string ext=System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
        return ext.Length==0||ext.Length>6?L.T("Ui.FileTransfer.File"):ext;
    }}
    public static string Units(double bytes){
        string[] units={"B","KB","MB","GB","TB"};int i=0;
        while(bytes>=1024&&i<units.Length-1){bytes/=1024;i++;}
        return bytes.ToString(i==0?"0":"0.#",L.Culture)+" "+units[i];
    }
}

internal abstract class FileStore {
    public static void Validate(string name){
        if(string.IsNullOrWhiteSpace(name)||name.Length>255||name.EndsWith(" ")||name.EndsWith(".")||
            name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
            Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
            throw new IOException(L.T("Ui.FileTransfer.ThisNameCantBeUsedOn"));
    }
    public abstract string Child(string parent,string name);
    public abstract List<FileItem> List(string path,CancellationToken token);
    public abstract void Make(string path,CancellationToken token);
    public abstract void Move(string from,string to,bool folder,bool replace,CancellationToken token);
    public abstract void Delete(string path,bool folder,CancellationToken token);
    public abstract long Length(string path,CancellationToken token);
    // length is the expected size (-1 if unknown). Only prefix checks may stop before EOF.
    public abstract string Hash(string path,long length,CancellationToken token,Action<long> progress=null,bool prefix=false);
    public abstract void Read(string path,long offset,Action<Stream> consume,CancellationToken token);
    public abstract void Write(string path,long size,long offset,Action<Stream> produce,CancellationToken token);
}

internal class LocalFiles : FileStore {
    public override string Child(string parent,string name){Validate(name);return Path.Combine(parent,name);}
    public static FileItem Item(string path){
        var info=new FileInfo(path);
        var flags=File.GetAttributes(path);
        if((flags&FileAttributes.ReparsePoint)!=0)throw new IOException(L.T("Ui.FileTransfer.SkipLinksOrDownloadCloudFiles")+path);
        bool folder=(flags&FileAttributes.Directory)!=0;
        if(info.Name.Length==0||info.FullName==Path.GetPathRoot(info.FullName))throw new IOException(L.T("Ui.FileTransfer.OpenADriveFirstThenSelect"));
        return new FileItem{Path=info.FullName,Name=info.Name,Folder=folder,Size=folder?0:info.Length,Modified=File.GetLastWriteTime(path)};
    }
    public override List<FileItem> List(string path,CancellationToken token){
        var result=new List<FileItem>();
        foreach(string f in Directory.EnumerateFileSystemEntries(path)){
            token.ThrowIfCancellationRequested();
            try{
                var attrs=File.GetAttributes(f);
                if((attrs&(FileAttributes.ReparsePoint|FileAttributes.System))!=0)continue;
                result.Add(Item(f));
            }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
        return result;
    }
    public override void Make(string path,CancellationToken token){
        if(File.Exists(path)||Directory.Exists(path))throw new IOException(L.T("Ui.FileTransfer.AnItemWithThisNameAlready"));
        Directory.CreateDirectory(path);
    }
    public override void Move(string from,string to,bool folder,bool replace,CancellationToken token){
        if(folder)Directory.Move(from,to);
        else if(replace&&File.Exists(to))File.Replace(from,to,null);
        else File.Move(from,to);
    }
    public override void Delete(string path,bool folder,CancellationToken token){
        if(folder)Directory.Delete(path,true);else File.Delete(path);
    }
    public override long Length(string path,CancellationToken token){
        token.ThrowIfCancellationRequested();
        try{Profile.Plain(path);return new FileInfo(path).Length;}
        catch(FileNotFoundException){return -1;}
    }
    public override string Hash(string path,long length,CancellationToken token,Action<long> progress=null,bool prefix=false){
        Profile.Plain(path);
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.SequentialScan))
        using(var sha=new SHA256Cng()){
            if(!prefix&&length>=0&&f.Length!=length)throw new FileChanged(L.T("Ui.FileTransfer.TheFileBeingVerifiedHasChanged"));
            long size=length<0?f.Length:length,left=size;
            byte[] b=new byte[262144];
            while(left>0){
                token.ThrowIfCancellationRequested();
                int n=f.Read(b,0,(int)Math.Min(left,b.Length));
                if(n==0)throw new IOException(L.T("Ui.FileTransfer.TheFileBeingVerifiedHasChanged"));
                sha.TransformBlock(b,0,n,null,0);left-=n;
                if(progress!=null)progress(size-left);
            }
            sha.TransformFinalBlock(b,0,0);
            return BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
        }
    }
    public override void Read(string path,long offset,Action<Stream> consume,CancellationToken token){
        Profile.Plain(path);
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.SequentialScan)){
            f.Position=offset;consume(f);
        }
    }
    public override void Write(string path,long size,long offset,Action<Stream> produce,CancellationToken token){
        if(offset>0)Profile.Plain(path);
        using(var f=new FileStream(path,offset>0?FileMode.Open:FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            if(f.Length!=offset)throw new IOException(L.T("Ui.FileTransfer.TheTemporaryFileHasChangedTry"));
            f.Position=offset;produce(f);f.Flush(true);
        }
    }
}

// A shell-v2 channel keeps binary stdout separate from diagnostics and returns the command's exit status.
internal sealed class PhoneFiles : FileStore {
    public const string Root="/sdcard";
    readonly string selector;
    int endpoint;
    internal readonly string Connection;
    internal string DeviceKey {get;private set;}
    internal PhoneFiles(Phone p){
        if(!Regex.IsMatch(p.Id,@"\A[A-Za-z0-9_.:-]+\z"))throw new IOException(L.T("Ui.FileTransfer.InvalidPhoneConnectionDetails"));
        Connection=p.Id+"#"+p.Transport;
        selector=Regex.IsMatch(p.Transport??"",@"\A[0-9]+\z")?"host:transport-id:"+p.Transport:"host:transport:"+p.Id;
    }
    internal void Identify(){
        if(!selector.StartsWith("host:transport-id:"))throw new IOException(L.T("Ui.FileTransfer.ReconnectThePhoneToConfirmIts"));
        using(var deadline=new CancellationTokenSource(8500)){
            string[] fields=Text("settings get secure android_id; getprop ro.serialno; getprop persist.adb.wifi.guid",deadline.Token)
                .Replace("\r","").Split('\n');
            string id=fields[0].Trim();
            string serial=fields.Length>1?fields[1].Trim():"";
            string guid=fields.Length>2?fields[2].Trim():"";
            if(!Regex.IsMatch(id,@"\A[0-9a-fA-F]{8,32}\z")||id.All(c=>c=='0')||id=="9774d56d682e549c")id="";
            if(!Regex.IsMatch(serial,@"\A[a-zA-Z0-9_.-]{5,96}\z")||serial=="unknown")serial="";
            if(id==""&&serial==""&&!Regex.IsMatch(guid,@"\Aadb-[a-zA-Z0-9_.-]{8,120}\z"))
                throw new IOException(L.T("Ui.FileTransfer.CouldntIdentifyTheOriginalPhoneReconnect"));
            string stable=id!=""?"android:"+id:serial!=""?"serial:"+serial:"wifi:"+guid;
            using(var hash=SHA256.Create())DeviceKey=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(stable))).Replace("-","").ToLowerInvariant();
        }
    }
    public override string Child(string parent,string name){
        if(string.IsNullOrEmpty(name)||name=="."||name==".."||name.Contains("/")||name.Any(char.IsControl))
            throw new IOException(L.T("Ui.FileTransfer.InvalidFileNameOnPhone"));
        return parent+"/"+name;
    }
    internal static string Quote(string path){
        if(!(path==Root||path.StartsWith(Root+"/",StringComparison.Ordinal))||path.Any(char.IsControl)||
            path.Split('/').Skip(1).Any(s=>s==""||s=="."||s==".."))throw new IOException(L.T("Ui.FileTransfer.OnlySharedStorageOnThePhone"));
        return "'"+path.Replace("'","'\\''")+"'";
    }
#if TEST
    internal int TestPort;
#endif
    void Run(string script,CancellationToken token,Action<Stream> input,Action<Stream> output){
        token.ThrowIfCancellationRequested();
        int current;
#if TEST
        if(TestPort!=0)current=TestPort;else
#endif
        current=Bridge.Server.FilePort();
        Interlocked.CompareExchange(ref endpoint,current,0);
        if(endpoint!=current)throw new FileLinkLost(L.T("Ui.FileTransfer.WaitingToReconnect"));
        FileChannel.Run(current,selector,script,token,input,output);
    }
    // Refuse symlinks below /sdcard, including ancestors of folders refreshed after navigation.
    static string Guard(string path){
        string quoted=Quote(path);
        return "base=$(cd -P "+Quote(Root)+" && pwd -P) || exit 1; dir="+quoted+"; cd -P \"$dir\" || exit 1; "+
            "[ \"$(pwd -P)\" = \"$base${dir#/sdcard}\" ] || exit 1; ";
    }
    static string Parent(string path){
        if(path==Root)throw new IOException(L.T("Ui.FileTransfer.CantModifyTheRootOfPhone"));
        return path.Substring(0,path.LastIndexOf('/'));
    }
    string Text(string command,CancellationToken token){
        using(var result=new MemoryStream()){
            Run(command,token,null,s=>s.CopyTo(result));
            return new UTF8Encoding(false,true).GetString(result.ToArray());
        }
    }
    // NUL-delimited names, batched stat calls. Do not parse ls or interpolate names into a shell loop.
    internal const string Listing=@"batch(){ printf '%s\0' ""$@""; printf '\0'; stat -c '%f %s %Y' ""$@"" || exit 1; printf '\0'; }
set --
for f in ./* ./.[!.]* ./..?*; do
  [ -e ""$f"" ] || continue
  set -- ""$@"" ""$f""
  if [ $# -ge 128 ]; then batch ""$@""; set --; fi
done
if [ $# -gt 0 ]; then batch ""$@""; fi";
    public override List<FileItem> List(string path,CancellationToken token){
        return Parse(path,Text(Guard(path)+"[ -r . ] || exit 1; "+Listing.Replace("\r",""),token));
    }
    internal List<FileItem> Parse(string path,string data){
        var fields=data.Split('\0');int i=0;
        var items=new List<FileItem>();
        while(i<fields.Length-1){
            int first=i;
            while(i<fields.Length&&fields[i]!="")i++;
            if(i+1>=fields.Length)throw new IOException(L.T("Ui.FileTransfer.IncompleteFileListFromPhone"));
            string[] stats=fields[i+1].Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries);
            if(stats.Length!=i-first)throw new IOException(L.T("Ui.FileTransfer.TheFolderHasChangedRefreshTo"));
            for(int j=0;j<stats.Length;j++){
                string entry=fields[first+j];
                if(!entry.StartsWith("./",StringComparison.Ordinal))throw new IOException(L.T("Ui.FileTransfer.UnexpectedFileNameOnPhone"));
                var values=stats[j].Split(' ');
                int type=Convert.ToInt32(values[0],16)&0xf000;
                if(type!=0x4000&&type!=0x8000)continue;
                string name=entry.Substring(2);
                if(name.Any(char.IsControl))continue;
                items.Add(new FileItem{Name=name,Path=Child(path,name),Folder=type==0x4000,Size=long.Parse(values[1]),
                    Modified=DateTimeOffset.FromUnixTimeSeconds(long.Parse(values[2])).LocalDateTime});
            }
            i+=2;
        }
        if(i!=fields.Length-1||fields[i]!="")throw new IOException(L.T("Ui.FileTransfer.IncompleteFileListFromPhone"));
        return items;
    }
    public override void Make(string path,CancellationToken token){
        Run(Guard(Parent(path))+"mkdir "+Quote(path),token,null,null);
    }
    public override void Move(string from,string to,bool folder,bool replace,CancellationToken token){
        if(Parent(from)!=Parent(to))throw new IOException(L.T("Ui.FileTransfer.TheDestinationFolderHasChanged"));
        string a=Quote(from),b=Quote(to);
        string ensure=replace?"[ ! -d "+b+" ] && [ ! -L "+b+" ]":"[ ! -e "+b+" ] && [ ! -L "+b+" ]";
        Run(Guard(Parent(to))+ensure+" && mv "+(replace?"-f ":"-n ")+a+" "+b+" && [ ! -e "+a+" ]",token,null,null);
    }
    public override void Delete(string path,bool folder,CancellationToken token){
        Run(Guard(Parent(path))+(folder?"rm -r ":"rm -f ")+Quote(path),token,null,null);
    }
    public override long Length(string path,CancellationToken token){
        string q=Quote(path);
        string s=Text(Guard(Parent(path))+"[ ! -L "+q+" ] || exit 1; if [ -f "+q+" ]; then stat -c %s "+q+"; else echo -1; fi",token);
        return long.Parse(s.Trim());
    }
    internal const int HashBlock=16*1024*1024;
    public override string Hash(string path,long length,CancellationToken token,Action<long> progress=null,bool prefix=false){
        string q=Quote(path);
        string guard=Guard(Parent(path))+"[ -f "+q+" ] && [ ! -L "+q+" ] || exit 1; ";
        if(!prefix&&length>=0)guard+="[ \"$(stat -c %s "+q+")\" = "+length+" ] || exit 1; ";
        // Keep a single SHA-256 stream on the device. FD 3 reports only completed blocks
        // over ADB. The explicit end marker also detects a failed producer in the pipe.
        long blocks=length>0?(length-1)/HashBlock:0;
        string last=prefix?"head -c "+(length-blocks*HashBlock):"cat";
        string s=null;
        if(blocks==0&&!prefix)s=Text(guard+"sha256sum < "+q,token);
        else{
            string cmd="exec 3>&1; { n="+blocks+"; while [ \"$n\" -gt 0 ]; do "+
                "head -c "+HashBlock+" || exit 1; echo + >&3; n=$((n-1)); done; "+
                last+" || exit 1; echo end >&3; } < "+q+" | sha256sum";
            Run(guard+cmd,token,null,stream=>{
                using(var lines=new StreamReader(stream,Encoding.ASCII,false,1024,true)){
                    for(long n=1;n<=blocks;n++){
                        if(lines.ReadLine()!="+")throw new IOException(L.T("Ui.FileTransfer.VerificationDataFromThePhoneIs"));
                        if(progress!=null)progress(n*HashBlock);
                    }
                    if(lines.ReadLine()!="end")throw new IOException(L.T("Ui.FileTransfer.ThePhoneDidntFinishReadingThe"));
                    s=lines.ReadLine()??"";
                }
            });
        }
        if(!Regex.IsMatch(s,@"^[a-fA-F0-9]{64}\s"))throw new IOException(L.T("Ui.FileTransfer.ThePhoneCouldntCompleteSHA256"));
        if(progress!=null&&length>=0)progress(length);
        return s.Substring(0,64).ToLowerInvariant();
    }
    public override void Read(string path,long offset,Action<Stream> consume,CancellationToken token){
        string q=Quote(path);
        string read=offset==0?"cat ":"tail -c +"+(offset+1)+" ";
        Run(Guard(Parent(path))+"[ -f "+q+" ] && [ ! -L "+q+" ] && "+read+q,token,null,consume);
    }
    public override void Write(string path,long size,long offset,Action<Stream> produce,CancellationToken token){
        string q=Quote(path);
        string write=offset==0?"set -C; cat > "+q:
            "[ -f "+q+" ] && [ ! -L "+q+" ] && [ \"$(stat -c %s "+q+")\" = "+offset+" ] && cat >> "+q;
        Run(Guard(Parent(path))+write+" && [ \"$(stat -c %s "+q+")\" = "+size+" ]",token,produce,null);
    }
}

internal enum Conflict { Keep, Skip, Replace }
internal enum JobStatus { Waiting, Running, Done, Skipped, Failed, Canceled, Paused, Offline, Changed, Removing }
internal sealed partial class TransferJob : System.ComponentModel.INotifyPropertyChanged {
    public FileStore Source,Target;
    public FileItem Item;
    public string Destination,Error;
    public bool Replace,NoRetry;
    public JobStatus Status;
    public CancellationTokenSource Cancel;
    public long Done;
    public readonly System.Diagnostics.Stopwatch Clock=new System.Diagnostics.Stopwatch();
    public string Name {get{return Item.Name;}}
    public string Direction {get;set;}
    public bool Past;
    public long Created=DateTime.UtcNow.Ticks;
    public string Stage;
    public string Subtitle {get{return (Past?new DateTime(Created,DateTimeKind.Utc).ToLocalTime().ToString("MM-dd HH:mm",L.Culture)+"    ":"")+
        (string.IsNullOrEmpty(Error)?(Stage!=null&&Status==JobStatus.Done?L.T("Ui.FileTransfer.RestoredToATemporaryFolderOpen"):Direction):Error);}}
    public string Route {get{return Item.Path+"  →  "+Destination;}}
    public long Size {get{return Item.Folder||Status==JobStatus.Skipped?0:Item.Size;}}
    public double Percent {get{return Status==JobStatus.Done?100:Size==0?0:Math.Min(100,Done*100.0/Size);}}
    public string Amount {get{return Item.Folder?(Status==JobStatus.Done?L.T("Ui.FileTransfer.EmptyFolder"):L.T("Ui.FileTransfer.Folder")):FileItem.Units(Done)+" / "+FileItem.Units(Item.Size);}}
    public double Speed {get{return Status==JobStatus.Running&&Phase==null?Math.Max(0,Done-StartedAt)/Math.Max(.1,Clock.Elapsed.TotalSeconds):0;}}
    public string Hint {get{return string.IsNullOrEmpty(Error)?Route+
        (Status==JobStatus.Done&&Fingerprint!=null?"\nSHA-256  "+Fingerprint:""):Error;}}
    public string Label {get{
        switch(Status){
            case JobStatus.Running:return Cancel!=null&&Cancel.IsCancellationRequested?L.T("Ui.FileTransfer.Stopping"):Phase??((Done>0&&Percent<.1?"<0.1":Percent.ToString("0.#",L.Culture))+"%   ·   "+FileItem.Units(Speed)+"/s");
            case JobStatus.Paused:return L.T("Ui.FileTransfer.Paused");
            case JobStatus.Offline:return L.T("Ui.Wizard.WaitingForAPhone");
            case JobStatus.Changed:return L.T("Ui.FileTransfer.RestartRequired");
            case JobStatus.Removing:return L.T("Ui.FileTransfer.CleanupPending");
            case JobStatus.Done:return Fingerprint==null?L.T("Ui.FileTransfer.Done"):L.T("Ui.FileTransfer.DoneVerified");
            case JobStatus.Skipped:return L.T("Ui.FileTransfer.Skipped");
            case JobStatus.Failed:return L.T("Ui.FileTransfer.Failed");
            case JobStatus.Canceled:return L.T("Ui.FileManager.Canceled");
            default:return L.T("Ui.FileTransfer.Queued");
        }
    }}
    public bool Pending {get{return Status==JobStatus.Running||Status==JobStatus.Waiting;}}
    public bool IsWaiting {get{return Status==JobStatus.Waiting;}}
    public bool Failed {get{return Status==JobStatus.Failed||Status==JobStatus.Changed;}}
    public bool CanRetry {get{return !NoRetry&&(Failed||Status==JobStatus.Canceled);}}
    public string ActionText {get{return Status==JobStatus.Done&&Stage!=null?L.T("Ui.FileManager.OpenFolder"):Past?"":Pending||Status==JobStatus.Offline?L.T("Ui.FileTransfer.Pause"):Status==JobStatus.Paused?L.T("Ui.FileTransfer.Resume"):Status==JobStatus.Changed?L.T("Ui.FileTransfer.Restart"):CanRetry?L.T("Ui.FileTransfer.Retry"):"";}}
    public string CancelText {get{return ActiveRecord?L.T("Ui.Tray.Cancel"):"";}}
    public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
    public void Refresh(){
        if(PropertyChanged!=null)PropertyChanged(this,new System.ComponentModel.PropertyChangedEventArgs(""));
    }
    public string PartId=Guid.NewGuid().ToString("N");
    public string Part {get{return Target.Child(Parent,".ssm-r-"+PartId+".part");}}
    public string Fingerprint,PreviousHash;
    volatile string phase;
    volatile int checkTenths=-1;
    public string Phase {get{var key=phase;return key==null?null:L.Caption(key);}set{checkTenths=-1;phase=value;}}
    public bool Checking {get{return Status==JobStatus.Running&&phase!=null&&checkTenths>=0&&(Cancel==null||!Cancel.IsCancellationRequested);}}
    public double CheckPercent {get{return Math.Max(0,checkTenths)/10.0;}}
    public string CheckText {get{return CheckPercent.ToString("0.#",L.Culture)+"%";}}
    internal void CheckProgress(long bytes,long size,int start=0,int span=1000){
        checkTenths=start+(size<=0?span:(int)Math.Min(span,bytes*(double)span/size));
    }
    string Verify(string title,FileStore store,string path,long size,CancellationToken token){
        Phase=title;checkTenths=0;
        return store.Hash(path,size,token,n=>CheckProgress(n,size));
    }
    string DestinationHash(CancellationToken token){
        long size=Target.Length(Destination,token);
        return size<0?"":Verify("Ui.FileTransfer.CheckingTarget",Target,Destination,size,token);
    }
    public long StartedAt;
    public volatile JobStatus StopAs=JobStatus.Canceled;
    public bool ActiveRecord {get{return Pending||Status==JobStatus.Paused||Status==JobStatus.Offline||CanRetry&&Status!=JobStatus.Canceled;}}
    public void Run(CancellationToken token,Action tick,Action checkpoint=null){
        token.ThrowIfCancellationRequested();
        string temp=Part;
        try{
            Phase="Ui.FileTransfer.CheckingSource";
            if(Source.Length(Item.Path,token)!=Size)throw new FileChanged(L.T("Ui.FileTransfer.TheSourceFileSizeChangedConfirm"));
            string hash=Verify("Ui.FileTransfer.CheckingSource",Source,Item.Path,Size,token);
            if(Fingerprint!=null&&Fingerprint!=hash)throw new FileChanged(L.T("Ui.FileTransfer.TheSourceFileContentsChangedConfirm"));
            long offset=Target.Length(temp,token);
            if(offset<0&&Fingerprint!=null&&Target.Length(Destination,token)==Size&&Verify("Ui.FileTransfer.CheckingTarget",Target,Destination,Size,token)==hash){
                Done=Size;return;
            }
            if(Replace){
                string current=DestinationHash(token);
                if(PreviousHash!=null&&PreviousHash!=current)throw new FileChanged(L.T("Ui.FileTransfer.TheDestinationFileChangedItsContents"));
                PreviousHash=current;
            }
            if(Fingerprint==null&&offset>=0)throw new FileChanged(L.T("Ui.FileTransfer.AnotherTemporaryFileAlreadyExists"));
            Fingerprint=hash;
            if(checkpoint!=null)checkpoint();
            token.ThrowIfCancellationRequested();
            if(offset>Size)throw new FileChanged(L.T("Ui.FileTransfer.UnexpectedTemporaryFileSize"));
            if(offset>0){
                Phase="Ui.FileTransfer.CheckingOffset";checkTenths=0;
                // One continuous percentage for both sides. A complete part only needs one pass.
                int split=offset==Size?1000:500;
                string received=Target.Hash(temp,offset,token,n=>CheckProgress(n,offset,0,split));
                string expected=offset==Size?hash:Source.Hash(Item.Path,offset,token,n=>CheckProgress(n,offset,split,500),true);
                if(received!=expected)
                    throw new FileChanged(L.T("Ui.FileTransfer.ThePartialCopyDidntMatchNo"));
            }
            if(offset==0){Target.Delete(temp,false,token);offset=-1;}
            Done=StartedAt=Math.Max(0,offset);
            Clock.Restart();Phase=null;
            if(offset<Size){
                Source.Read(Item.Path,StartedAt,input=>Target.Write(temp,Size,StartedAt,output=>{
                    byte[] buffer=new byte[131072];int count;
                    while((count=input.Read(buffer,0,buffer.Length))>0){
                        token.ThrowIfCancellationRequested();
                        if(count>Size-Done)throw new FileChanged(L.T("Ui.FileTransfer.TheSourceFileSizeChanged"));
                        output.Write(buffer,0,count);
                        Interlocked.Add(ref Done,count);
                        if(tick!=null)tick();
                    }
                },token),token);
            }
            token.ThrowIfCancellationRequested();
            if(Done!=Size||Target.Length(temp,token)!=Size||
               (offset!=Size&&Verify("Ui.FileTransfer.VerifyingCopy",Target,temp,Size,token)!=hash))
                throw new FileChanged(L.T("Ui.FileTransfer.SHA256VerificationFailedTheOriginal"));
            if(Replace){
                string current=DestinationHash(token);
                if(current!=PreviousHash)throw new FileChanged(L.T("Ui.FileTransfer.TheDestinationChangedAndWasLeft"));
            }
            token.ThrowIfCancellationRequested();
            Target.Move(temp,Destination,false,Replace&&PreviousHash!="",token);
        }catch{
            if(checkpoint==null&&Fingerprint!=null){
                try{Target.Delete(temp,false,CancellationToken.None);}catch{}
            }
            throw;
        }finally{Phase=null;}
    }
    public string Parent;
}

// Resolve all destination names on one thread before the workers start.
// Reservations also cover jobs that are still writing a temporary file.
internal sealed class FileTransfer {
    readonly FileStore source,target;
    readonly CancellationToken token;
    readonly List<TransferJob> jobs=new List<TransferJob>();
    readonly HashSet<string> reserved;
    public FileTransfer(FileStore source,FileStore target,CancellationToken token,IEnumerable<string> pending){
        this.source=source;this.target=target;this.token=token;
        reserved=new HashSet<string>(pending,StringComparer.OrdinalIgnoreCase);
    }
    public List<TransferJob> Plan(List<FileItem> entries,string folder,Conflict policy){
        Scan(entries,folder,policy,0);
        return jobs;
    }
    void Scan(List<FileItem> entries,string folder,Conflict policy,int depth){
        token.ThrowIfCancellationRequested();
        if(depth>128)throw new IOException(L.T("Ui.FileTransfer.TooManyNestedFoldersTransferIn"));
        var exists=new Dictionary<string,FileItem>(StringComparer.OrdinalIgnoreCase);
        foreach(var e in target.List(folder,token))exists[e.Name]=e;
        foreach(var e in entries){
            token.ThrowIfCancellationRequested();
            try{Prepare(e,folder,policy,depth,exists);}
            catch(OperationCanceledException){throw;}
            catch(Exception ex){
                jobs.Add(new TransferJob{Source=source,Target=target,Item=e,Parent=folder,Destination=folder,
                    Status=JobStatus.Failed,NoRetry=true,Error=ex.GetBaseException().Message+L.T("Ui.FileTransfer.ResolveTheIssueThenDragThe")});
            }
        }
    }
    void Prepare(FileItem e,string folder,Conflict policy,int depth,Dictionary<string,FileItem> exists){
        FileStore.Validate(e.Name);
        string name=e.Name;
        FileItem old;
        bool found=exists.TryGetValue(name,out old);
        string dest=target.Child(folder,name);
        bool busy=reserved.Contains(dest);
        var job=new TransferJob{Source=source,Target=target,Item=e,Parent=folder,Destination=dest};
        if((found||busy)&&policy==Conflict.Skip){job.Status=JobStatus.Skipped;jobs.Add(job);return;}
        if(busy||(found&&policy==Conflict.Keep)){
            string ext=e.Folder?"":Path.GetExtension(name);
            string stem=name.Substring(0,name.Length-ext.Length);
            for(int n=2;exists.ContainsKey(name)||reserved.Contains(target.Child(folder,name));n++)name=stem+" ("+n+")"+ext;
            found=false;
        }
        if(found&&old.Folder!=e.Folder)throw new IOException(L.T("Ui.FileTransfer.AFileAndFolderShareThe"));
        if(found)name=old.Name;
        job.Destination=dest=target.Child(folder,name);
        job.Replace=found;
        exists[name]=new FileItem{Name=name,Folder=e.Folder};
        if(e.Folder){
            var list=source.List(e.Path,token);
            if(!found)target.Make(dest,token);
            if(list.Count==0){job.Status=JobStatus.Done;jobs.Add(job);}
            else Scan(list,dest,policy,depth+1);
        }else{
            reserved.Add(dest);
            jobs.Add(job);
        }
    }
}
