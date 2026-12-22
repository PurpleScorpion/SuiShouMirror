using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

internal sealed class FileItem {
    public string Name {get;set;}
    public string Path;
    public bool Folder {get;set;}
    public long Size;
    public DateTime Modified;
    public string Date {get{return Modified==default(DateTime)?"":Modified.ToString("yyyy-MM-dd HH:mm");}}
    public string Length {get{return Folder?"—":Units(Size);}}
    public string Kind {get{
        if(Folder)return "文件夹";
        string ext=System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
        return ext.Length==0||ext.Length>6?"文件":ext;
    }}
    public static string Units(double bytes){
        string[] units={"B","KB","MB","GB","TB"};int i=0;
        while(bytes>=1024&&i<units.Length-1){bytes/=1024;i++;}
        return bytes.ToString(i==0?"0":"0.#")+" "+units[i];
    }
}

internal abstract class FileStore {
    public static void Validate(string name){
        if(string.IsNullOrWhiteSpace(name)||name.Length>255||name.EndsWith(" ")||name.EndsWith(".")||
            name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
            Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
            throw new IOException("此名称无法在 Windows 上使用，请换一个名称。");
    }
    public abstract string Child(string parent,string name);
    public abstract List<FileItem> List(string path,CancellationToken token);
    public abstract void Make(string path,CancellationToken token);
    public abstract void Move(string from,string to,bool folder,bool replace,CancellationToken token);
    public abstract void Delete(string path,bool folder,CancellationToken token);
    public abstract void Read(string path,Action<Stream> consume,CancellationToken token);
    public abstract void Write(string path,long size,Action<Stream> produce,CancellationToken token);
}

internal class LocalFiles : FileStore {
    public override string Child(string parent,string name){Validate(name);return Path.Combine(parent,name);}
    public static FileItem Item(string path){
        var info=new FileInfo(path);
        var flags=File.GetAttributes(path);
        if((flags&FileAttributes.ReparsePoint)!=0)throw new IOException("请跳过链接或未下载的云文件："+path);
        bool folder=(flags&FileAttributes.Directory)!=0;
        if(info.Name.Length==0||info.FullName==Path.GetPathRoot(info.FullName))throw new IOException("请先打开磁盘，再选择要传输的内容。");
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
        if(File.Exists(path)||Directory.Exists(path))throw new IOException("已有同名项目。");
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
    public override void Read(string path,Action<Stream> consume,CancellationToken token){
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.SequentialScan))consume(f);
    }
    public override void Write(string path,long size,Action<Stream> produce,CancellationToken token){
        using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))produce(f);
    }
}

// A shell-v2 channel keeps binary stdout separate from diagnostics and returns the command's exit status.
internal sealed class PhoneFiles : FileStore {
    public const string Root="/sdcard";
    readonly string selector;
    int endpoint;
    internal PhoneFiles(Phone p){
        if(!Regex.IsMatch(p.Id,@"\A[A-Za-z0-9_.:-]+\z"))throw new IOException("手机连接信息无效。");
        selector=Regex.IsMatch(p.Transport??"",@"\A[0-9]+\z")?"host:transport-id:"+p.Transport:"host:transport:"+p.Id;
    }
    public override string Child(string parent,string name){
        if(string.IsNullOrEmpty(name)||name=="."||name==".."||name.Contains("/")||name.Any(char.IsControl))
            throw new IOException("手机文件名无效。");
        return parent+"/"+name;
    }
    internal static string Quote(string path){
        if(!(path==Root||path.StartsWith(Root+"/",StringComparison.Ordinal))||path.Any(char.IsControl)||
            path.Split('/').Skip(1).Any(s=>s==""||s=="."||s==".."))throw new IOException("只能访问手机共享存储。");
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
        if(endpoint!=current)throw new IOException("连接已变化，请重新打开文件管理。");
        FileChannel.Run(current,selector,script,token,input,output);
    }
    // Refuse symlinks below /sdcard, including ancestors of folders refreshed after navigation.
    static string Guard(string path){
        string quoted=Quote(path);
        return "base=$(cd -P "+Quote(Root)+" && pwd -P) || exit 1; dir="+quoted+"; cd -P \"$dir\" || exit 1; "+
            "[ \"$(pwd -P)\" = \"$base${dir#/sdcard}\" ] || exit 1; ";
    }
    static string Parent(string path){
        if(path==Root)throw new IOException("不能修改存储根目录。");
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
            if(i+1>=fields.Length)throw new IOException("手机文件列表不完整。");
            string[] stats=fields[i+1].Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries);
            if(stats.Length!=i-first)throw new IOException("目录已发生变化，请刷新。");
            for(int j=0;j<stats.Length;j++){
                string entry=fields[first+j];
                if(!entry.StartsWith("./",StringComparison.Ordinal))throw new IOException("手机文件名异常。");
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
        if(i!=fields.Length-1||fields[i]!="")throw new IOException("手机文件列表不完整。");
        return items;
    }
    public override void Make(string path,CancellationToken token){
        Run(Guard(Parent(path))+"mkdir "+Quote(path),token,null,null);
    }
    public override void Move(string from,string to,bool folder,bool replace,CancellationToken token){
        if(Parent(from)!=Parent(to))throw new IOException("目标目录已更改。");
        string a=Quote(from),b=Quote(to);
        string ensure=replace?"[ ! -d "+b+" ] && [ ! -L "+b+" ]":"[ ! -e "+b+" ] && [ ! -L "+b+" ]";
        Run(Guard(Parent(to))+ensure+" && mv "+(replace?"-f ":"-n ")+a+" "+b+" && [ ! -e "+a+" ]",token,null,null);
    }
    public override void Delete(string path,bool folder,CancellationToken token){
        Run(Guard(Parent(path))+(folder?"rm -r ":"rm -f ")+Quote(path),token,null,null);
    }
    public override void Read(string path,Action<Stream> consume,CancellationToken token){
        string q=Quote(path);
        Run(Guard(Parent(path))+"[ -f "+q+" ] && [ ! -L "+q+" ] && cat "+q,token,null,consume);
    }
    public override void Write(string path,long size,Action<Stream> produce,CancellationToken token){
        string q=Quote(path);
        Run(Guard(Parent(path))+"set -C; cat > "+q+" && [ \"$(stat -c %s "+q+")\" = "+size+" ]",token,produce,null);
    }
}

internal enum Conflict { Keep, Skip, Replace }
internal enum JobStatus { Waiting, Running, Done, Skipped, Failed, Canceled }
internal sealed class TransferJob : System.ComponentModel.INotifyPropertyChanged {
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
    public string Subtitle {get{return string.IsNullOrEmpty(Error)?Direction:Error;}}
    public string Route {get{return Item.Path+"  →  "+Destination;}}
    public long Size {get{return Item.Folder||Status==JobStatus.Skipped?0:Item.Size;}}
    public double Percent {get{return Status==JobStatus.Done?100:Size==0?0:Math.Min(100,Done*100.0/Size);}}
    public string Amount {get{return Item.Folder?(Status==JobStatus.Done?"空文件夹":"文件夹"):FileItem.Units(Done)+" / "+FileItem.Units(Item.Size);}}
    public double Speed {get{return Status==JobStatus.Running?Done/Math.Max(.1,Clock.Elapsed.TotalSeconds):0;}}
    public string Hint {get{return string.IsNullOrEmpty(Error)?Route:Error;}}
    public string Label {get{
        switch(Status){
            case JobStatus.Running:return Cancel!=null&&Cancel.IsCancellationRequested?"正在取消":(Done>0&&Percent<.1?"<0.1":Percent.ToString("0.#"))+"%   ·   "+FileItem.Units(Speed)+"/s";
            case JobStatus.Done:return "已完成";
            case JobStatus.Skipped:return "已跳过";
            case JobStatus.Failed:return "传输失败";
            case JobStatus.Canceled:return "已取消";
            default:return "等待中";
        }
    }}
    public bool Pending {get{return Status==JobStatus.Running||Status==JobStatus.Waiting;}}
    public bool Failed {get{return Status==JobStatus.Failed;}}
    public bool CanRetry {get{return !NoRetry&&(Failed||Status==JobStatus.Canceled);}}
    public string ActionText {get{return Pending?"取消":CanRetry?"重试":"";}}
    public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
    public void Refresh(){
        if(PropertyChanged!=null)PropertyChanged(this,new System.ComponentModel.PropertyChangedEventArgs(""));
    }
    public void Run(CancellationToken token,Action tick){
        token.ThrowIfCancellationRequested();
        string temp=Target.Child(Parent,".ssm-"+Guid.NewGuid().ToString("N")+".part");
        try{
            Source.Read(Item.Path,input=>Target.Write(temp,Size,output=>{
                byte[] buffer=new byte[131072];int count;
                while((count=input.Read(buffer,0,buffer.Length))>0){
                    token.ThrowIfCancellationRequested();
                    if(count>Size-Done)throw new IOException("文件大小已变化，请刷新后重试。");
                    output.Write(buffer,0,count);
                    Interlocked.Add(ref Done,count);
                    if(tick!=null)tick();
                }
            },token),token);
            token.ThrowIfCancellationRequested();
            if(Done!=Size)throw new IOException("文件大小已变化，请刷新后重试。");
            Target.Move(temp,Destination,false,Replace,token);
        }catch{
            try{Target.Delete(temp,false,CancellationToken.None);}catch{}
            throw;
        }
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
        if(depth>128)throw new IOException("目录层级太深，请分批传输。");
        var exists=new Dictionary<string,FileItem>(StringComparer.OrdinalIgnoreCase);
        foreach(var e in target.List(folder,token))exists[e.Name]=e;
        foreach(var e in entries){
            token.ThrowIfCancellationRequested();
            try{Prepare(e,folder,policy,depth,exists);}
            catch(OperationCanceledException){throw;}
            catch(Exception ex){
                jobs.Add(new TransferJob{Source=source,Target=target,Item=e,Parent=folder,Destination=folder,
                    Status=JobStatus.Failed,NoRetry=true,Error=ex.GetBaseException().Message+" 请处理后重新拖入。"});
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
        if(found&&old.Folder!=e.Folder)throw new IOException("同名文件与文件夹冲突，请选择「保留两份」。");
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
