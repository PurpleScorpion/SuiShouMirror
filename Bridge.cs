using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Reflection;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Net;
using System.Windows.Media.Imaging;
using QRCoder;

internal class Phone {
    public string Id, Name, Display,Transport;
    public DeviceInfo Info=new DeviceInfo();
    public override string ToString(){return Display??Name;}
}
internal class Service {
    public string Name, Address, Kind;
    public string IP {get {return Address.Split(':')[0];}}
}
internal class Snapshot {
    public List<Phone> Phones=new List<Phone>();
    public List<Service> Services=new List<Service>();
}
internal static class Bridge {
    public static string Bin=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SuiShouMirror","scrcpy-5.1-x64");
    internal static readonly AdbSession Server=new AdbSession();
    static string Adb {get{return Path.Combine(Bin,"adb.exe");}}
    public static Stream Resource(string name){return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);}
    internal static string Hash(Stream s){using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(s)).Replace("-","").ToLowerInvariant();}
    internal static bool Valid(string path,string digest){if(!File.Exists(path))return false;using(var f=File.OpenRead(path))return Hash(f)==digest;}
    internal static bool UseLocalLibraries;
    internal static string ClientBin {get{return UseLocalLibraries?Path.Combine(Bin,"custom"):Bin;}}
    static readonly HashSet<string> Replaceable=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "libusb-1.0.dll","avcodec-63.dll","avformat-63.dll","avutil-61.dll","swresample-7.dll"
    };
    public static void Prepare(){
        if(!PlatformTools.Ready)throw new IOException(L.T("Ui.Tools.Missing"));
        PrepareFiles();
        Server.Start();
        Run("start-server",null,14000);
    }
    internal static void PrepareFiles(){
        string folder=ClientBin;
        Directory.CreateDirectory(folder);
        if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)
            throw new IOException(L.T("Ui.Bridge.ComponentVerificationFailedCopyTheApp"));
        using(var file=Resource("scrcpy.zip")){
            if(Hash(file)!=RuntimeSeal.Sha256)throw new IOException(L.T("Ui.Bridge.ComponentVerificationFailedCopyTheApp"));
            file.Position=0;
            using(var zip=new ZipArchive(file,ZipArchiveMode.Read)){
                foreach(var entry in zip.Entries){
                    string name=entry.Name;
                    if(name=="" || name.EndsWith(".bat") || name.EndsWith(".vbs"))continue;
                    string target=Path.Combine(folder,name);
                    // Only an explicit launch flag opts into the user's isolated DLLs.
                    if(UseLocalLibraries && Replaceable.Contains(name) && File.Exists(target))continue;
                    string digest;
                    using(var s=entry.Open())digest=Hash(s);
                    if(Valid(target,digest))continue;
                    string tmp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try {
                        entry.ExtractToFile(tmp);
                        if(!Valid(tmp,digest))throw new IOException(L.T("Ui.Bridge.ComponentsWereNotFullyExtracted"));
                        if(File.Exists(target))File.Replace(tmp,target,null);else File.Move(tmp,target);
                    } finally {if(File.Exists(tmp))File.Delete(tmp);}
                }
            }
        }
        using(var stream=Resource("qr-license"))
        using(var reader=new StreamReader(stream))File.WriteAllText(Path.Combine(ClientBin,"QRCoder-LICENSE.txt"),reader.ReadToEnd());
        const string notice="scrcpy-smooth-15.exe is a modified scrcpy 5.1 Windows client (https://github.com/Genymobile/scrcpy). SuiShouMirror changes controller.c, scrcpy.c and mouse_uhid.c for local HID touchscreen input (local-touch.h) and legacy pointer pacing (motion.h). Built without USB OTG. Apache License 2.0, see LICENSE.txt.";
        File.WriteAllText(Path.Combine(ClientBin,"scrcpy-smooth-NOTICE.txt"),notice);
        InstallSmoothClient();
    }
    static string SmoothExe {get{return Path.Combine(ClientBin,"scrcpy-smooth-15.exe");}}
    static void InstallSmoothClient(){
        using(var resource=Resource("scrcpy-smooth.exe")){
            var digest=Hash(resource);
            if(Valid(SmoothExe,digest))return;
            resource.Position=0;
            string tmp=SmoothExe+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var f=File.Create(tmp))resource.CopyTo(f);
                if(!Valid(tmp,digest))throw new IOException(L.T("Ui.Bridge.VirtualMouseComponentsAreIncomplete"));
                if(File.Exists(SmoothExe))File.Replace(tmp,SmoothExe,null);else File.Move(tmp,SmoothExe);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
    }
    public static string Run(string args,string secret=null,int timeout=6000) {
        var psi=new ProcessStartInfo(Adb,args){WorkingDirectory=Bin,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        using(var p=Process.Start(Server.Bind(psi))){
            var stdout=p.StandardOutput.ReadToEndAsync();
            var stderr=p.StandardError.ReadToEndAsync();
            if(secret!=null){var buf=Encoding.ASCII.GetBytes(secret+"\n");p.StandardInput.BaseStream.Write(buf,0,buf.Length);p.StandardInput.BaseStream.Flush();Array.Clear(buf,0,buf.Length);}
            p.StandardInput.Close();
            if(!p.WaitForExit(timeout)){try{p.Kill();}catch{}throw new TimeoutException(L.T("Ui.Bridge.ConnectionTimedOutCheckThatBoth"));}
            if(!Task.WaitAll(new Task[]{stdout,stderr},1800))throw new TimeoutException(L.T("Ui.Bridge.DebuggingServiceUnresponsiveTryAgainLater"));
            string text=(stdout.Result+"\n"+stderr.Result).Trim();
            if(args=="start-server" && p.ExitCode!=0)throw new IOException(L.T("Ui.Bridge.CouldntStartADBCheckWhetherAnother"));
            if(p.ExitCode!=0)return "ERROR "+text;
            return text;
        }
    }
    public static string Endpoint(string s) {
        var m=Regex.Match(s.Trim().Replace('：',':'),@"^([0-9]{1,3}(?:\.[0-9]{1,3}){3}):([1-9][0-9]{0,4})$");
        if(!m.Success||int.Parse(m.Groups[2].Value)>65535)return null;
        var parts=m.Groups[1].Value.Split('.').Select(x=>int.Parse(x)).ToArray();
        if(parts.Any(i=>i>255)||parts[0]==0||parts[0]==127||parts[0]>=224)return null;
        return string.Join(".",parts)+":"+m.Groups[2].Value;
    }
    public static Snapshot Parse(string devices,string services) {
        var r=new Snapshot();
        foreach(var line in devices.Split('\n')){
            var m=Regex.Match(line,@"^([A-Za-z0-9_.:-]{1,200})\s+device(?:\s|$)");
            if(!m.Success)continue;
            string id=m.Groups[1].Value;
            if(!id.Contains("._adb-tls-connect._tcp") && Endpoint(id)==null)continue;
            var model=Regex.Match(line,@"\bmodel:(\S+)");
            r.Phones.Add(new Phone{Id=id,Transport=Regex.Match(line,@"\btransport_id:(\d+)").Groups[1].Value,Name=model.Success?model.Groups[1].Value.Replace('_',' '):""});
        }
        foreach(var line in services.Split('\n')){
            var m=Regex.Match(line,@"^([A-Za-z0-9_.-]+)\s+_adb-tls-(pairing|connect)\._tcp\.?\s+([0-9.:]+)");
            if(m.Success && Endpoint(m.Groups[3].Value)!=null)
                r.Services.Add(new Service{Name=m.Groups[1].Value,Kind=m.Groups[2].Value,Address=Endpoint(m.Groups[3].Value)});
        }
        // A manual connect and mDNS can report two transports for one endpoint.
        r.Phones=r.Phones.GroupBy(p=>Address(p,r)??p.Id)
            .Select(g=>g.OrderByDescending(p=>p.Id.Contains("._adb-tls-connect.")).First()).ToList();
        return r;
    }
    // Only retain results for live transports. A reconnect must not inherit old capabilities.
    static readonly Dictionary<string,DeviceInfo> profiles=new Dictionary<string,DeviceInfo>();
    static string TransportKey(Phone p){return p.Id+"#"+p.Transport;}
    public static Snapshot Scan(){
        string devices=Run("devices -l");
        if(devices.StartsWith("ERROR"))throw new IOException(L.T("Ui.Bridge.CantReadTheDeviceListCheck"));
        var snap=Parse(devices,Run("mdns services"));
        lock(profiles){
            foreach(var key in profiles.Keys.ToArray())
                if(!snap.Phones.Any(p=>TransportKey(p)==key))profiles.Remove(key);
        }
        foreach(var p in snap.Phones){
            string key=TransportKey(p);
            DeviceInfo info;
            lock(profiles)profiles.TryGetValue(key,out info);
            if(info==null){
                info=DeviceInfo.Read(p);
                if(info.Api>0||info.Blocked)lock(profiles)profiles[key]=info;
            }
            p.Info=info;
            string label=info.Label!=""?info.Label:p.Name;
            string ep=Address(p,snap);
            p.Display=label+"     ·     "+(ep??p.Id);
        }
        return snap;
    }
    public static string Address(Phone p, Snapshot s){
        var svc=s.Services.FirstOrDefault(x=>x.Kind=="connect" && p.Id.StartsWith(x.Name+"._adb-tls-connect."));
        return svc!=null?svc.Address:Endpoint(p.Id);
    }
    public static bool Pair(string ep,string code){
        if(Endpoint(ep)!=ep||string.IsNullOrEmpty(ep))return false;
        var result=Run("pair "+ep,code,18000);
        return !result.StartsWith("ERROR") && result.IndexOf("Successfully paired",StringComparison.OrdinalIgnoreCase)>=0;
    }
    public static Phone Join(string ep){
        if(string.IsNullOrEmpty(ep)||Endpoint(ep)!=ep)return null;
        var list=Scan();
        var phone=list.Phones.FirstOrDefault(p=>Address(p,list)==ep);
        if(phone!=null)return phone;
        string result=Run("connect "+ep,null,11000);
        if(result.StartsWith("ERROR") || result.Contains("failed to authenticate"))return null;
        for(int i=0;i<5;i++){
            Thread.Sleep(350);
            list=Scan();
            phone=list.Phones.FirstOrDefault(p=>Address(p,list)==ep);
            if(phone!=null)return phone;
        }
        return null;
    }
    public static Phone AfterPair(string pairing){
        var ip=pairing.Split(':')[0];
        for(int i=0;i<7;i++){
            Thread.Sleep(550);
            var snap=Scan();
            var match=snap.Phones.FirstOrDefault(p=>(Address(p,snap)??"").StartsWith(ip+":"));
            if(match!=null)return match;
            var svc=snap.Services.Where(s=>s.IP==ip && s.Kind=="connect" && s.Address!=pairing).ToList();
            if(i>=2 && svc.Count==1)return Join(svc[0].Address);
        }
        return null;
    }
    public static string Shell(Phone p,string args){return Run("-s "+p.Id+" shell "+args);}
    public static bool Control(Phone p){
        var output=Shell(p,"input keyevent 0");
        return output.Length==0;
    }
    public static string RandomId(int size){
        var b=new byte[size]; using(var rng=RandomNumberGenerator.Create())rng.GetBytes(b);
        return BitConverter.ToString(b).Replace("-","").ToLowerInvariant();
    }
    public static BitmapImage QR(string service,string pass) {
        using(var gen=new QRCodeGenerator())
        using(var qr=gen.CreateQrCode("WIFI:T:ADB;S:"+service+";P:"+pass+";;",QRCodeGenerator.ECCLevel.M))
        using(var png=new PngByteQRCode(qr))
        using(var stream=new MemoryStream(png.GetGraphic(8))){
            var image=new BitmapImage();
            image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;image.EndInit();image.Freeze();return image;
        }
    }
    public static ProcessStartInfo MirrorInfo(Phone p,AppLink app,bool control,string title,bool useVirtual,double scale,bool local=false){
        string opts="--serial="+p.Id+" --no-audio --no-clipboard-autosync --max-size=1440 --max-fps=60 --video-bit-rate=6M "+
        (!control?"--no-control":useVirtual?"--mouse=uhid --keyboard=uhid":"--mouse=sdk --no-mouse-hover --keyboard=sdk")+" --window-title=\""+title.Replace("\"","").Replace("\\","")+"\""+(app!=null&&control?" --start-app="+app.Package:"");
        var psi=new ProcessStartInfo(control&&useVirtual?SmoothExe:Path.Combine(ClientBin,"scrcpy.exe"),opts){WorkingDirectory=ClientBin,UseShellExecute=false,CreateNoWindow=true};
        psi.EnvironmentVariables["ADB"]=Adb;
        psi.EnvironmentVariables["SCRCPY_SERVER_PATH"]=Path.Combine(ClientBin,"scrcpy-server");
        psi.EnvironmentVariables.Remove("SSM_LOCAL_TOUCH");
        if(control && useVirtual && local){
            psi.EnvironmentVariables["SSM_LOCAL_TOUCH"]="0";
        }else if(control && useVirtual){
            if(!(scale>=0.1 && scale<=2))throw new ArgumentOutOfRangeException("scale");
            psi.EnvironmentVariables["SDL_MOUSE_RELATIVE_SPEED_SCALE"]=scale.ToString("0.######",System.Globalization.CultureInfo.InvariantCulture);
            psi.EnvironmentVariables["SDL_MOUSE_RELATIVE_SYSTEM_SCALE"]="0";
            psi.EnvironmentVariables["SDL_MOUSE_INTEGER_MODE"]="1";psi.EnvironmentVariables["SDL_TIMER_RESOLUTION"]="1";
        }
        return Server.Bind(psi);
    }
    public static Process Mirror(Phone p,AppLink app,bool control,string title,bool useVirtual=false,double scale=1,Action<Process> onStart=null,bool local=false){
        var start=MirrorInfo(p,app,control,title,useVirtual,scale,local);
        if(control&&useVirtual&&local){
            try{
                string view=Run("-s "+p.Id+" shell dumpsys input | grep 'Viewport INTERNAL' | head -1",null,1800);
                var rotation=Regex.Match(view,@"orientation=([0-3])\b");
                if(rotation.Success)start.EnvironmentVariables["SSM_LOCAL_TOUCH"]=rotation.Groups[1].Value;
            }catch(TimeoutException){}
        }
        // The server reports successful display changes on stdout, including Alt+O shortcuts.
        start.RedirectStandardOutput=control;
        var proc=Process.Start(start);
        if(onStart!=null)onStart(proc);for(int i=0;i<65;i++){
            if(proc.WaitForExit(200))break;
            proc.Refresh();
            if(proc.MainWindowHandle!=IntPtr.Zero)return proc;
        }
        if(!proc.HasExited)return proc;
        proc.Dispose();
        throw new IOException(L.T("Ui.Bridge.MirroringDidntStartUnlockThePhone"));
    }
}
