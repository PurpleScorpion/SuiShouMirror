using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

// Only for virtual mouse on the main display (--no-audio). scrcpy v5.1
// supplies SDL coordinates through its documented --tunnel-port option.
// Its own adb forward (--port) and server remain under its lifecycle.
// No global input hooks, screen capture, persistent ports or event logging.
internal sealed class InputTunnel : IDisposable {
    readonly object gate=new object();
    readonly List<TcpClient> connections=new List<TcpClient>(4);
    readonly TcpListener listener;
    readonly int endpoint,forward,rotation;
    readonly bool local;
    AutoResetEvent release;
    int owner;
    volatile bool stopped;

    static TcpListener Listen(){
        var l=new TcpListener(IPAddress.Loopback,0);
        l.ExclusiveAddressUse=true;
        l.Start(4);
        return l;
    }
    internal InputTunnel(ProcessStartInfo start,bool localCursor,int orientation){
        local=localCursor;rotation=orientation;
        listener=Listen();
        try{
            endpoint=((IPEndPoint)listener.LocalEndpoint).Port;
            var available=Listen();
            try{forward=((IPEndPoint)available.LocalEndpoint).Port;}
            finally{available.Stop();}
            start.Arguments+=" --force-adb-forward --port="+forward+" --tunnel-port="+endpoint;
        }catch{listener.Stop();throw;}
    }
    internal void Attach(Process child){
        owner=child.Id;
        child.Exited+=delegate{Dispose();};
        child.EnableRaisingEvents=true;
        Work("mirror control",Run);
    }
    void Work(string name,ThreadStart action){
        new Thread(delegate(){
            try{action();}
            catch(InvalidDataException){}
            catch(IOException){}
            catch(SocketException){}
            catch(InvalidOperationException){}
            finally{Dispose();}
        }){IsBackground=true,Name=name}.Start();
    }
    TcpClient Track(TcpClient socket){
        lock(gate){
            if(stopped){socket.Close();throw new ObjectDisposedException("mirror");}
            connections.Add(socket);
        }
        socket.NoDelay=true;
        return socket;
    }
    void Drop(TcpClient client){
        lock(gate)connections.Remove(client);
        client.Close();
    }
    TcpClient Accept(){
        while(!stopped){
            var c=Track(listener.AcceptTcpClient());
            var peer=c.Client.RemoteEndPoint as IPEndPoint;
            if(peer!=null&&peer.Address.Equals(IPAddress.Loopback)&&AdbSession.IsLocalClient(owner,peer.Port,endpoint))return c;
            Drop(c);
        }
        throw new ObjectDisposedException("mirror");
    }
    TcpClient Connect(){
        var c=Track(new TcpClient(AddressFamily.InterNetwork));
        try{c.Connect(IPAddress.Loopback,forward);return c;}
        catch{Drop(c);throw;}
    }
    void Run(){
        // The adb listener can be ready before Android has bound its socket.
        // Let the client retry until the server returns its real dummy byte.
        while(!stopped){
            var video=Accept();
            TcpClient remote=null;
            int hello=-1;
            try{
                remote=Connect();
                remote.ReceiveTimeout=5000;
                hello=remote.GetStream().ReadByte();
                remote.ReceiveTimeout=0;
            }catch(IOException){}catch(SocketException){}
            if(hello<0){
                Drop(video);
                if(remote!=null)Drop(remote);
                continue;
            }
            if(hello!=0)throw new InvalidDataException();
            // Establish the second device connection BEFORE handing the first
            // byte to SDL. The client removes the forward as soon as it has
            // connected its control socket, even if we haven't accepted yet.
            var device=Connect();
            video.GetStream().WriteByte((byte)hello);
            var control=Accept();
            lock(gate)listener.Stop();
            var wire=device.GetStream();
            var pointer=new VirtualPointer(local,rotation,wire.Write);
            pointer.Start();
            // Video stays compressed and unparsed. Device messages (clipboard,
            // HID feedback) flow back verbatim and never touch the UI thread.
            var encoded=remote.GetStream();var display=video.GetStream();
            var client=control.GetStream();
            Work("mirror video",delegate{encoded.CopyTo(display,65536);});
            Work("mirror feedback",delegate{wire.CopyTo(client,8192);});
            ReadControls(control.Client,pointer);
            return;
        }
    }

    // The same waitable timer as key mapping. Wait on the earliest of a new
    // packet, focus loss and the next motion/scroll deadline. No spin or
    // periodic polling when idle, no system-wide timer changes.
    sealed class DueTimer:WaitHandle {
        internal DueTimer(){SafeWaitHandle=StickTimer.NewTimer();}
    }
    static long Now(){return (long)(Stopwatch.GetTimestamp()*(1000000.0/Stopwatch.Frequency));}
    void ReadControls(Socket socket,VirtualPointer pointer){
        var buffer=new byte[ScrcpyControl.MaxSize];
        using(var ready=new AutoResetEvent(false))
        using(var reset=new AutoResetEvent(false))
        using(var timer=new DueTimer())
        using(var read=new SocketAsyncEventArgs()){
            var idle=new WaitHandle[]{reset,ready};
            var timed=new WaitHandle[]{reset,ready,timer};
            read.Completed+=delegate{
                try{ready.Set();}catch(ObjectDisposedException){}
            };
            lock(gate)release=reset;
            int used=0;
            try{
                while(!stopped){
                    read.SetBuffer(buffer,used,buffer.Length-used);
                    if(socket.ReceiveAsync(read)){
                        while(!stopped){
                            long due=pointer.DeadlineUs;
                            int signal;
                            if(due==long.MaxValue)signal=WaitHandle.WaitAny(idle);
                            else{
                                long left=due-Now();
                                if(left<=0){pointer.Tick(Now());continue;}
                                signal=StickTimer.Arm(timer.SafeWaitHandle,left*10)
                                    ?WaitHandle.WaitAny(timed):WaitHandle.WaitAny(idle,(int)((left+999)/1000));
                            }
                            if(signal==1)break;
                            if(signal==0)pointer.Release();
                            else pointer.Tick(Now());
                        }
                    }
                    if(stopped||read.SocketError!=SocketError.Success||read.BytesTransferred==0)break;
                    used+=read.BytesTransferred;
                    int pos=0;
                    while(pos<used){
                        int n=ScrcpyControl.Length(buffer,pos,used-pos);
                        if(n==0)break;
                        long now=Now();
                        pointer.Tick(now);
                        pointer.Process(buffer,pos,n,now);
                        pos+=n;
                    }
                    if(reset.WaitOne(0))pointer.Release();
                    used-=pos;
                    if(used==buffer.Length)throw new InvalidDataException();
                    if(used!=0&&pos!=0)Buffer.BlockCopy(buffer,pos,buffer,0,used);
                }
            }finally{
                lock(gate)release=null;
                if(!stopped)pointer.Release();
            }
        }
    }
    internal void Release(){
        lock(gate)if(release!=null)release.Set();
    }
    public void Dispose(){
        lock(gate){
            if(stopped)return;
            stopped=true;
            if(release!=null)release.Set();
            listener.Stop();
            foreach(var c in connections)c.Close();
            connections.Clear();
        }
    }
}
