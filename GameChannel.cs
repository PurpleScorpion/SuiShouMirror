using System;
using System.Net;
using System.Net.Sockets;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

// Separate, control-only connection to the bundled server. The existing video client stays untouched.
sealed class GameChannel : IDisposable {
    public int Width,Height;
    public volatile string Error;
    Process server;
    TcpClient socket;
    NetworkStream wire;
    int closed;
    static string Refused {get{return L.T("Ui.GameChannel.TouchSimulationBlockedOnXiaomiOpen");}}
    static string Prefix(Phone device){
        if(!Regex.IsMatch(device.Id,@"\A[a-zA-Z0-9][a-zA-Z0-9_.:-]{0,200}\z"))throw new IOException(L.T("Ui.GameChannel.DeviceAddressUnavailable"));
        return "-s "+device.Id+" ";
    }
    static ProcessStartInfo StartInfo(string args){
        return Bridge.Server.Bind(new ProcessStartInfo(Path.Combine(Bridge.Bin,"adb.exe"),args){
            WorkingDirectory=Bridge.Bin,CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true});
    }
    public static BitmapSource Capture(Phone device){
        using(var p=Process.Start(StartInfo(Prefix(device)+"exec-out screencap -p")))
        using(var buffer=new MemoryStream()){
            try{
                var copy=p.StandardOutput.BaseStream.CopyToAsync(buffer);
                var error=p.StandardError.ReadToEndAsync();
                if(!p.WaitForExit(12000)||!Task.WaitAll(new Task[]{copy,error},2000)||p.ExitCode!=0||buffer.Length<32)
                    throw new IOException(L.T("Ui.GameChannel.CaptureFailedUnlockThePhoneAnd"));
                buffer.Position=0;
                var bmp=new BitmapImage();
                bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;bmp.StreamSource=buffer;bmp.DecodePixelWidth=1500;bmp.EndInit();bmp.Freeze();
                return bmp;
            }finally{if(!p.HasExited)try{p.Kill();}catch(InvalidOperationException){}}
        }
    }
    static void Run(string args){
        if(Bridge.Run(args).StartsWith("ERROR "))throw new IOException(L.T("Ui.GameChannel.CantOpenTheTouchChannelCheck"));
    }
    public static GameChannel Connect(Phone device,bool portrait=false){
        var channel=new GameChannel();
        try{channel.Open(device,portrait);return channel;}
        catch{channel.Dispose();throw;}
    }
    public static int[] Size(string sizes,string viewport,bool portrait=false){
        var matches=Regex.Matches(sizes,@"(?i)(?:Physical|Override) size:\s*(\d{2,5})x(\d{2,5})");
        if(matches.Count==0)throw new IOException(L.T("Ui.GameChannel.CantReadScreenDimensions"));
        var m=matches[matches.Count-1];
        int w=int.Parse(m.Groups[1].Value),h=int.Parse(m.Groups[2].Value);
        if(Math.Min(w,h)<200||Math.Max(w,h)>65535)throw new IOException(L.T("Ui.GameChannel.ScreenDimensionsUnsupported"));
        var orientation=Regex.Match(viewport,@"orientation=([0-3])\b");
        if(!orientation.Success)return portrait?new[]{Math.Min(w,h),Math.Max(w,h)}:new[]{Math.Max(w,h),Math.Min(w,h)};
        return int.Parse(orientation.Groups[1].Value)%2==1?new[]{h,w}:new[]{w,h};
    }
    void Open(Phone device,bool portrait){
        if(!Bridge.Control(device))throw new IOException(Refused);
        var size=Size(Bridge.Shell(device,"wm size"),Bridge.Run(Prefix(device)+"shell dumpsys input | grep 'Viewport INTERNAL' | head -1"),portrait);
        Width=size[0];Height=size[1];
        string prefix=Bridge.SelectPhone(device);
        string name=Guid.NewGuid().ToString("N");
        string scid=(Convert.ToUInt32(name.Substring(0,8),16)&0x7fffffff).ToString("x8");
        string remote="/data/local/tmp/ssm_game_"+name+".jar";
        string map="localabstract:scrcpy_"+scid;
        var listener=new TcpListener(IPAddress.Loopback,0);
        bool mapped=false;
        try{
            Run(prefix+"push \""+Path.Combine(Bridge.ClientBin,"scrcpy-server")+"\" "+remote);
            listener.Start();
            Run(prefix+"reverse --no-rebind "+map+" tcp:"+((IPEndPoint)listener.LocalEndpoint).Port);mapped=true;
            string opts=" scid="+scid+" display_id=0 video=false audio=false control=true clipboard_autosync=false power_on=false cleanup=false send_device_meta=true log_level=warn";
            server=Process.Start(StartInfo(prefix+"shell CLASSPATH="+remote+" app_process / com.genymobile.scrcpy.Server 5.1"+opts));
            server.OutputDataReceived+=Log;server.ErrorDataReceived+=Log;
            server.BeginOutputReadLine();server.BeginErrorReadLine();
            for(int i=0;i<160&&!listener.Pending()&&!server.HasExited;i++)Thread.Sleep(50);
            if(!listener.Pending())throw new IOException(Error??L.T("Ui.GameChannel.TouchChannelTimedOutCheckADB"));
            socket=listener.AcceptTcpClient();socket.NoDelay=true;socket.SendTimeout=250;socket.ReceiveTimeout=3000;
            wire=socket.GetStream();
            var meta=new byte[64];
            for(int i=0;i<meta.Length;){
                int n=wire.Read(meta,i,meta.Length-i);if(n==0)throw new IOException(L.T("Ui.GameChannel.TouchChannelHandshakeFailed"));i+=n;
            }
        }finally{
            listener.Stop();
            if(mapped)Clean(prefix+"reverse --remove "+map);
            Clean(prefix+"shell rm -f "+remote);
        }
    }
    void Log(object sender,DataReceivedEventArgs e){
        if(e.Data!=null&&Regex.IsMatch(e.Data,"SecurityException|INJECT_EVENTS|Permission Denial",RegexOptions.IgnoreCase))Error=Refused;
    }
    static void Clean(string args){try{Bridge.Run(args,null,2200);}catch(IOException){}catch(TimeoutException){}}
    public bool Alive {get{return Error==null&&!server.HasExited&&!(socket.Client.Poll(0,SelectMode.SelectRead)&&socket.Available==0);}}
    public void Send(byte[] b){wire.Write(b,0,b.Length);}
    public void Dispose(){
        if(Interlocked.Exchange(ref closed,1)!=0)return;
        if(socket!=null)socket.Close();
        if(server!=null)Task.Run(delegate{
            try{if(!server.WaitForExit(1400))server.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            finally{server.Dispose();}
        });
    }
}
