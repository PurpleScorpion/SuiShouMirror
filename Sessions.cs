using System;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Windows.Forms;

internal partial class Wizard {
    sealed class Projection {
        public Process Client;
        public string Address,PhoneId;
        public bool WaitingForWindow=true,LongSwipe;
        public bool CanSwipe {get{return Control&&Virtual&&Local&&!Fallback;}}
        public AppLink App;
        public bool Control,Virtual,Local,Fallback;
        public double Scale;
        public string Mode {get{return App!=null?App.Title:Control?"手机投屏":"仅看画面";}}
    }
    // UI thread only. Startup is serialized, but each running client has its own lifetime.
    readonly Dictionary<string,Projection> sessions=new Dictionary<string,Projection>();
    Projection SessionFor(Phone p){
        if(p==null)return null;
        Projection s;
        if(sessions.TryGetValue(p.Id,out s))return s.Client.HasExited?null:s;
        // mDNS may become available after a window was launched by IP.
        var ep=Bridge.Address(p,snapshot);
        return ep==null?null:sessions.Values.FirstOrDefault(x=>x.Address==ep&&!x.Client.HasExited);
    }
    string ProjectionTitle(Phone device,string title){
        string label=Model(device);
        if(snapshot.Phones.Count(p=>Model(p)==label)>1)
            label+=" · "+DeviceAddress(device);
        return title+" · "+label;
    }
    void RegisterMirror(Phone p,Process client,AppLink app,bool control,bool fallback){
        var s=new Projection{Client=client,Address=Bridge.Address(p,snapshot),PhoneId=p.Id,App=app,Control=control,Fallback=fallback,
            Virtual=useVirtual,Local=localCursor,Scale=Scale,LongSwipe=app!=null&&app.Key=="Fruit"};
        sessions.Add(p.Id,s);
        ApplyWindowOptions(s);
        p.Info.ScreenSeen=true;
        watch.Start();ModeBar();UpdateCards();
    }
    const string LongSwipeKey="SuiShouMirror.LongSwipe";
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr hwnd,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr hwnd,string name,IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr hwnd,string name);
    static bool IsPinned(IntPtr h){return h!=IntPtr.Zero&&(GetWindowLong(h,-20)&8)!=0;}
    readonly HashSet<string> pinnedPhones=new HashSet<string>();

    static IntPtr ProjectionHandle(Projection s){
        if(s==null||s.Client.HasExited)return IntPtr.Zero;
        s.Client.Refresh();
        var h=s.Client.MainWindowHandle;
        return Belongs(h,s.Client.Id)?h:IntPtr.Zero;
    }
    static bool PinWindow(IntPtr h,bool pin){
        if(h==IntPtr.Zero)return false;
        const uint keepBoundsAndFocus=0x0001|0x0002|0x0010;
        return SetWindowPos(h,new IntPtr(pin?-1:-2),0,0,0,0,keepBoundsAndFocus)&&IsPinned(h)==pin;
    }
    static bool SetSwipe(IntPtr h,bool longer){
        if(h==IntPtr.Zero)return false;
        if(longer)return SetProp(h,LongSwipeKey,new IntPtr(1));
        RemoveProp(h,LongSwipeKey);
        return GetProp(h,LongSwipeKey)==IntPtr.Zero;
    }
    void ApplyWindowOptions(Projection s){
        var h=ProjectionHandle(s);
        if(h==IntPtr.Zero)return; // A slow client may still be creating its window.
        s.WaitingForWindow=false;
        if(pinnedPhones.Contains(s.PhoneId)&&!PinWindow(h,true)){
            pinnedPhones.Remove(s.PhoneId);
            Note("置顶失败，请再点一次「投屏置顶」。");
        }
        if(s.CanSwipe&&!SetSwipe(h,s.LongSwipe)){
            s.LongSwipe=false;
            Note("未能设置滚轮滑动，请重开投屏。");
        }
    }
    void TogglePin(){
        if(selected==null||selected.Info.Blocked)return;
        var s=SessionFor(selected);
        string id=s==null?selected.Id:s.PhoneId;
        bool pin=!pinnedPhones.Contains(id);
        if(s!=null&&!PinWindow(ProjectionHandle(s),pin)){
            Note("暂时无法设置置顶，请等投屏窗口出现后重试。");return;
        }
        if(pin)pinnedPhones.Add(id);else pinnedPhones.Remove(id);
        UpdateWindowControls();
        Note(!pin?"已取消这台手机的投屏置顶。":s==null?"这台手机下次打开投屏时会自动置顶。":"投屏已置顶。玩游戏时建议使用无边框窗口模式。",false);
    }
    void ToggleSwipe(){
        var s=SessionFor(selected);
        if(s==null||!s.CanSwipe)return;
        if(!SetSwipe(ProjectionHandle(s),!s.LongSwipe)){Note("无法切换滚轮滑动，请重开投屏。");return;}
        s.LongSwipe=!s.LongSwipe;
        UpdateWindowControls();
        Note(s.LongSwipe?"滚轮已改为长滑，适合红果短剧。":"滚轮已恢复标准滑动。",false);
    }
    void UpdateWindowControls(){
        var s=SessionFor(selected);
        bool canPin=selected!=null&&!selected.Info.Blocked;
        bool pinned=canPin&&pinnedPhones.Contains(s==null?selected.Id:s.PhoneId);
        var pin=Find<System.Windows.Controls.Button>("PinButton");
        pin.IsEnabled=canPin;
        pin.Background=C(pinned?"08796B":"DFEFEA");
        pin.Foreground=C(pinned?"FFFFFF":"086B5E");
        Find<System.Windows.Controls.TextBlock>("PinText").Text=pinned?"已置顶":"投屏置顶";
        pin.ToolTip=pinned?"点击取消这台手机的置顶":"让这台手机的投屏窗口保持在其他窗口上方";
        var wheel=Find<System.Windows.Controls.Button>("WheelButton");
        bool show=s!=null&&s.CanSwipe;
        wheel.Visibility=show?System.Windows.Visibility.Visible:System.Windows.Visibility.Collapsed;
        Find<System.Windows.Controls.StackPanel>("MouseStatus").Visibility=show?System.Windows.Visibility.Collapsed:System.Windows.Visibility.Visible;
        if(!show)return;
        wheel.Content=s.LongSwipe?"滚轮 · 长滑":"滚轮 · 标准";
        wheel.Background=C(s.LongSwipe?"D8F4E8":"EDF3F1");
        wheel.ToolTip=s.LongSwipe?"点击恢复标准滚动":"点击切换到长滑，适合红果等短剧应用";
    }
    void PruneSessions(){
        foreach(var session in sessions.Values.Where(s=>s.WaitingForWindow)){
            ApplyWindowOptions(session);
            if(!session.WaitingForWindow)UpdateWindowControls();
        }
        var ended=sessions.Where(kv=>kv.Value.Client.HasExited).ToArray();
        if(ended.Length==0)return;
        foreach(var pair in ended){
            sessions.Remove(pair.Key);
            var proc=pair.Value.Client;
            foreach(var h in hidden.Where(kv=>kv.Value==proc.Id).Select(kv=>kv.Key).ToArray())hidden.Remove(h);
            proc.Dispose();
        }
        if(sessions.Count==0)watch.Stop();
        if(page!=3)return;
        ModeBar();UpdateCards();
        if(busy||selected==null||selected.Info.Blocked)return;
        if(snapshot.Phones.Count>1)CardHint();
        else if(ended.Any(kv=>kv.Key==selected.Id))Note("投屏窗口已关闭。可以重新打开，或在手机上关闭无线调试。",false);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Bounds rect);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Bounds rect);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);

    // Keep the current client aspect ratio and account for each window's non-client frame.
    bool TileWindows(Rectangle area){
        var windows=new List<IntPtr>();
        foreach(var p in snapshot.Phones){
            var s=SessionFor(p);
            if(s==null)continue;
            s.Client.Refresh();
            var h=s.Client.MainWindowHandle;
            if(Belongs(h,s.Client.Id))windows.Add(h);
        }
        if(windows.Count<2||concealed)return false;
        int cols=Math.Min(windows.Count,Math.Max(2,area.Width/320));
        int rows=(windows.Count+cols-1)/cols;
        int cw=area.Width/cols,ch=area.Height/rows;
        for(int i=0;i<windows.Count;i++){
            var h=windows[i];
            if(IsIconic(h)||IsZoomed(h))ShowWindow(h,9);
            Bounds outer,inner;
            if(!GetWindowRect(h,out outer)||!GetClientRect(h,out inner)||inner.Right<=0||inner.Bottom<=0)return false;
            int dx=outer.Right-outer.Left-inner.Right,dy=outer.Bottom-outer.Top-inner.Bottom;
            double scale=Math.Min((cw-dx-8.0)/inner.Right,(ch-dy-12.0)/inner.Bottom);
            if(scale<=0)return false;
            int width=(int)(inner.Right*scale)+dx,height=(int)(inner.Bottom*scale)+dy;
            int x=area.X+i%cols*cw+(cw-width)/2,y=area.Y+i/cols*ch+(ch-height)/2;
            if(!SetWindowPos(h,IsPinned(h)?new IntPtr(-1):IntPtr.Zero,x,y,width,height,0x0010|0x4000))return false;
        }
        return true;
    }
    void TileProjections(){
        if(!TileWindows(Screen.FromHandle(ownerHandle).WorkingArea))
            Note("请等至少两台手机的投屏窗口打开后再试。");
        else Note("投屏窗口已并排显示。可以单独拖动或关闭任意窗口。",false);
    }
}
