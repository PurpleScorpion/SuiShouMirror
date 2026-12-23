using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Threading;

// These three files are acquired by the user, never from the embedded payload.
// Match the whole original download AND every permitted member before installing.
internal static partial class PlatformTools {
    internal static string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SuiShouMirror","scrcpy-5.1-x64");
    internal const string Terms="https://developer.android.com/studio/terms";
    internal const string ArchiveName="platform-tools_r37.0.4-win.zip";
    const string China="https://googledownloads.cn/android/repository/"+ArchiveName;
    const string International="https://dl.google.com/android/repository/"+ArchiveName;
    const string GoogleHash="03970b47fa3fa4115287c1ed1a47226bbee4d7af467abf42b31ddcdbac02722a";
    const string UpstreamHash="c605b06a5875f54dcceecc499dcee0eca0e3102ecfacf738660c12dbcbdc78d4";
    const int MaxBytes=16*1024*1024;
    sealed class Part {
        internal readonly string Name,Digest;
        internal readonly int Bytes;
        internal Part(string name,int bytes,string digest){Name=name;Bytes=bytes;Digest=digest;}
        internal bool Matches(string path){
            var f=new FileInfo(path);
            return f.Exists && f.Length==Bytes && (f.Attributes&FileAttributes.ReparsePoint)==0 && Installation.Digest(path).Equals(Digest,StringComparison.OrdinalIgnoreCase);
        }
    }
    static readonly Part[] Parts={
        new Part("AdbWinApi.dll",108184,"440711d973a1bec0aa50ba6cc9092c6b20fcc9cabbd96774630ef1eaa3f93e9f"),
        new Part("AdbWinUsbApi.dll",73368,"fbdd4b8e9646df7c8bfbefae742727feb0ec23a364c33885de62dab86af902a5"),
        new Part("adb.exe",8680600,"850de62ff164027a78f23f4ff3e38b1c0b697d84b3271e72f27c345aac02bb5a")
    };
    internal static bool OwnedFile(string path){
        foreach(var part in Parts)if(String.Equals(part.Name,Path.GetFileName(path),StringComparison.OrdinalIgnoreCase))return part.Matches(path);
        return false;
    }
    internal static bool Ready {
        get{
            foreach(var part in Parts)if(!part.Matches(Path.Combine(Folder,part.Name)))return false;
            return true;
        }
    }
    internal static string Error(Exception e){
        if(e is InvalidDataException)return L.T("Ui.Tools.BadZip");
        if(e is WebException||e is TimeoutException)return L.T("Ui.Tools.DownloadError");
        return L.T("Ui.Tools.FolderError");
    }
    internal struct DownloadProgress {
        readonly bool global;
        internal readonly int Percent;
        internal DownloadProgress(string url,int value){global=url==International;Percent=value;}
        internal string Message {
            get{
                if(Percent<0)return L.T(global?"Ui.Tools.Fallback":"Ui.Tools.Working");
                if(Percent==100)return L.T("Ui.Setup.AdbPrepare");
                return L.F(global?"Ui.Tools.DownloadingGlobal":"Ui.Tools.Downloading",Percent);
            }
        }
    }
    sealed class Package {
        internal string Source;
        internal byte[] Bytes;
    }
#if TEST
    internal static Func<string,CancellationToken,Action<int>,byte[]> TestDownload;
#endif
    internal static void Import(string file){
        using(var input=File.OpenRead(file))Install(input);
    }
    internal static void Prepare(string archive,CancellationToken cancel,IProgress<DownloadProgress> progress){
        cancel.ThrowIfCancellationRequested();
        if(archive!=null){Import(archive);return;}
        var zip=Fetch(cancel,progress);
        cancel.ThrowIfCancellationRequested();
        using(var data=new MemoryStream(zip.Bytes,false))Install(data);
    }
    // Only the request and the pinned ZIP check can trigger a second source.
    // Keep offline imports, extraction and local writes outside this retry loop.
    static Package Fetch(CancellationToken cancel,IProgress<DownloadProgress> progress){
        Exception lastFailure=null;
        foreach(string source in new[]{China,International}){
            cancel.ThrowIfCancellationRequested();
            Action<int> report=value=>{
                if(progress!=null)progress.Report(new DownloadProgress(source,value));
            };
            report(-1);
            byte[] bytes;
            try{
#if TEST
                if(TestDownload!=null)bytes=TestDownload(source,cancel,report);
                else
#endif
                bytes=ReadGoogle(source,cancel,report);
                cancel.ThrowIfCancellationRequested();
                CheckGoogle(bytes);
            }catch(Exception ex){
                // Aborting HttpWebRequest may surface as WebException or IOException.
                cancel.ThrowIfCancellationRequested();
                if(!(ex is WebException||ex is IOException||ex is InvalidDataException||ex is TimeoutException))throw;
                lastFailure=ex;
                continue;
            }
            cancel.ThrowIfCancellationRequested();
            report(100);
            return new Package{Bytes=bytes,Source=source};
        }
        throw new WebException(L.T("Ui.Tools.DownloadError"),lastFailure);
    }
    static void CheckGoogle(byte[] bytes){
        using(var data=new MemoryStream(bytes,false)){
            if(bytes.Length>MaxBytes||!Installation.Digest(data).Equals(GoogleHash,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("Ui.Tools.BadZip"));
        }
    }
    internal static byte[] ReadGoogle(string url,CancellationToken cancel,Action<int> report){
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var request=(HttpWebRequest)WebRequest.Create(url);
        request.Timeout=url==China?10000:25000;
        request.ReadWriteTimeout=url==China?12000:20000;
        request.AllowAutoRedirect=false;
        using(cancel.Register(request.Abort))
        using(var response=(HttpWebResponse)request.GetResponse()){
            if(response.StatusCode!=HttpStatusCode.OK||response.ContentLength>MaxBytes)
                throw new InvalidDataException(L.T("Ui.Tools.BadZip"));
            using(var input=response.GetResponseStream())
            using(var data=new MemoryStream()){
                var buffer=new byte[65536];int count,last=-1;
                while((count=input.Read(buffer,0,buffer.Length))>0){
                    cancel.ThrowIfCancellationRequested();
                    if(data.Length+count>MaxBytes)throw new InvalidDataException(L.T("Ui.Tools.BadZip"));
                    data.Write(buffer,0,count);
                    if(response.ContentLength>0){
                        int value=(int)Math.Min(99,data.Length*100/response.ContentLength);
                        if(value!=last){report(value);last=value;}
                    }
                }
                return data.ToArray();
            }
        }
    }
    static void Install(Stream data){
        if(data.Length>MaxBytes)throw new InvalidDataException(L.T("Ui.Tools.BadZip"));
        string digest=Installation.Digest(data).ToLowerInvariant();
        string prefix=digest==GoogleHash?"platform-tools/":digest==UpstreamHash?"scrcpy-win64-v5.1/":null;
        if(prefix==null)throw new InvalidDataException(L.T("Ui.Tools.BadZip"));
        data.Position=0;
        string folder=Folder;
        Directory.CreateDirectory(folder);
        if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)throw new IOException(L.T("Ui.Tools.FolderError"));
        string stage=Path.Combine(folder,"adb-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try{
            using(var zip=new ZipArchive(data,ZipArchiveMode.Read,true)){
                foreach(var part in Parts){
                    var item=zip.GetEntry(prefix+part.Name);
                    if(item==null||item.Length!=part.Bytes)throw new InvalidDataException(L.T("Ui.Tools.BadZip"));
                    string tmp=Path.Combine(stage,part.Name);
                    item.ExtractToFile(tmp);
                    if(!part.Matches(tmp))throw new InvalidDataException(L.T("Ui.Tools.BadZip"));
                }
            }
            foreach(var part in Parts){
                string path=Path.Combine(folder,part.Name),tmp=Path.Combine(stage,part.Name);
                if(part.Matches(path))continue;
                if(File.Exists(path)){
                    if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException(L.T("Ui.Tools.FolderError"));
                    File.Replace(tmp,path,null);
                }else File.Move(tmp,path);
            }
        }finally{
            foreach(var part in Parts)File.Delete(Path.Combine(stage,part.Name));
            Directory.Delete(stage,false);
        }
    }
}
