using System;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;

internal partial class Wizard {
    // The server deliberately targets the physical panel even for --new-display.
    // Do not infer permission from a selected phone, sound route or app window.
    bool CanPower(Projection s){
        return s!=null&&s.Control&&!s.Independent&&s.DisplayId==0&&!s.WaitingForWindow&&
            !s.Returning&&CurrentSession(s)&&s.Frame!=null&&s.Frame.Connected;
    }
    void ScreenStateChanged(Projection s){
        if(s.Frame!=null)s.Frame.PowerChanged();
        if(SessionFor(selected)==s)UpdateScreenSwitch(s);
    }
    void UpdateScreenSwitch(Projection s){
        var toggle=Find<ToggleButton>("ScreenPower");
        bool available=CanPower(s);
        toggle.IsEnabled=available&&!s.SwitchingScreen;
        toggle.IsChecked=available?s.ScreenOff:false;
        toggle.ToolTip=s==null?L.T("Ui.ScreenPower.AvailableAfterStartingMirrorControlOr"):
            !s.Control?L.T("Ui.ScreenPower.ViewOnlyCantControlThePhone"):
            s.WaitingForWindow?L.T("Ui.ScreenPower.WaitingForMirrorWindow"):
            s.SwitchingScreen?L.T("Ui.ScreenPower.WaitingForPhone"):
            s.ScreenOff==null?L.T("Ui.ScreenPower.ScreenStatusUnknownClickToWake"):
            s.ScreenOff.Value?L.T("Ui.ScreenPower.WakePhoneScreenLeftAltShift"):
            L.T("Ui.ScreenPower.TurnOffThePhoneScreenWhile");
    }
    bool CurrentSession(Projection s){
        Projection current;
        return !closed&&!quit&&sessions.TryGetValue(s.Key,out current)&&current==s&&!s.Client.HasExited;
    }
    void ListenForScreenPower(Projection s){
        // Drain output without saving it. Ignore unrelated output and stale sessions.
        s.Client.OutputDataReceived+=delegate(object sender,System.Diagnostics.DataReceivedEventArgs e){
            bool off=e.Data=="[server] INFO: Device display turned off";
            if(!off&&e.Data!="[server] INFO: Device display turned on")return;
            win.Dispatcher.BeginInvoke((Action)delegate{
                if(!CanPower(s))return;
                s.ScreenOff=off;s.SwitchingScreen=false;
                ScreenStateChanged(s);
                if(SessionFor(selected)!=s)return;
                if(page==3&&!busy)Note(off?L.T("Ui.ScreenPower.PhoneScreenOffMirroringContinuesToggle"):L.T("Ui.ScreenPower.PhoneScreenOn"),false);
            });
        };
        s.Client.BeginOutputReadLine();
    }

    // Address only this client's SDL window. No global keyboard events or foreground changes.
    bool ScreenShortcut(Projection s,bool turnOn){
        if(concealed||!CanPower(s))return false;
        var hwnd=ProjectionHandle(s);
        if(hwnd==IntPtr.Zero)return false;
        const int alt=0x12,shift=0x10,o=0x4F;
        bool ok=ScreenKey(hwnd,alt,0x38,false);
        if(turnOn&&ok)ok=ScreenKey(hwnd,shift,0x2A,false);
        if(ok)ok=ScreenKey(hwnd,o,0x18,false);
        if(ok)ok=ScreenKey(hwnd,o,0x18,true);
        if(turnOn)ok=ScreenKey(hwnd,shift,0x2A,true)&&ok;
        return ScreenKey(hwnd,alt,0x38,true)&&ok;
    }
    static bool ScreenKey(IntPtr h,int key,int scan,bool release){
        int flags=1|(scan<<16)|(release?unchecked((int)0xC0000000):0);
        return PostMessage(h,release?0x101u:0x100u,new IntPtr(key),new IntPtr(flags));
    }
    void SwitchScreen(){
        var s=SessionFor(selected);
        UpdateScreenSwitch(s); // Undo the automatic ToggleButton change until the server confirms.
        SwitchScreen(s);
    }
    async void SwitchScreen(Projection s,bool? wake=null){
        if(!CanPower(s)||s.SwitchingScreen||concealed)return;
        bool turnOn=wake??(s.ScreenOff!=false);
        if(!ScreenShortcut(s,turnOn)){
            Note(L.T("Ui.ScreenPower.CheckThatTheMirrorWindowIs"));return;
        }
        int request=++s.ScreenRequest;
        s.SwitchingScreen=true;ScreenStateChanged(s);
        if(s==SessionFor(selected))Note(turnOn?L.T("Ui.ScreenPower.WakingPhoneScreen"):L.T("Ui.ScreenPower.TurningOffPhoneScreen"),false);
        await Task.Delay(2500);
        if(!CurrentSession(s)||!s.SwitchingScreen||request!=s.ScreenRequest)return;
        s.SwitchingScreen=false;
        // Never claim success on timeout. Make recovery available even if the reply was lost.
        s.ScreenOff=null;
        ScreenStateChanged(s);
        if(SessionFor(selected)!=s)return;
        if(page==3&&!busy)Note(L.T("Ui.ScreenPower.ScreenStatusUnknownClickWakeScreen"));
    }
}
