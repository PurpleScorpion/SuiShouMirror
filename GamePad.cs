using System;
using System.Linq;
using System.Collections.Generic;

// One live pointer per pressed control. Pointer identifiers remain stable until UP.
sealed class GamePad {
    sealed class Contact { public int Id,X,Y; }
    readonly Dictionary<string,Contact> active=new Dictionary<string,Contact>();
    readonly HashSet<string> directions=new HashSet<string>();
    readonly GameLayout layout;
    readonly int width,height;
    readonly Action<byte[]> output;
    readonly Action<int,Action> after;
    const int AnchorMoves=3;
    int stickStep;
    public int Count {get{return active.Count;}}
    public GamePad(GameLayout map,int w,int h,Action<byte[]> send,Action<int,Action> schedule=null){
        if(w<1||h<1||w>65535||h>65535)throw new ArgumentOutOfRangeException();
        if(map.DynamicStick&&schedule==null)throw new ArgumentNullException("schedule");
        layout=map;width=w;height=h;output=send;after=schedule;
    }
    static void Put(byte[] b,int offset,int n,int len){
        for(int j=offset+len-1;j>=offset;j--){b[j]=(byte)n;n>>=8;}
    }
    void Send(Contact p,int action){
        var b=new byte[32];b[0]=2;b[1]=(byte)action;
        Put(b,6,p.Id,4);Put(b,10,p.X,4);Put(b,14,p.Y,4);
        Put(b,18,width,2);Put(b,20,height,2);Put(b,22,action==1?0:65535,2);
        output(b);
    }
    public void Back(){
        // scrcpy 5.1 INJECT_KEYCODE: write the entire BACK tap before focus can change.
        const int frame=14,androidBack=4;
        var pair=new byte[2*frame];
        Put(pair,2,androidBack,4);
        pair[frame+1]=1; // ACTION_UP after ACTION_DOWN
        Put(pair,frame+2,androidBack,4);
        output(pair);
    }
    public void Lift(string key){
        Contact p;
        if(!active.TryGetValue(key,out p))return;
        active.Remove(key);Send(p,1);
    }
    public void Touch(string key,double x,double y){
        int px=Math.Max(0,Math.Min(width-1,(int)(x*width)));
        int py=Math.Max(0,Math.Min(height-1,(int)(y*height)));
        Contact p;bool move=active.TryGetValue(key,out p);
        if(move&&p.X==px&&p.Y==py)return;
        if(!move){
            if(active.Count>=10)return;
            p=new Contact{Id=Enumerable.Range(0,10).First(i=>!active.Values.Any(c=>c.Id==i))};
            active.Add(key,p);
        }
        p.X=px;p.Y=py;Send(p,move?2:0);
    }
    int Held(string k){return directions.Contains(k)?1:0;}
    void MoveStick(GameKey stick){
        double dx=Held("D")-Held("A"),dy=Held("S")-Held("W");
        double r=layout.Radius*Math.Min(width,height);
        // Some games pick the first MOVE they sample as the floating origin.
        // Keep those samples within 1–3 device pixels, independent of throw.
        if(layout.DynamicStick&&stickStep<=AnchorMoves)r=Math.Min(r,stickStep);
        r/=Math.Max(1,Math.Sqrt(dx*dx+dy*dy));
        Touch("WASD",stick.X+dx*r/width,stick.Y+dy*r/height);
    }
    // One pending step at a time. Re-read the direction on each step so an
    // overlapping key press steers the existing finger without restarting it.
    void Slide(GameKey stick,Contact finger,int step){
        after(step==1?8:12,delegate{
            Contact current;
            // A new gesture can reuse the same numeric Android pointer ID.
            if(!active.TryGetValue("WASD",out current)||current!=finger)return;
            stickStep=step;
            MoveStick(stick);
            if(step<=AnchorMoves)Slide(stick,finger,step+1);
        });
    }
    public void Key(string key,bool down){
        var stick=layout.Get("WASD");
        if(stick!=null&&key.Length==1&&"WASD".Contains(key)){
            if(!(down?directions.Add(key):directions.Remove(key)))return;
            if(directions.Count==0){Lift("WASD");return;}
            if(!active.ContainsKey("WASD")){
                Touch("WASD",stick.X,stick.Y);
                Contact finger;
                if(!active.TryGetValue("WASD",out finger))return;
                if(layout.DynamicStick){
                    stickStep=0;
                    Slide(stick,finger,1);
                    return;
                }
            }
            MoveStick(stick);return;
        }
        var tap=layout.Get(key);
        if(tap==null)return;
        if(down)Touch(key,tap.X,tap.Y);else Lift(key);
    }
    public void Look(double dx,double dy){
        var origin=layout.Get("Look");
        if(origin==null||(dx==0&&dy==0))return;
        Contact c;
        if(!active.TryGetValue("Look",out c)){
            Touch("Look",origin.X,origin.Y);
            if(!active.TryGetValue("Look",out c))return;
        }
        double x=(double)c.X/width+dx*layout.Speed,y=(double)c.Y/height+dy*layout.Speed;
        Touch("Look",x,y);
        if(x<.02||x>.98||y<.02||y>.98)Lift("Look");
    }
    public void ReleasePointer(){
        Lift("Look");Lift("MouseLeft");Lift("MouseRight");Lift("Direct");
    }
    public void Release(){
        directions.Clear();
        foreach(string key in active.Keys.ToArray())Lift(key);
    }
}
