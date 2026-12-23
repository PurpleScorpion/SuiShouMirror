using System;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Windows.Forms;

internal partial class Wizard {
    sealed class Projection {
        public GameInput Game;
        public Process Client;
        public string Address,PhoneId,Label,Extra;
        public bool RefreshTitle;
        public bool WaitingForWindow=true;
        public bool? ScreenOff=false;
        public int ScreenRequest;
        public bool SwitchingScreen;
        public AppLink App;
        public bool Control,Virtual,Local,Fallback;
        public double Scale;
        public string Mode {get{return App!=null?App.Title:Control?L.T("Ui.Wizard.MirrorControl"):L.T("Ui.Wizard.ViewOnly");}}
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
    string ProjectionSuffix(Phone device){
        return snapshot.Phones.Count(p=>Model(p)==Model(device))>1?" · "+DeviceAddress(device):"";
    }
    string ProjectionTitle(Phone device,string title){
        return title+" · "+Model(device)+ProjectionSuffix(device);
    }
    // Only address the verified main window of a client launched by this session.
    // Bound the wait so a stalled mirror cannot hang language selection.
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern IntPtr SendTitle(IntPtr hwnd,uint msg,IntPtr wParam,string title,uint flags,uint timeout,out UIntPtr result);
    void RefreshProjectionTitle(Projection s){
        if(s.Client.HasExited)return;
        var handle=ProjectionHandle(s);
        if(handle==IntPtr.Zero)handle=hidden.FirstOrDefault(p=>p.Value==s.Client.Id&&Belongs(p.Key,s.Client.Id)).Key;
        if(handle==IntPtr.Zero){s.RefreshTitle=s.WaitingForWindow;return;}
        string title=L.T(s.Control?"Ui.Wizard.MirrorControl":"Ui.Wizard.PhoneMirrorViewOnly");
        string model=string.IsNullOrEmpty(s.Label)?L.T("Ui.Home.AndroidPhone"):s.Label;
        UIntPtr result;
        SendTitle(handle,0x000C,IntPtr.Zero,title+" · "+model+s.Extra,0x0003,100,out result);
        s.RefreshTitle=false;
    }
    void RegisterMirror(Phone p,Process client,AppLink app,bool control,bool fallback){
        var s=new Projection{Client=client,Address=Bridge.Address(p,snapshot),PhoneId=p.Id,App=app,Control=control,Fallback=fallback,
            Label=DeviceLabel(p),Extra=ProjectionSuffix(p),Virtual=useVirtual,Local=localCursor,Scale=Scale};
        sessions.Add(p.Id,s);
        if(control)ListenForScreenPower(s);
        ApplyWindowOptions(s);
        p.Info.ScreenSeen=true;
        watch.Start();ModeBar();UpdateCards();
    }
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd,int index);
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
    void ApplyWindowOptions(Projection s){
        var h=ProjectionHandle(s);
        if(h==IntPtr.Zero)return; // A slow client may still be creating its window.
        s.WaitingForWindow=false;
        if(s.RefreshTitle)RefreshProjectionTitle(s);
        if(pinnedPhones.Contains(s.PhoneId)&&!PinWindow(h,true)){
            pinnedPhones.Remove(s.PhoneId);
            Note(L.T("Ui.Sessions.CouldntPinThisWindowSelectKeep"));
        }
    }
    void TogglePin(){
        if(selected==null||selected.Info.Blocked)return;
        var s=SessionFor(selected);
        string id=s==null?selected.Id:s.PhoneId;
        bool pin=!pinnedPhones.Contains(id);
        if(s!=null&&!PinWindow(ProjectionHandle(s),pin)){
            Note(L.T("Ui.Sessions.WaitForTheMirrorWindowTo"));return;
        }
        if(pin)pinnedPhones.Add(id);else pinnedPhones.Remove(id);
        UpdateWindowControls();
        Note(!pin?L.T("Ui.Sessions.ThisPhonesWindowIsNoLonger"):s==null?L.T("Ui.Sessions.ThisPhonesNextMirrorWindowWill"):L.T("Ui.Sessions.PinnedForGamesUseBorderlessWindowed"),false);
    }
    void UpdateWindowControls(){
        var s=SessionFor(selected);
        Find<System.Windows.Controls.TextBlock>("GameText").Text=s!=null&&s.Game!=null?L.T("Ui.Sessions.MappingOn"):L.T("Ui.Wizard.KeyMapping");
        UpdateScreenSwitch(s);
        bool canPin=selected!=null&&!selected.Info.Blocked;
        bool pinned=canPin&&pinnedPhones.Contains(s==null?selected.Id:s.PhoneId);
        var pin=Find<System.Windows.Controls.Button>("PinButton");
        pin.IsEnabled=canPin;
        pin.Background=C(pinned?"08796B":"DFEFEA");
        pin.Foreground=C(pinned?"FFFFFF":"086B5E");
        Find<System.Windows.Controls.TextBlock>("PinText").Text=pinned?L.T("Ui.Sessions.OnTop"):L.T("Ui.Wizard.KeepOnTop");
        pin.ToolTip=pinned?L.T("Ui.Sessions.UnpinThisPhonesMirrorWindow"):L.T("Ui.Sessions.KeepThisPhonesWindowAboveOther");
    }
    void PruneSessions(){
        foreach(var session in sessions.Values.Where(s=>s.WaitingForWindow)){
            ApplyWindowOptions(session);
            if(!session.WaitingForWindow)UpdateWindowControls();
        }
        var ended=sessions.Where(kv=>kv.Value.Client.HasExited).ToArray();
        if(ended.Length==0)return;
        foreach(var pair in ended){
            EndGame(pair.Value);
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
        else if(ended.Any(kv=>kv.Key==selected.Id))Note(L.T("Ui.Sessions.MirrorWindowClosedOpenItAgain"),false);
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
            Note(L.T("Ui.Sessions.OpenAtLeastTwoMirrorWindows"));
        else Note(L.T("Ui.Sessions.MirrorWindowsTiledYouCanMove"),false);
    }
}
