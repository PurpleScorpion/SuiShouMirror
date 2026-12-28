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
        public Phone Device;
        public PhoneTask Detached;
        public int DisplayId,EmptySamples,VideoDelay;
        public bool Returning,CheckingEmpty;
        public IntPtr Video;
        public MirrorWindow Frame;
        public bool Protected;
        public long ProtectedAt;
        public bool Navigating;
        public bool Independent {get{return Detached!=null;}}
        public string Key {get{return Independent?PhoneId+"#"+Detached.Package:PhoneId;}}
        public Process Client;
        public InputTunnel Input;
        public void ReleasePointer(){if(Input!=null)Input.Release();}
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
        if(sessions.TryGetValue(p.Id,out s))return s.Client.HasExited||s.Returning?null:s;
        // mDNS may become available after a window was launched by IP.
        var ep=Bridge.Address(p,snapshot);
        return ep==null?null:sessions.Values.FirstOrDefault(x=>!x.Independent&&!x.Returning&&x.Address==ep&&!x.Client.HasExited);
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
        string title=s.Independent?s.Detached.Caption:L.T(s.Control?"Ui.Wizard.MirrorControl":"Ui.Wizard.PhoneMirrorViewOnly");
        if(s.Independent&&s.Protected)title=L.F("Ui.Guard.Window",title);
        string model=string.IsNullOrEmpty(s.Label)?L.T("Ui.Home.AndroidPhone"):s.Label;
        if(s.Frame!=null)s.Frame.SetTitle(title,model+s.Extra);
        UIntPtr result;
        SendTitle(handle,0x000C,IntPtr.Zero,title+" · "+model+s.Extra,0x0003,100,out result);
        s.RefreshTitle=false;
    }
    void RegisterMirror(Phone p,Process client,AppLink app,bool control,bool fallback,PhoneTask separate=null,int display=0,int videoDelay=0,InputTunnel input=null){
        var s=new Projection{Input=input,Device=p,Detached=separate,DisplayId=display,VideoDelay=videoDelay,Client=client,Address=Bridge.Address(p,snapshot),PhoneId=p.Id,App=app,Control=control,Fallback=fallback,
            Label=DeviceLabel(p),Extra=ProjectionSuffix(p),Virtual=useVirtual,Local=localCursor,Scale=Scale};
        sessions.Add(s.Key,s);
        if(control&&!s.Independent)ListenForScreenPower(s);
        ApplyWindowOptions(s);
        if(!s.Independent)p.Info.ScreenSeen=true;
        watch.Start();ModeBar();UpdateCards();
        if(s.Returning)throw new InvalidOperationException(L.T("Ui.Nav.Unavailable"));
    }
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd,int index);
    static bool IsPinned(IntPtr h){return h!=IntPtr.Zero&&(GetWindowLong(h,-20)&8)!=0;}
    readonly HashSet<string> pinnedPhones=new HashSet<string>();

    // A scrcpy child is no longer a process main window. The child remains
    // the target for device commands, the frame for all desktop operations.
    static IntPtr ProjectionHandle(Projection s){
        if(s==null||s.Client.HasExited)return IntPtr.Zero;
        if(s.Video!=IntPtr.Zero)return Belongs(s.Video,s.Client.Id)?s.Video:IntPtr.Zero;
        s.Client.Refresh();
        var h=s.Client.MainWindowHandle;
        return Belongs(h,s.Client.Id)?h:IntPtr.Zero;
    }
    static IntPtr FrameHandle(Projection s){
        if(s==null||s.Client.HasExited)return IntPtr.Zero;
        if(s.Frame==null)return ProjectionHandle(s);
        var h=s.Frame.Handle;
        return Belongs(h,LocalPid)?h:IntPtr.Zero;
    }
    static bool PinWindow(IntPtr h,bool pin){
        if(h==IntPtr.Zero)return false;
        const uint keepBoundsAndFocus=0x0001|0x0002|0x0010;
        return SetWindowPos(h,new IntPtr(pin?-1:-2),0,0,0,0,keepBoundsAndFocus)&&IsPinned(h)==pin;
    }
    void ApplyWindowOptions(Projection s){
        var h=ProjectionHandle(s);
        if(h==IntPtr.Zero||s.Returning)return;
        s.Video=h;
        s.WaitingForWindow=false;
        AttachFrame(s,h);
        if(s.Returning)return;
        RefreshProjectionTitle(s);
        if(!s.Independent&&pinnedPhones.Contains(s.PhoneId)&&!PinWindow(FrameHandle(s),true)){
            pinnedPhones.Remove(s.PhoneId);
            Note(L.T("Ui.Sessions.CouldntPinThisWindowSelectKeep"));
        }
        if(s.Frame!=null)s.Frame.RefreshPin();
    }
    void TogglePin(){
        if(selected==null||selected.Info.Blocked)return;
        var s=SessionFor(selected);
        SetPin(s,selected.Id);
    }
    void SetPin(Projection s,string deviceId){
        if(s!=null&&(!CurrentSession(s)||s.Returning))return;
        string id=s==null?deviceId:s.PhoneId;
        if(s!=null&&s.Independent){
            var h=FrameHandle(s);
            if(!PinWindow(h,!IsPinned(h)))Note(L.T("Ui.Sessions.CouldntPinThisWindowSelectKeep"));
            if(s.Frame!=null)s.Frame.RefreshPin();
            return;
        }
        bool pin=!pinnedPhones.Contains(id);
        if(s!=null&&!PinWindow(FrameHandle(s),pin)){
            Note(L.T("Ui.Sessions.WaitForTheMirrorWindowTo"));return;
        }
        if(pin)pinnedPhones.Add(id);else pinnedPhones.Remove(id);
        if(s!=null&&s.Frame!=null)s.Frame.RefreshPin();
        UpdateWindowControls();
        Note(!pin?L.T("Ui.Sessions.ThisPhonesWindowIsNoLonger"):s==null?L.T("Ui.Sessions.ThisPhonesNextMirrorWindowWill"):L.T("Ui.Sessions.PinnedForGamesUseBorderlessWindowed"),false);
    }
    void UpdateWindowControls(){
        SyncTools();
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
        PruneAudio();
        foreach(var session in sessions.Values.Where(s=>s.WaitingForWindow&&!s.Returning).ToArray()){
            ApplyWindowOptions(session);
            if(!session.WaitingForWindow)UpdateWindowControls();
        }
        var ended=sessions.Where(kv=>kv.Value.Client.HasExited).ToArray();
        if(ended.Length==0)return;
        foreach(var pair in ended){
            EndGame(pair.Value);
            ReleaseFrame(pair.Value);
            if(pair.Value.Input!=null)pair.Value.Input.Dispose();
            sessions.Remove(pair.Key);
            var proc=pair.Value.Client;
            foreach(var h in hidden.Where(kv=>kv.Value==proc.Id).Select(kv=>kv.Key).ToArray())hidden.Remove(h);
            proc.Dispose();
        }
        if(sessions.Count==0&&audio.Count==0)watch.Stop();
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
        var windows=snapshot.Phones.Select(SessionFor).Where(s=>s!=null&&FrameHandle(s)!=IntPtr.Zero).Distinct().ToList();
        if(windows.Count<2||concealed)return false;
        int cols=Math.Min(windows.Count,Math.Max(2,area.Width/320));
        int rows=(windows.Count+cols-1)/cols;
        int cw=area.Width/cols,ch=area.Height/rows;
        for(int i=0;i<windows.Count;i++){
            var s=windows[i];var h=FrameHandle(s);
            if(IsIconic(h)||IsZoomed(h))ShowWindow(h,9);
            Bounds outer,inner;
            if(!GetWindowRect(h,out outer)||!GetClientRect(ProjectionHandle(s),out inner)||inner.Right<=0||inner.Bottom<=0)return false;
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
