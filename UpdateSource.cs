using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal enum UpdateHost { Auto, GitHub, Gitee, CNB }

internal sealed class UpdateOptions {
    internal bool Enabled=true;
    internal string Day="",Skipped="",Available="";
    internal static string Today {get{return DateTime.Today.ToString("yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture);}}
    internal bool Due {get{return Enabled&&Day!=Today;}}
    internal static UpdateOptions Load(string path){
        try{
            var data=File.ReadAllLines(path);
            if(data.Length==4)return new UpdateOptions{Enabled=data[0]!="off",Day=data[1],Skipped=data[2],Available=data[3]};
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return new UpdateOptions();
    }
    internal bool Save(string path){
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path,new[]{Enabled?"on":"off",Day,Skipped,Available});
            return true;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return false;
    }
}

[DataContract]
internal sealed class MirrorRelease {
    const string Api="https://api.github.com/repos/PurpleScorpion/SuiShouMirror/releases/latest";
    internal const string GitHubRepo="https://github.com/PurpleScorpion/SuiShouMirror";
    internal const string Releases=GitHubRepo+"/releases/";
    const string GiteeApi="https://gitee.com/api/v5/repos/fishsweet/SuiShouMirror/releases/latest";
    internal const string GiteeRepo="https://gitee.com/fishsweet/SuiShouMirror";
    internal const string GiteeReleases=GiteeRepo+"/releases/";
    internal const string CNBRepo="https://cnb.cool/purplescorpion-2026/SuiShouMirror";
    internal bool Gitee {get;private set;}
    internal string Source {get{return Gitee?"Gitee":"GitHub";}}
    internal string Page {get{return (Gitee?GiteeReleases:Releases)+"tag/"+tag_name;}}
    UpdateHost downloadHost;
    internal string DownloadSource {get{return downloadHost==UpdateHost.Auto?null:downloadHost.ToString();}}
    const int Limit=96*1024*1024;
    // Fields below are populated by DataContractJsonSerializer.
#pragma warning disable 0649
    [DataContract]
    sealed class Asset {
        [DataMember] internal string name,browser_download_url,digest,state;
        [DataMember] internal long size;
    }
    [DataMember(IsRequired=true)] internal string tag_name;
    [DataMember] bool? draft;
    [DataMember(IsRequired=true)] bool prerelease;
    [DataMember] string body;
    [DataMember] Asset[] assets;
#pragma warning restore 0649
    Asset package;
    internal string Title {get{return "随手投屏 "+tag_name;}}
    internal string FileName {get{return Title+".exe";}}
    internal bool CanDownload {get{return package!=null;}}
    // Keep the release body intact for download verification. Parse both languages
    // once, then select the visible text when the update window is drawn.
    string chineseNotes,englishNotes,originalNotes;
    string LocalNotes {get{return L.Chinese?chineseNotes:englishNotes;}}
    internal bool ShowOriginalNotes {get{return LocalNotes==null&&originalNotes!=null;}}
    internal string Summary {get{return LocalNotes??originalNotes??L.T("Ui.UpdateSource.NoReleaseNotesWereProvided");}}

    static string NoteText(StringBuilder lines){
        string text=lines.ToString().Trim();
        if(text.Length==0)return null;
        if(text.Length<=2400)return text;
        return text.Substring(0,char.IsHighSurrogate(text[2399])?2399:2400)+"…";
    }
    void ReadNotes(){
        var legacy=new StringBuilder();
        var zh=new StringBuilder();
        var en=new StringBuilder();
        var target=legacy;
        foreach(string raw in (body??"").Split('\n')){
            string line=raw.Trim();
            if(line=="## 简体中文"){target=zh;continue;}
            if(line.Equals("## English",StringComparison.OrdinalIgnoreCase)){target=en;continue;}
            if(line.StartsWith("## 下载")||line.StartsWith("## Downloads",StringComparison.OrdinalIgnoreCase)||
                line.StartsWith("### SHA")||line.StartsWith("## SHA"))break;
            if(target!=legacy&&line.StartsWith("## ")){target=null;continue;}
            // Keep scanning for the second language even after the first one fills up.
            if(target==null||target.Length>2400||line==""||line.StartsWith("#")||line.StartsWith("[")||
                (target==legacy&&line.StartsWith("Windows ")))continue;
            line=line.Replace("**","").Replace("\u0060","").Trim();
            if(line.StartsWith("- "))line="•  "+line.Substring(2);
            target.AppendLine(line);
        }
        chineseNotes=NoteText(zh);
        englishNotes=NoteText(en);
        originalNotes=chineseNotes??englishNotes??NoteText(legacy);
    }
    internal static Version Number(string tag){
        Version n;
        return tag!=null&&Regex.IsMatch(tag,@"\Av[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z")&&
            Version.TryParse(tag.Substring(1),out n)&&"v"+n==tag?n:null;
    }
    internal static bool Newer(string tag,string current){
        var latest=Number(tag);var installed=Number(current);
        return latest!=null&&installed!=null&&latest>installed;
    }
    internal bool Installer {get;private set;}
    string AssetName {get{return "SuiShouMirror-"+tag_name+"-win-x64"+(Installer?"-setup.exe":".zip");}}
    // The order is shared by automatic downloads and the download selector.
    internal static UpdateHost[] DownloadHosts {get{return new[]{UpdateHost.CNB,UpdateHost.GitHub};}}
    internal static string DownloadRoot(UpdateHost host){
        switch(host){
            case UpdateHost.CNB:return CNBRepo+"/-/releases/download/";
            case UpdateHost.GitHub:return Releases+"download/";
            default:throw new ArgumentOutOfRangeException("host");
        }
    }
    internal string AssetUrl(UpdateHost host){return DownloadRoot(host)+tag_name+"/"+AssetName;}
    internal static MirrorRelease Parse(Stream stream,bool mirror=false,bool installer=false){
        var r=(MirrorRelease)new DataContractJsonSerializer(typeof(MirrorRelease)).ReadObject(stream);
        if(r==null||r.draft==true||(!mirror&&r.draft==null)||r.prerelease||Number(r.tag_name)==null)
            throw new InvalidDataException(L.T("Ui.UpdateSource.InvalidStableReleaseInformation"));
        r.ReadNotes();
        r.Gitee=mirror;r.Installer=installer;
        if(mirror){
            // Gitee publishes metadata only. Ignore all attachment URLs, including those on older releases.
            var sums=Regex.Matches(r.body??"", @"(?im)^-[ \t]+"+(installer?"SETUP":"ZIP")+@"[ \t\u3000]+([a-f0-9]{64})[ \t]*\r?$");
            if(sums.Count==1)r.package=new Asset{name=r.AssetName,digest="sha256:"+sums[0].Groups[1].Value};
        }else{
            var asset=(r.assets??new Asset[0]).SingleOrDefault(a=>a!=null&&a.name==r.AssetName&&
                a.browser_download_url==r.AssetUrl(UpdateHost.GitHub));
            if(asset!=null&&asset.state=="uploaded"&&asset.size>0&&asset.size<=Limit&&
                Regex.IsMatch(asset.digest??"",@"\Asha256:[a-fA-F0-9]{64}\z"))r.package=asset;
        }
        return r;
    }
    internal static bool RedirectAllowed(Uri next,UpdateHost host){
        if(next.Scheme!="https"||!next.IsDefaultPort||next.UserInfo!="")return false;
        if(host==UpdateHost.CNB)return next.Host=="asset.cnb.cool";
        return host==UpdateHost.GitHub&&
            (next.Host=="release-assets.githubusercontent.com"||next.Host=="objects.githubusercontent.com");
    }
#if TEST
    internal static Action<UpdateHost,bool> BeforeRequest;
#endif
    // Fixed public endpoints, no token, cookies, machine identifiers or ADB data.
    static void Fetch(string address,Stream output,long max,bool asset,UpdateHost host,CancellationToken cancel,IProgress<int> progress){
        // The .NET Framework compiler targets legacy TLS defaults. Only change this process.
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        cancel.ThrowIfCancellationRequested();
#if TEST
        if(BeforeRequest!=null)BeforeRequest(host,asset);
#endif
        var uri=new Uri(address);
        for(int hop=0;hop<4;hop++){
            cancel.ThrowIfCancellationRequested();
            var req=(HttpWebRequest)WebRequest.Create(uri);
            req.UserAgent="SuiShouMirror/"+typeof(MirrorRelease).Assembly.GetName().Version.ToString(3);
            req.Accept=asset?"application/octet-stream":host==UpdateHost.Gitee?"application/json":"application/vnd.github+json";
            req.AllowAutoRedirect=false;req.Timeout=asset?20000:8000;req.ReadWriteTimeout=req.Timeout;
            using(cancel.Register(req.Abort))
            using(var response=(HttpWebResponse)req.GetResponse()){
                int code=(int)response.StatusCode;
                if(code>=300&&code<400&&asset){
                    var next=new Uri(uri,response.Headers["Location"]);
                    if(!RedirectAllowed(next,host))
                        throw new InvalidDataException(L.T("Ui.UpdateSource.DownloadURLVerificationFailed"));
                    uri=next;continue;
                }
                if(code!=200||response.ContentLength>max)throw new InvalidDataException(L.T("Ui.UpdateSource.UnexpectedResponse"));
                long total=asset&&response.ContentLength>0?response.ContentLength:max;
                using(var input=response.GetResponseStream()){
                    var buffer=new byte[65536];int read,previous=-1;long count=0;
                    while((read=input.Read(buffer,0,buffer.Length))>0){
                        cancel.ThrowIfCancellationRequested();
                        count+=read;
                        if(count>max)throw new InvalidDataException(L.T("Ui.UpdateSource.UnexpectedDownloadSize"));
                        output.Write(buffer,0,read);
                        int pct=(int)(count*98/total);
                        if(progress!=null&&pct>previous){progress.Report(pct);previous=pct;}
                    }
                    if(asset&&response.ContentLength>=0&&count!=response.ContentLength)throw new InvalidDataException(L.T("Ui.UpdateSource.IncompleteDownload"));
                }
                return;
            }
        }
        throw new InvalidDataException(L.T("Ui.UpdateSource.TooManyRedirects"));
    }
    static bool Recoverable(Exception e){
        return e is WebException||e is IOException||e is InvalidDataException||e is SerializationException||
            e is System.Xml.XmlException||e is InvalidOperationException||e is FormatException||e is ArgumentException;
    }
    static MirrorRelease Query(bool mirror,CancellationToken cancel,bool installer){
        using(var json=new MemoryStream()){
            Fetch(mirror?GiteeApi:Api,json,1024*1024,false,mirror?UpdateHost.Gitee:UpdateHost.GitHub,cancel,null);
            json.Position=0;return Parse(json,mirror,installer);
        }
    }
    internal static MirrorRelease Latest(CancellationToken cancel,UpdateHost source=UpdateHost.Auto,bool installer=false){
        if(source==UpdateHost.CNB)throw new ArgumentException(L.T("Ui.UpdateSource.CNBIsOnlyAvailableForDownloads"),"source");
        if(source!=UpdateHost.Auto)return Query(source==UpdateHost.Gitee,cancel,installer);
        MirrorRelease primary=null;
        try{
            primary=Query(false,cancel,installer);
            if(primary.CanDownload)return primary;
        }catch(Exception e){if(!Recoverable(e))throw;}
        cancel.ThrowIfCancellationRequested();
        try{
            var secondary=Query(true,cancel,installer);
            if(primary==null||primary.tag_name==secondary.tag_name&&secondary.CanDownload)return secondary;
        }catch(Exception e){if(primary==null||!Recoverable(e))throw;}
        return primary;
    }
    static string Hash(Stream input){
        input.Position=0;
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();
    }
    internal string Download(string folder,CancellationToken cancel,IProgress<int> progress,UpdateHost source=UpdateHost.Auto){
        if(!CanDownload)throw new InvalidDataException();
        var hosts=DownloadHosts;
        if(source!=UpdateHost.Auto){
            if(!hosts.Contains(source))throw new ArgumentOutOfRangeException("source");
            hosts=new[]{source};
        }
        using(var zip=new MemoryStream((int)package.size)){
            // Every attempt keeps the tag and digest from the original version check.
            for(int attempt=0;attempt<hosts.Length;attempt++){
                var host=hosts[attempt];
                cancel.ThrowIfCancellationRequested();
                downloadHost=host;
                if(progress!=null)progress.Report(0);
                zip.SetLength(0);zip.Position=0;
                try{
                    Fetch(AssetUrl(host),zip,package.size>0?package.size:Limit,true,host,cancel,progress);
                    VerifyPackage(zip);
                    break;
                }catch(Exception e){
                    cancel.ThrowIfCancellationRequested();
                    if(attempt+1>=hosts.Length||!Recoverable(e))throw;
                }
            }
            cancel.ThrowIfCancellationRequested();
            if(Installer)return SaveSetup(zip,cancel);
            try{return Unpack(zip,folder,cancel);}
            catch(UnauthorizedAccessException){if(Installation.Installed)throw;}
            catch(IOException){if(Installation.Installed)throw;}
            cancel.ThrowIfCancellationRequested();
            // Read-only program folders and portable drives may not support Internet zone metadata.
            return Unpack(zip,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SuiShouMirror","Updates"),cancel);
        }
    }
    string verifiedHash;
    void VerifyPackage(Stream zip){
        if(!CanDownload||zip.Length<=0||zip.Length>Limit||(package.size>0&&zip.Length!=package.size)||
            !("sha256:"+Hash(zip)).Equals(package.digest,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(L.T("Ui.UpdateSource.PackageVerificationFailed"));
    }
#if TEST
    internal string Extract(Stream zip,string folder,CancellationToken cancel){
        VerifyPackage(zip);return Installer?SaveSetup(zip,cancel):Unpack(zip,folder,cancel);
    }
#endif
    string setupId;
    string SaveSetup(Stream input,CancellationToken cancel){
        string id=Guid.NewGuid().ToString("N"),path=Upgrade.Temp(id);
        using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            try{input.Position=0;input.CopyTo(output);}
            catch{output.Dispose();File.Delete(path);throw;}
        }
        try{
            cancel.ThrowIfCancellationRequested();
            var info=AssemblyName.GetAssemblyName(path);
            if(info.Name!=Title+" 安装版"||info.Version.ToString(3)!=tag_name.Substring(1)||
               !package.digest.Equals("sha256:"+Installation.Digest(path),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("Ui.UpdateSource.TheInstallerDoesntMatchThisVersion"));
            MarkDownload(path);
            cancel.ThrowIfCancellationRequested();
            setupId=id;verifiedHash=package.digest.Substring(7);
            return path;
        }catch{File.Delete(path);throw;}
    }
    internal void DiscardSetup(){
        if(setupId!=null)Upgrade.DeleteTemp(setupId,verifiedHash);
        setupId=null;
    }
    string Unpack(Stream zip,string folder,CancellationToken cancel){
        zip.Position=0;
        using(var archive=new ZipArchive(zip,ZipArchiveMode.Read,true)){
            var entry=archive.Entries.SingleOrDefault(e=>e.FullName.Replace('\\','/')=="便携版/"+FileName);
            if(entry==null||entry.Length<1||entry.Length>Limit)throw new InvalidDataException(L.T("Ui.UpdateSource.MatchingExecutableNotFound"));
            Directory.CreateDirectory(folder);
            string tmp=Path.Combine(folder,".ssm-"+Guid.NewGuid().ToString("N")+".part");
            try{
                using(var dest=new FileStream(tmp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                using(var src=entry.Open()){
                    var buf=new byte[65536];int read;
                    while((read=src.Read(buf,0,buf.Length))>0){
                        cancel.ThrowIfCancellationRequested();
                        if(dest.Length+read>entry.Length)throw new InvalidDataException();
                        dest.Write(buf,0,read);
                    }
                    if(dest.Length!=entry.Length)throw new InvalidDataException();
                    verifiedHash=Hash(dest);
                }
                var id=AssemblyName.GetAssemblyName(tmp);
                if(id.Name!=Title||"v"+id.Version.ToString(3)!=tag_name)throw new InvalidDataException(L.T("Ui.UpdateSource.VersionMismatch"));
                MarkDownload(tmp);
                cancel.ThrowIfCancellationRequested();
                for(int i=0;i<100;i++){
                    var path=Path.Combine(folder,i==0?FileName:Title+" ("+i+").exe");
                    if(File.Exists(path)){
                        using(var existing=File.OpenRead(path))if(Hash(existing)==verifiedHash)return path;
                        continue;
                    }
                    File.Move(tmp,path);
                    return path;
                }
                throw new IOException(L.T("Ui.UpdateSource.NoFileNameAvailable"));
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
    }
    // Preserve the Windows Internet zone on files extracted from the download.
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFile(string path,uint access,int share,IntPtr security,int creation,int flags,IntPtr template);
    void MarkDownload(string file){
        MarkDownload(file,AssetUrl(downloadHost==UpdateHost.Auto?DownloadHosts[0]:downloadHost));
    }
    internal static void MarkDownload(string file,string source){
        using(var h=CreateFile(file+":Zone.Identifier",0x40000000,0,IntPtr.Zero,2,0,IntPtr.Zero)){
            if(h.IsInvalid)throw new IOException(L.T("Ui.UpdateSource.CouldntMarkTheDownloadedFile"));
            using(var writer=new StreamWriter(new FileStream(h,FileAccess.Write),Encoding.ASCII)){
                writer.Write("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl="+source+"\r\n");
            }
        }
    }
    internal void Launch(string path,string installed){
        if(!Newer(tag_name,installed)||verifiedHash==null)throw new InvalidDataException();
        using(var f=File.OpenRead(path)){
            if(!Hash(f).Equals(verifiedHash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(L.T("Ui.UpdateSource.FileChangedAfterDownload"));
            if(Installer){
                if(setupId==null||!Profile.Same(path,Upgrade.Temp(setupId)))throw new InvalidDataException();
                Upgrade.Launch(setupId,Number(tag_name));
                setupId=null;
                return;
            }
            using(var next=Process.Start(new ProcessStartInfo(path,"--after-update"){
                WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=true})){
                if(next==null)throw new IOException(L.T("Ui.UpdateSource.CouldntStartTheNewVersion"));
            }
        }
    }
}
