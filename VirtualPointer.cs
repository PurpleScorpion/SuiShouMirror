using System;
using System.IO;
using System.Text;

// scrcpy v5.1 app/src/control_msg.c. The stock client is the sole producer.
// Match the pinned version explicitly; never guess framing for a newer protocol.
internal static class ScrcpyControl {
    internal const int MaxSize=1<<18;
    internal static int U16(byte[] b,int p){return b[p]<<8|b[p+1];}
    internal static int I32(byte[] b,int p){return U16(b,p)<<16|U16(b,p+2);}
    // Return zero until the entire message is buffered (including any payload).
    internal static int Length(byte[] b,int o,int available){
        if(available==0)return 0;
        int n;
        switch(b[o]){
            case 0:n=14;break; // key
            case 1:case 9:case 22: // text, clipboard, scan file
                int header=b[o]==9?14:5;
                if(available<header)return 0;
                int payload=I32(b,o+header-4);
                if(payload<0||payload>MaxSize-header)throw new InvalidDataException();
                n=header+payload;break;
            case 2:n=32;break;
            case 3:n=21;break;
            case 4:case 8:case 10:case 18:n=2;break;
            case 5:case 6:case 7:case 11:case 15:case 17:case 19:case 20:n=1;break;
            case 12: // UHID create: name followed by report descriptor
                if(available<8)return 0;
                int desc=8+b[o+7];
                if(available<desc+2)return 0;
                n=desc+2+U16(b,o+desc);break;
            case 13:
                if(available<5)return 0;
                n=5+U16(b,o+3);break;
            case 14:n=3;break;
            case 16:
                if(available<2)return 0;
                n=2+b[o+1];break;
            case 21:n=5;break;
            default:throw new InvalidDataException();
        }
        return available<n?0:n;
    }
}

// One instance per mirror, used only by its control writer. Stock SDL maps
// window/DPI/letterbox coordinates; all gesture decisions live here.
// Times are monotonic microseconds. No allocation per pointer event.
internal sealed class VirtualPointer {
    const int Period=4000,WheelPeriod=12000,MouseId=2,AxisMax=32767;
    readonly Action<byte[],int,int> write;
    readonly bool local;
    readonly int rotation;
    readonly byte[] touch={13,0,MouseId,0,7,0,0,0,0,0,0,1};
    readonly byte[] mouse={13,0,MouseId,0,5,0,0,0,0,0};
    bool pressed;
    int x,y,queuedX,queuedY,buttons;
    int step,start,wheelX,delta,wheelRotation;
    long nextMove,deadline=long.MaxValue;
    internal long DeadlineUs {get{return deadline;}}
    internal VirtualPointer(bool localCursor,int initialRotation,Action<byte[],int,int> writer){
        local=localCursor;rotation=initialRotation;write=writer;
    }
    internal void Start(){
        if(!local)return;
        // Single-finger touch screen: tip, contact id, X and Y, contact count.
        byte[] descriptor={
            0x05,0x0d,0x09,0x04,0xa1,0x01,
            0x09,0x22,0xa1,0x02,
            0x09,0x42,0x15,0,0x25,1,0x75,1,0x95,1,0x81,2,
            0x75,7,0x81,3,
            0x09,0x51,0x25,0x7f,0x75,8,0x81,2,
            0x05,1,0x09,0x30,0x09,0x31,
            0x15,0,0x26,0xff,0x7f,0x75,16,0x95,2,0x81,2,
            0xc0,0x05,0x0d,0x09,0x54,0x25,1,0x75,8,0x95,1,0x81,2,0xc0
        };
        var name=Encoding.ASCII.GetBytes("SSM Touch");
        byte[] create=new byte[10+name.Length+descriptor.Length];
        create[0]=12;create[2]=MouseId;create[7]=(byte)name.Length;
        name.CopyTo(create,8);create[9+name.Length]=(byte)descriptor.Length;
        descriptor.CopyTo(create,10+name.Length);
        write(create,0,create.Length);
    }
    internal void Process(byte[] b,int o,int length,long now){
        if(local){
            if(b[o]==2){Contact(b,o,now);return;}
            if(b[o]==3){Scroll(b,o,now);return;}
        }else if(b[o]==13&&length==10&&ScrcpyControl.U16(b,o+1)==MouseId){
            if(Relative(b,o,now))return;
        }
        // Respect ordering with all other controls (including key/button edges).
        if(step==0)Flush(now);
        nextMove=0;
        write(b,o,length);
    }
    static int Axis(int n,int size){
        if(n<=0)return 0;
        if(n>=size-1)return AxisMax;
        return (int)(((long)n*32768+16384)/size);
    }
    int Orientation(int w,int h){
        return w>h?(rotation==3?3:1):(rotation==2?2:0);
    }
    static void Rotate(ref int a,ref int b,int orientation){
        int first=a;
        switch(orientation){
            case 1:a=AxisMax-b;b=first;break;
            case 2:a=AxisMax-a;b=AxisMax-b;break;
            case 3:a=b;b=AxisMax-first;break;
        }
    }
    void Report(bool down,int a,int b){
        if(pressed==down&&x==a&&y==b)return;
        touch[5]=(byte)(down?1:0);
        touch[7]=(byte)a;touch[8]=(byte)(a>>8);
        touch[9]=(byte)b;touch[10]=(byte)(b>>8);
        write(touch,0,touch.Length);
        x=a;y=b;pressed=down;
    }
    void Contact(byte[] b,int o,long now){
        // Ignore the additional synthetic pointer used for Ctrl+drag.
        if(ScrcpyControl.I32(b,o+2)==-1&&ScrcpyControl.I32(b,o+6)==-3)return;
        int action=b[o+1];
        if(action==3){Release();return;}
        if(action>2)return;
        if(action!=2&&ScrcpyControl.I32(b,o+24)>1)return;
        if(step!=0){
            if(action!=0)return;
            Release();
        }
        if(action==0?pressed:!pressed)return;
        int a=ScrcpyControl.I32(b,o+10),v=ScrcpyControl.I32(b,o+14);
        int w=ScrcpyControl.U16(b,o+18),h=ScrcpyControl.U16(b,o+20);
        if(w==0||h==0){if(action==1)Release();return;}
        if(!pressed&&(a<0||a>=w||v<0||v>=h))return;
        a=Axis(a,w);v=Axis(v,h);
        Rotate(ref a,ref v,Orientation(w,h));
        if(action==0){
            nextMove=0;
            Report(true,a,v);
            return;
        }
        // Preserve the far point on a quick reversal, even during one 4ms slice.
        if(deadline!=long.MaxValue&&((queuedX-x)*(a-queuedX)<0||(queuedY-y)*(v-queuedY)<0))Flush(now);
        if(action==1){
            deadline=long.MaxValue;
            Report(true,a,v);Release();return;
        }
        if(now>=nextMove){
            deadline=long.MaxValue;
            Report(true,a,v);nextMove=now+Period;
        }else{
            queuedX=a;queuedY=v;deadline=nextMove;
        }
    }
    void Scroll(byte[] b,int o,long now){
        int direction=Math.Sign((short)ScrcpyControl.U16(b,o+15));
        if(direction==0||(pressed&&step==0))return;
        int a=ScrcpyControl.I32(b,o+1),v=ScrcpyControl.I32(b,o+5);
        int w=ScrcpyControl.U16(b,o+9),h=ScrcpyControl.U16(b,o+11);
        if(a<0||v<0||a>=w||v>=h)return;
        if(step!=0){
            if(Math.Sign(delta)==direction)return;
            Release();
        }
        delta=direction*4400;
        wheelX=Math.Max(1800,Math.Min(30960,Axis(a,w)));
        start=Math.Max(6900,Math.Min(25800,Axis(v,h)-delta/2));
        wheelRotation=Orientation(w,h);
        Wheel(now);
    }
    // Keep the gesture clock aligned across small Windows wake-up delays.
    // After a real stall, start fresh instead of replaying backlogged moves.
    static long Next(long due,long now,int period){
        return (due<=now&&now-due<=1000?due:now)+period;
    }
    void Wheel(long now){
        if(step==11){Release();return;}
        int a=wheelX,v=start+delta*step*(20-step)/100;
        Rotate(ref a,ref v,wheelRotation);
        Report(true,a,v);step++;deadline=Next(deadline,now,WheelPeriod);
    }
    // Relative mode keeps SDL capture, DPI residuals and Alt release. Only
    // pure, same-direction HID motion with unchanged buttons may be combined.
    bool Relative(byte[] b,int o,long now){
        int dx=(sbyte)b[o+6],dy=(sbyte)b[o+7],state=b[o+5];
        if((dx==0&&dy==0)||b[o+8]!=0||b[o+9]!=0||state!=buttons){
            Flush(now);buttons=state;return false;
        }
        if(deadline!=long.MaxValue){
            int px=(sbyte)mouse[6],py=(sbyte)mouse[7];
            if(px*dx>=0&&py*dy>=0&&Math.Abs(px+dx)<=127&&Math.Abs(py+dy)<=127){
                mouse[6]=(byte)(px+dx);mouse[7]=(byte)(py+dy);
                return true;
            }
            Flush(now);
        }
        if(now>=nextMove){
            write(b,o,10);nextMove=now+Period;
        }else{
            mouse[5]=(byte)state;mouse[6]=(byte)dx;mouse[7]=(byte)dy;
            deadline=nextMove;
        }
        return true;
    }
    void Flush(long now){
        if(deadline==long.MaxValue)return;
        if(local)Report(true,queuedX,queuedY);
        else write(mouse,0,mouse.Length);
        nextMove=Next(deadline,now,Period);
        deadline=long.MaxValue;
    }
    internal void Tick(long now){
        if(now<deadline)return;
        if(step!=0)Wheel(now);else Flush(now);
    }
    internal void Release(){
        if(step==0)Flush(0);
        step=0;deadline=long.MaxValue;nextMove=0;
        if(pressed)Report(false,x,y);
        if(buttons!=0){
            buttons=0;mouse[5]=mouse[6]=mouse[7]=0;
            write(mouse,0,mouse.Length);
        }
    }
}
