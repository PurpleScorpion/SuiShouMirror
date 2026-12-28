using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal partial class Wizard {
    // The same loopback tunnel as production. Both endpoints are synthetic;
    // Guard against packet loss, stale events and 15.6 ms timer quantization.
    sealed class PointerWire:IDisposable {
        internal readonly InputTunnel Tunnel;
        internal readonly NetworkStream Client,Device;
        readonly TcpClient display,encoder,client,device;
        readonly Process owner;
        readonly TcpListener adb;
        internal PointerWire(bool local){
            var start=new ProcessStartInfo();
            Tunnel=new InputTunnel(start,local,0);
            int inPort=int.Parse(Regex.Match(start.Arguments,@"--tunnel-port=(\d+)").Groups[1].Value);
            int outPort=int.Parse(Regex.Match(start.Arguments,@"--port=(\d+)").Groups[1].Value);
            adb=new TcpListener(IPAddress.Loopback,outPort);adb.Start();
            owner=Process.GetCurrentProcess();
            Tunnel.Attach(owner);
            display=Connect(inPort);encoder=Accept();
            encoder.GetStream().WriteByte(0);
            device=Accept();Device=device.GetStream();
            if(display.GetStream().ReadByte()!=0)throw new Exception("no dummy byte");
            client=Connect(inPort);Client=client.GetStream();
            adb.Stop();
            encoder.GetStream().WriteByte(88);
            if(display.GetStream().ReadByte()!=88)throw new Exception("video");
            Device.WriteByte(87);
            if(Client.ReadByte()!=87)throw new Exception("feedback");
            if(local){
                var header=Read(8);var name=Read(header[7]+2);
                Read(ScrcpyControl.U16(name,name.Length-2));
                if(header[0]!=12)throw new Exception("no digitizer");
            }
        }
        TcpClient Accept(){
            if(!adb.Server.Poll(5000000,SelectMode.SelectRead))throw new Exception("no forward");
            var peer=adb.AcceptTcpClient();
            peer.NoDelay=true;peer.ReceiveTimeout=3000;peer.SendTimeout=3000;
            return peer;
        }
        static TcpClient Connect(int port){
            return new TcpClient("127.0.0.1",port){NoDelay=true,ReceiveTimeout=3000,SendTimeout=3000};
        }
        internal void Send(byte[] data){Client.Write(data,0,data.Length);}
        internal byte[] Read(int count){
            byte[] data=new byte[count];int n=0;
            while(n<count){
                int size=Device.Read(data,n,count-n);
                if(size==0)throw new EndOfStreamException();
                n+=size;
            }
            return data;
        }
        internal void CheckDrag(){
            var held=Absolute(0,0,1200);
            var move=Absolute(2,1,1200);
            var up=Absolute(1,999,1200);
            var intervals=new List<double>();
            var clock=Stopwatch.StartNew();
            var reader=Task.Run(delegate{
                int last=-1;
                long prior=0;
                while(true){
                    var report=Read(12);
                    long now=Stopwatch.GetTimestamp();
                    int x=report[7]|report[8]<<8;
                    if(x<last||report[0]!=13||report[2]!=2||report[4]!=7)throw new Exception("reordered drag");
                    if(report[5]==0)return x;
                    if(prior!=0)intervals.Add((now-prior)*1000.0/Stopwatch.Frequency);
                    last=x;prior=now;
                }
            });
            using(var timer=StickTimer.NewTimer()){
                clock.Restart();Send(held);
                for(int x=1;x<999;x++){
                    long due=x*TimeSpan.TicksPerMillisecond-clock.Elapsed.Ticks;
                    if(due>0&&StickTimer.Arm(timer,due))WaitForSingleObjectForTest(timer,30);
                    PointerBE(move,10,x,4);Send(move);
                }
                Send(up);
            }
            Assert(reader.GetAwaiter().GetResult()==32767,"rapid 1s swipe delivers final coordinate and release");
            intervals.Sort();
            Console.WriteLine("Loopback drag: {0} intervals / {1:F1}ms. Half {2:F2}ms, p95 {3:F2}ms, max {4:F2}ms",
                intervals.Count,clock.Elapsed.TotalMilliseconds,intervals[intervals.Count/2],intervals[intervals.Count*95/100],intervals.Last());
            Assert(intervals.Count>=120&&intervals.Count<=300,"drag coalesces without system tick stalls");
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll",EntryPoint="WaitForSingleObject")]
        static extern uint WaitForSingleObjectForTest(Microsoft.Win32.SafeHandles.SafeWaitHandle timer,uint milliseconds);
        internal void CheckClick(){
            var watch=Stopwatch.StartNew();
            double[] times=new double[1000];
            var pair=Absolute(0,352,151).Concat(Absolute(1,352,151)).ToArray();
            for(int i=0;i<times.Length;i++){
                watch.Restart();Send(pair);
                var data=Read(24);
                times[i]=watch.Elapsed.TotalMilliseconds;
                if(data[5]!=1||data[17]!=0||data[0]!=13||data[12]!=13)throw new Exception("missed click");
            }
            Array.Sort(times);
            Console.WriteLine("Loopback click down+up: n=1000 half {0:F3}ms, p95 {1:F3}ms, p99 {2:F3}ms, max {3:F3}ms",
                times[500],times[950],times[990],times[999]);
            Assert(!Device.DataAvailable,"1000 complete click pairs and no duplicates");
        }
        internal void CheckControl(){
            var payload=new byte[ScrcpyControl.MaxSize];
            payload[0]=9;PointerBE(payload,10,payload.Length-14,4);
            for(int i=14;i<payload.Length;i++)payload[i]=(byte)i;
            var key=new byte[]{10,0,10,1};
            var data=payload.Concat(key).ToArray();
            var reader=Task.Run(()=>Read(data.Length));
            Client.Write(data,0,13);
            Client.Write(data,13,data.Length-13);
            Assert(reader.GetAwaiter().GetResult().SequenceEqual(data),"fragmented maximum payload followed by power commands intact");
        }
        public void Dispose(){
            Tunnel.Dispose();adb.Stop();
            foreach(var socket in new[]{display,encoder,client,device})socket.Close();
            owner.Dispose();
        }
    }
    static void WireTests(){
        using(var local=new PointerWire(true))
        using(var relative=new PointerWire(false)){
            local.CheckControl();relative.CheckControl();
            local.Send(Absolute(-1,400,1600));
            var wheel=local.Read(12*12);
            Assert(wheel[5]==1&&wheel[11*12+5]==0&&BitConverter.ToUInt16(wheel,9)-BitConverter.ToUInt16(wheel,10*12+9)==4400,
                "wheel completes on its own without incoming packets");
            local.Send(Absolute(0,1,2));relative.Send(Relative(0,0,1));
            Assert(local.Read(12)[5]==1&&relative.Read(10)[5]==1,"simultaneous independent gestures");
            local.Tunnel.Release();
            Assert(local.Read(12)[5]==0&&!relative.Device.DataAvailable,"cancel affects its own session only");
            relative.Tunnel.Release();Assert(relative.Read(10)[5]==0,"relative focus loss reached device");
            relative.Send(Relative(7,0));relative.Send(Relative(8,1));
            var reports=relative.Read(20);
            Assert(reports[6]==7&&reports[16]==8,"last sparse relative report flushed");
            local.CheckClick();
            local.CheckDrag();
            // A malformed stream should close just this mirror, not take down
            // the UI or leave an input port behind.
            local.Send(new byte[]{255});
            bool closed=false;
            try{closed=local.Device.ReadByte()==-1;}catch(IOException e){
                var error=e.InnerException as SocketException;
                closed=error!=null&&error.SocketErrorCode==SocketError.ConnectionReset;
            }
            relative.Send(new byte[]{10,1});
            Assert(closed&&relative.Read(2).SequenceEqual(new byte[]{10,1}),"reject malformed frame without affecting another session");
        }
    }
}
