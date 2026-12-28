using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// The GUI owns one foreground ADB server on an OS-assigned loopback port.
// Never send kill-server, enumerate processes by name, or touch the default daemon.
internal sealed class AdbSession : IDisposable {
    readonly object gate=new object();
    volatile bool stopping;
    Process child;
    SafeFileHandle job;
    string endpoint;
#if TEST
    internal int ServerId { get{return child.Id;} }
#endif

    [DllImport("kernel32.dll",SetLastError=true)] static extern SafeFileHandle CreateJobObject(IntPtr attr,string name);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(SafeFileHandle handle,int type,byte[] info,int size);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool AssignProcessToJobObject(SafeFileHandle handle,IntPtr process);
    [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable([Out] byte[] table,ref int size,bool sort,int family,int kind,int reserved);

    // Only accept the IPv4 loopback connection made by this mirror's own
    // child. The table can grow between the size query and the second call.
    internal static bool IsLocalClient(int pid,int from,int to){
        int size=0;
        for(int attempt=0;attempt<4;attempt++){
            byte[] rows=size==0?null:new byte[size];
            uint rc=GetExtendedTcpTable(rows,ref size,false,2,4,0); // OWNER_PID_CONNECTIONS
            if(rc==122&&size>=4&&size<=16*1024*1024)continue;
            if(rc!=0||rows==null||size<4)return false;
            int count=BitConverter.ToInt32(rows,0);
            for(int i=4;count-->0&&i+24<=size;i+=24){
                if(BitConverter.ToInt32(rows,i+20)==pid&&
                   BitConverter.ToUInt32(rows,i+4)==0x0100007f&&BitConverter.ToUInt32(rows,i+12)==0x0100007f&&
                   rows[i+8]*256+rows[i+9]==from&&rows[i+16]*256+rows[i+17]==to)return true;
            }
            return false;
        }
        return false;
    }

    // AF_INET, TCP_TABLE_OWNER_PID_LISTENER. ADB binds tcp:0 itself, avoiding
    // the race between releasing a temporary socket and launching a new server.
    static int Listener(int pid){
        int size=0;
        GetExtendedTcpTable(null,ref size,false,2,3,0);
        if(size<4)return 0;
        var rows=new byte[size];
        if(GetExtendedTcpTable(rows,ref size,false,2,3,0)!=0)return 0;
        // MIB_TCPROW_OWNER_PID: state, local address, port, remote address, port, PID.
        int count=BitConverter.ToInt32(rows,0);
        for(int i=4;count-->0&&i+24<=size;i+=24){
            if(BitConverter.ToInt32(rows,i+20)==pid&&BitConverter.ToUInt32(rows,i+4)==0x0100007f)
                return rows[i+8]*256+rows[i+9];
        }
        return 0;
    }
    static void ClearEndpoint(ProcessStartInfo info){
        foreach(string key in new[]{"ADB_SERVER_SOCKET","ANDROID_ADB_SERVER_ADDRESS","ANDROID_ADB_SERVER_PORT"})
            info.EnvironmentVariables.Remove(key);
    }
    public void Start(){
        lock(gate){
            if(stopping)throw new IOException(L.T("Ui.AdbSession.AppIsClosing"));
            if(child!=null&&!child.HasExited)return;
            StopChild();
            try{
                // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE in the x64 extended limits.
                // The handle is private and non-inheritable, including on a GUI crash.
                job=CreateJobObject(IntPtr.Zero,null);
                var limits=new byte[144];limits[17]=0x20;
                if(job.IsInvalid||!SetInformationJobObject(job,9,limits,limits.Length))
                    throw new IOException(L.T("Ui.AdbSession.CouldntCreateASeparateADBSession"));
                // This application is wireless only. Don't claim USB devices.
                var info=new ProcessStartInfo(Path.Combine(Bridge.Bin,"adb.exe"),
                    "-L tcp:0 --one-device SuiShouMirror-WirelessOnly server nodaemon"){
                    WorkingDirectory=Bridge.Bin,UseShellExecute=false,CreateNoWindow=true};
                ClearEndpoint(info);
                child=Process.Start(info);
                if(!AssignProcessToJobObject(job,child.Handle))
                    throw new IOException(L.T("Ui.AdbSession.CouldntManageTheADBProcessIndependently"));
                var elapsed=Stopwatch.StartNew();
                while(!stopping&&elapsed.ElapsedMilliseconds<10000&&!child.WaitForExit(35)){
                    int port=Listener(child.Id);
                    if(port==0)continue;
                    if(port==5037||child.HasExited)break;
                    // Numeric loopback lets clients use this server but prevents
                    // them from auto-spawning a replacement during shutdown.
                    endpoint="tcp:127.0.0.1:"+port;
                    return;
                }
                throw new IOException(L.T("Ui.AdbSession.TheSeparateADBServiceIsntReady"));
            }catch{StopChild();throw;}
        }
    }
    internal int FilePort(){
        lock(gate){
            Start();
            return int.Parse(endpoint.Substring(endpoint.LastIndexOf(':')+1));
        }
    }
    public ProcessStartInfo Bind(ProcessStartInfo info){
        lock(gate){
#if TEST
            // Offline tests use isolated adb/scrcpy doubles without a daemon.
            if(child==null&&!stopping)return info;
#endif
            Start();
            ClearEndpoint(info);
            info.EnvironmentVariables["ADB_SERVER_SOCKET"]=endpoint;
            return info;
        }
    }
    void StopChild(){
        if(job!=null){job.Dispose();job=null;}
        if(child==null)return;
        try{
            // Also covers a failure to assign the process to the job on startup.
            if(!child.WaitForExit(500)){child.Kill();child.WaitForExit(1000);}
        }catch(InvalidOperationException){}
        catch(System.ComponentModel.Win32Exception){}
        finally{child.Dispose();child=null;endpoint=null;}
    }
    public void Dispose(){
        stopping=true;
        lock(gate)StopChild();
    }
}
