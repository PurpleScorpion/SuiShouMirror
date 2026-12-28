using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;

internal partial class Wizard {
    // Test the same byte stream the unmodified v5.1 client produces. No phone,
    // global input hooks or private application data are involved.
    sealed class PointerProbe {
        internal readonly List<byte[]> Sent=new List<byte[]>();
        internal readonly VirtualPointer Pointer;
        internal PointerProbe(bool local,int rotation=0){
            Pointer=new VirtualPointer(local,rotation,(b,o,n)=>{
                byte[] copy=new byte[n];Buffer.BlockCopy(b,o,copy,0,n);Sent.Add(copy);
            });
            Pointer.Start();
        }
        internal void Send(byte[] frame,long us){
            Pointer.Tick(us);
            Pointer.Process(frame,0,frame.Length,us);
        }
        internal byte[] Last {get{return Sent.Last();}}
        internal int X {get{return Last[7]|Last[8]<<8;}}
        internal int Y {get{return Last[9]|Last[10]<<8;}}
    }
    static void PointerBE(byte[] bytes,int offset,int number,int size){
        for(int i=size;i>0;i--){bytes[offset+i-1]=(byte)number;number>>=8;}
    }
    static byte[] Absolute(int action,int x,int y,int w=1000,int h=2000){
        bool scroll=action<0;
        byte[] b=new byte[scroll?21:32];
        b[0]=(byte)(scroll?3:2);int p=scroll?1:10;
        PointerBE(b,p,x,4);PointerBE(b,p+4,y,4);PointerBE(b,p+8,w,2);PointerBE(b,p+10,h,2);
        if(scroll)PointerBE(b,15,action==-1?-2048:2048,2);
        else{
            for(int i=2;i<10;i++)b[i]=255;
            b[1]=(byte)action;
            if(action<2)b[27]=1;
            if(action!=1)b[31]=1;
        }
        return b;
    }
    static byte[] Relative(int dx,int dy,int buttons=0,int wheel=0){
        return new byte[]{13,0,2,0,5,(byte)buttons,(byte)dx,(byte)dy,(byte)wheel,0};
    }
    static void PacketTests(){
        var text=Encoding.UTF8.GetBytes("中文\n🙂");
        var packets=new List<byte[]>{
            new byte[14],new byte[]{1,0,0,0,(byte)text.Length}.Concat(text).ToArray(),
            Absolute(0,35,70),Absolute(-1,100,100),new byte[]{4,0},new byte[]{5},new byte[]{6},
            new byte[]{7},new byte[]{8,1},new byte[]{9,0,0,0,0,0,0,0,1,1,0,0,0,3,88,77,66},
            new byte[]{10,0},new byte[]{11},new byte[]{12,0,1,0,0,0,0,2,33,44,0,3,55,66,77},
            Relative(-1,2),new byte[]{14,0,1},new byte[]{15},new byte[]{16,3,120,121,122},
            new byte[]{17},new byte[]{18,1},new byte[]{19},new byte[]{20},new byte[]{21,0,7,0,9},
            new byte[]{22,0,0,0,2,65,0}
        };
        byte[] stream=packets.SelectMany(b=>b).ToArray();
        int offset=0;
        foreach(var packet in packets){
            for(int i=0;i<packet.Length;i++)if(ScrcpyControl.Length(stream,offset,i)!=0)
                throw new Exception("truncated message "+packet[0]+" at "+i);
            if(ScrcpyControl.Length(stream,offset,stream.Length-offset)!=packet.Length)
                throw new Exception("coalesced message "+packet[0]);
            offset+=packet.Length;
        }
        Assert(offset==stream.Length,"v5.1 control framing handles every boundary, partial reads and combined packets");
        foreach(var invalid in new[]{new byte[]{255},new byte[]{1,255,255,255,255},new byte[]{1,0,4,0,0}}){
            bool rejected=false;
            try{ScrcpyControl.Length(invalid,0,invalid.Length);}catch(InvalidDataException){rejected=true;}
            Assert(rejected,"invalid frame rejected before forwarding");
        }
        var normal=packets.Where(b=>b[0]!=2&&b[0]!=3&&b[0]!=13).ToList();
        foreach(bool local in new[]{false,true}){
            var probe=new PointerProbe(local);
            probe.Sent.Clear();
            foreach(var frame in normal)probe.Send(frame,10000);
            Assert(normal.SelectMany(b=>b).SequenceEqual(probe.Sent.SelectMany(b=>b)),
                "preserve keyboard, clipboard, app launch, power and other non-pointer messages");
        }
    }
    static void LocalPointerTests(){
        var p=new PointerProbe(true);
        Assert(p.Sent.Count==1&&p.Last[0]==12&&p.Last[2]==2&&Encoding.ASCII.GetString(p.Last,8,9)=="SSM Touch"
            &&ScrcpyControl.Length(p.Last,0,p.Last.Length)==p.Last.Length,"local digitizer registered once on official server");
        p.Send(Absolute(2,400,100),0);p.Send(Absolute(0,-1,0),0);p.Send(Absolute(0,0,0,0),0);
        Assert(p.Sent.Count==1,"hover and black border ignored");
        p.Send(Absolute(0,0,1999),1000);
        Assert(p.Last.SequenceEqual(new byte[]{13,0,2,0,7,1,0,0,0,255,127,1}),"touch down immediate, full 15-bit range");
        p.Send(Absolute(2,200,200),1001);
        int count=p.Sent.Count;
        for(int x=201;x<500;x++)p.Send(Absolute(2,x,x),1001+x);
        Assert(p.Sent.Count==count&&p.Pointer.DeadlineUs<=5001,"4ms drag coalescing with a bounded trailing sample");
        p.Pointer.Tick(5001);
        Assert(p.X==(499*32768+16384)/1000&&p.Y==(499*32768+16384)/2000,"last drag position eventually sent while held still");
        p.Send(Absolute(2,600,600),5100);p.Send(Absolute(2,580,590),5200);
        Assert(p.Sent.Any(b=>b.Length==12&&(b[7]|b[8]<<8)==(600*32768+16384)/1000),"turning point preserved");
        p.Send(Absolute(1,1100,-10),5300);
        Assert(p.X==32767&&p.Y==0&&p.Last[5]==0&&p.Sent[p.Sent.Count-2][5]==1&&
            p.Sent[p.Sent.Count-2].Skip(7).SequenceEqual(p.Last.Skip(7)),"release clamps to the actual end of a fast swipe");
        count=p.Sent.Count;p.Pointer.Tick(100000);p.Pointer.Release();
        Assert(count==p.Sent.Count,"no duplicate release or late drag");
        for(int r=0;r<4;r++){
            var q=new PointerProbe(true,r);
            q.Send(Absolute(0,0,0,(r&1)==0?1000:2000,(r&1)==0?2000:1000),1000);
            Assert(q.X==(r==1||r==2?32767:0)&&q.Y==(r==2||r==3?32767:0),"rotation "+r);
            q.Pointer.Release();q.Send(Absolute(2,100,100),2000);
            Assert(q.Last[5]==0&&q.Sent.Count==3,"stale motion cannot resume a canceled touch");
        }
        p=new PointerProbe(true);
        p.Send(Absolute(-1,0,0),0);p.Send(Absolute(-1,500,500),2000);
        Assert(p.Sent.Count==2&&p.X==1800&&p.Y==6900,"wheel starts inside the usable screen");
        for(int k=1;k<=10;k++){
            p.Pointer.Tick(k*12000);
            if(p.Y!=6900-4400*k*(20-k)/100||p.Last[5]==0)throw new Exception("wheel curve "+k);
        }
        p.Pointer.Tick(132000);
        Assert(p.Last[5]==0&&p.Sent.Count==13&&p.Pointer.DeadlineUs==long.MaxValue,"wheel easing and release match original");
        p.Send(Absolute(-1,500,1000),140000);p.Send(Absolute(-2,500,1000),141000);
        p.Send(Absolute(0,500,1000),141500);
        Assert(p.Sent[p.Sent.Count-2][5]==0&&p.Last[5]==1,"reverse wheel and click interrupt animation");
        p.Pointer.Release();p.Pointer.Tick(300000);
        Assert(p.Last[5]==0&&p.Pointer.DeadlineUs==long.MaxValue,"focus loss cancels all scheduled touches");
    }
    static void RelativePointerTests(){
        var p=new PointerProbe(false);
        p.Send(Relative(1,0),0);p.Send(Relative(2,1),1000);p.Send(Relative(4,2),2000);
        Assert(p.Sent.Count==1&&p.Pointer.DeadlineUs==4000,"send first movement immediately, batch later movement up to 4ms");
        p.Pointer.Tick(4000);
        Assert(p.Last.SequenceEqual(Relative(6,3)),"relative motion preserves distance");
        p.Send(Relative(80,0),5000);p.Send(Relative(60,0),5200);
        p.Send(Relative(-5,0),5300);p.Send(Relative(0,0,1),5400);
        p.Send(Relative(-1,1,1),5600);p.Send(Relative(-3,0,1),5900);
        p.Send(Relative(0,0,1,1),6000);p.Send(Relative(0,0),6100);
        Assert(p.Sent.Skip(2).SelectMany(b=>b).SequenceEqual(new[]{
            Relative(80,0),Relative(60,0),Relative(-5,0),Relative(0,0,1),
            Relative(-1,1,1),Relative(-3,0,1),Relative(0,0,1,1),Relative(0,0)
        }.SelectMany(b=>b)),"signed overflow, reversals, buttons, wheel and release are fences");
        p.Send(Relative(0,0,1),7000);p.Send(Relative(1,0,1),7100);p.Send(Relative(2,0,1),7200);
        p.Pointer.Release();p.Pointer.Tick(25000);
        Assert(p.Last.SequenceEqual(Relative(0,0))&&p.Pointer.DeadlineUs==long.MaxValue,"lost focus releases a held button");
        p=new PointerProbe(false);
        p.Send(Relative(1,0),0);p.Send(Relative(2,0),1000);
        p.Pointer.Tick(4400);p.Send(Relative(2,0),5100);
        Assert(p.Pointer.DeadlineUs==8000,"sub-millisecond wake jitter does not accumulate");
        p.Pointer.Tick(22000);p.Send(Relative(2,0),22100);
        Assert(p.Pointer.DeadlineUs==26000,"stalls do not cause a catch-up burst");
        var sw=Stopwatch.StartNew();
        p=new PointerProbe(false);
        var sample=Relative(1,-1);
        for(int i=0;i<100000;i++)p.Send(sample,i*1000L);
        p.Pointer.Tick(100000000);
        Assert(p.Sent.Count==25001&&p.Sent.Sum(b=>(int)(sbyte)b[6])==100000&&p.Sent.Sum(b=>(int)(sbyte)b[7])==-100000,
            "100,000 simulated 1000Hz events retain distance at 250Hz, elapsed "+sw.ElapsedMilliseconds+"ms");
    }
    const string LegacyNotice="scrcpy-smooth-{0}.exe is a modified scrcpy 5.1 Windows client (https://github.com/Genymobile/scrcpy). SuiShouMirror changes controller.c, scrcpy.c and mouse_uhid.c for local HID touchscreen input (local-touch.h) and legacy pointer pacing (motion.h). Built without USB OTG. Apache License 2.0, see LICENSE.txt.";
    static void CleanupTests(){
        var dir1=Path.Combine(dir,"migration-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir1);
        const string notice="scrcpy-smooth-NOTICE.txt";
        var folder2=Path.Combine(dir1,"custom");
        Directory.CreateDirectory(folder2);
        foreach(string file in new[]{"scrcpy.exe","adb.exe","scrcpy-server","scrcpy-smooth-15.exe","scrcpy-smooth-16.exe","scrcpy-smooth-17.exe","user.txt"})
            File.WriteAllText(Path.Combine(dir1,file),"keep this");
        File.WriteAllText(Path.Combine(dir1,notice),string.Format(LegacyNotice,"15"));
        File.WriteAllText(Path.Combine(folder2,notice),string.Format(LegacyNotice,"16"));
        using(File.Open(Path.Combine(folder2,notice),FileMode.Open,FileAccess.Read,FileShare.None)){
            LegacyClientCleanup.Run(dir1);
            Assert(!File.Exists(Path.Combine(dir1,notice))&&File.Exists(Path.Combine(folder2,notice)),"locked legacy file deferred independently");
        }
        LegacyClientCleanup.Run(dir1);LegacyClientCleanup.Run(dir1);
        Assert(Directory.GetFiles(dir1).Length==7&&!File.Exists(Path.Combine(folder2,notice)),"idempotent migration preserves user files and retries after unlocking");
        File.WriteAllText(Path.Combine(dir1,notice),"not an app-owned file");
        LegacyClientCleanup.Run(dir1);
        Assert(File.Exists(Path.Combine(dir1,notice)),"same-name modified notice preserved");
        Assert(LegacyClientCleanup.Known("scrcpy-smooth-15.exe","CA07AF6E6C77F2C40DA43548C26C57A04D42A5EFD218F6EB80ACCBEFF05536D7")&&
            LegacyClientCleanup.Known("scrcpy-smooth-16.exe","697788984A58CCC0C9B0B48D25D04BA2A57B7A2FAD9C84E6B2EFA895DD9A522E")&&
            !LegacyClientCleanup.Known("scrcpy.exe","CA07AF6E6C77F2C40DA43548C26C57A04D42A5EFD218F6EB80ACCBEFF05536D7"),"exact historical client identity required");
    }
    static int PointerTests(){
        Assert(!typeof(Wizard).Assembly.GetManifestResourceNames().Any(n=>n.IndexOf("smooth",StringComparison.OrdinalIgnoreCase)>=0),
            "no legacy client embedded");
        PacketTests();LocalPointerTests();RelativePointerTests();CleanupTests();WireTests();
        return 0;
    }
}
