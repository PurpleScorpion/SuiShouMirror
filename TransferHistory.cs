using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Machine-local paths are never imported from portable profiles or shared layouts.
internal sealed class FileChanged:IOException {
    internal FileChanged(string message):base(message){}
}
internal sealed class TransferHistory {
    internal static string Folder {get{return Path.Combine(Profile.Portable,"Transfers");}}
    internal static bool Any {
        get{try{return Directory.Exists(Folder)&&Directory.EnumerateFiles(Folder,"*.queue").Any();}catch{return false;}}
    }
    internal readonly string Key,PathName;
    readonly byte[] entropy;
    readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=67108864};
    internal TransferHistory(string key,string directory=null){
        if(!Regex.IsMatch(key,@"\A[0-9a-f]{64}\z"))throw new ArgumentException(L.T("Ui.TransferHistory.InvalidDeviceID"));
        Key=key;PathName=Path.Combine(directory??Folder,key+".queue");
        entropy=Encoding.ASCII.GetBytes("SSM-queue-v1-"+key);
    }
    public sealed class Record {
        public string From,To,Part,Hash,OldHash,Error,Stage;
        public bool Upload,Replace,IsFolder,NoRetry,Past;
        public long Created;
        public long Size,Done;
        public JobStatus State;
    }
    public sealed class Page {
        public bool Together;
        public List<Record> Entries=new List<Record>();
    }
    public void Save(IEnumerable<TransferJob> jobs,FileStore mobile,bool together){
        var page=new Page{Together=together};
        foreach(var j in jobs){
            var status=j.Status;
            if(status==JobStatus.Running)
                status=j.Cancel!=null&&j.Cancel.IsCancellationRequested?j.StopAs:JobStatus.Waiting;
            page.Entries.Add(new Record{From=j.Item.Path,To=j.Destination,Upload=j.Target==mobile,Part=j.PartId,Size=j.Item.Size,
                Done=j.Done,Replace=j.Replace,State=status,Hash=j.Fingerprint,OldHash=j.PreviousHash,IsFolder=j.Item.Folder,NoRetry=j.NoRetry,Error=j.Error,
                Stage=j.Stage,Past=j.Past,Created=j.Created});
        }
        string tmp=PathName+".tmp";
        if(page.Entries.Count==0){
            // Do not restore a hidden file manager for an empty queue on the next scan.
            if(File.Exists(tmp)){Profile.Plain(tmp);File.Delete(tmp);}
            if(File.Exists(PathName)){Profile.Plain(PathName);File.Delete(PathName);}
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(PathName));
        byte[] data=ProtectedData.Protect(Encoding.UTF8.GetBytes(json.Serialize(page)),entropy,DataProtectionScope.CurrentUser);
        if(File.Exists(tmp)){Profile.Plain(tmp);File.Delete(tmp);}
        using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(data,0,data.Length);f.Flush(true);}
        if(File.Exists(PathName)){Profile.Plain(PathName);File.Replace(tmp,PathName,null);}
        else File.Move(tmp,PathName);
    }
    public List<TransferJob> Read(FileStore pc,FileStore mobile,out bool together){
        var jobs=new List<TransferJob>();together=false;
        if(!File.Exists(PathName))return jobs;
        Profile.Plain(PathName);
        var page=json.Deserialize<Page>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(PathName),entropy,DataProtectionScope.CurrentUser)));
        together=page.Together;
        foreach(var r in page.Entries){
            if(!Regex.IsMatch(r.Part,@"\A[0-9a-f]{32}\z")||r.Size<0)throw new IOException(L.T("Ui.TransferHistory.InvalidTransferHistoryFormat"));
            if(mobile is PhoneFiles)PhoneFiles.Quote(r.Upload?r.To:r.From);
            string local=r.Upload?r.From:r.To;
            if(!Regex.IsMatch(local,@"^[a-zA-Z]:\\")||local!=Path.GetFullPath(local)||local.IndexOf(':',2)>=0)throw new IOException(L.T("Ui.TransferHistory.InvalidLocalPath"));
            var target=r.Upload?mobile:pc;
            string parent=target is PhoneFiles?r.To.Substring(0,r.To.LastIndexOf('/')):Path.GetDirectoryName(r.To);
            string name=r.From.Substring(Math.Max(r.From.LastIndexOf('/'),r.From.LastIndexOf('\\'))+1);
            var job=new TransferJob{Source=r.Upload?pc:mobile,Target=target,Destination=r.To,Parent=parent,
                Item=new FileItem{Path=r.From,Name=name,Size=r.Size,Folder=r.IsFolder},
                Done=r.Done,PartId=r.Part,Fingerprint=r.Hash,PreviousHash=r.OldHash,Error=L.Diagnostic(r.Error),NoRetry=r.NoRetry,Replace=r.Replace,
                Past=r.Past,Created=r.Created,Stage=r.Stage,
                Direction=(r.Upload?L.T("Ui.FileManager.PCPhone"):L.T("Ui.FileManager.PhonePC"))+"    ·    "+parent,
                Status=r.State==JobStatus.Running?JobStatus.Waiting:r.State};
            if(job.ActiveRecord&&!job.NoRetry){FileStore.Validate(name);FileStore.Validate(Path.GetFileName(r.To));}
            jobs.Add(job);
        }
        return jobs;
    }
    internal static void Purge(){
        if(!Directory.Exists(Folder))return;
        Profile.Plain(Folder);
        foreach(string path in Directory.EnumerateFiles(Folder)){
            if(!Regex.IsMatch(Path.GetFileName(path),@"\A[a-f0-9]{64}\.queue(\.tmp)?\z"))continue;
            Profile.Plain(path);File.Delete(path);
        }
        if(!Directory.EnumerateFileSystemEntries(Folder).Any())Directory.Delete(Folder);
    }
}
