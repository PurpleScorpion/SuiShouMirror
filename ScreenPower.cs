using System;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;

internal partial class Wizard {
    void UpdateScreenSwitch(Projection s){
        var toggle=Find<ToggleButton>("ScreenPower");
        bool available=s!=null&&s.Control&&!s.WaitingForWindow;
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
        return !closed&&!quit&&sessions.TryGetValue(s.PhoneId,out current)&&current==s&&!s.Client.HasExited;
    }
    void ListenForScreenPower(Projection s){
        // Drain output without saving it. Ignore unrelated output and stale sessions.
        s.Client.OutputDataReceived+=delegate(object sender,System.Diagnostics.DataReceivedEventArgs e){
            bool off=e.Data=="[server] INFO: Device display turned off";
            if(!off&&e.Data!="[server] INFO: Device display turned on")return;
            win.Dispatcher.BeginInvoke((Action)delegate{
                if(!CurrentSession(s))return;
                s.ScreenOff=off;s.SwitchingScreen=false;
                if(SessionFor(selected)!=s)return;
                UpdateScreenSwitch(s);
                if(page==3&&!busy)Note(off?L.T("Ui.ScreenPower.PhoneScreenOffMirroringContinuesToggle"):L.T("Ui.ScreenPower.PhoneScreenOn"),false);
            });
        };
        s.Client.BeginOutputReadLine();
    }

    // Address only this client's SDL window. No global keyboard events or foreground changes.
    static bool ScreenShortcut(IntPtr hwnd,bool turnOn){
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
    async void SwitchScreen(){
        var s=SessionFor(selected);
        UpdateScreenSwitch(s); // Undo the automatic ToggleButton change until the server confirms.
        if(s==null||!s.Control||s.SwitchingScreen||s.WaitingForWindow||concealed)return;
        bool turnOn=s.ScreenOff!=false;
        if(!ScreenShortcut(ProjectionHandle(s),turnOn)){
            Note(L.T("Ui.ScreenPower.CheckThatTheMirrorWindowIs"));return;
        }
        int request=++s.ScreenRequest;
        s.SwitchingScreen=true;UpdateScreenSwitch(s);
        Note(turnOn?L.T("Ui.ScreenPower.WakingPhoneScreen"):L.T("Ui.ScreenPower.TurningOffPhoneScreen"),false);
        await Task.Delay(2500);
        if(!CurrentSession(s)||!s.SwitchingScreen||request!=s.ScreenRequest)return;
        s.SwitchingScreen=false;
        // Never claim success on timeout. Make recovery available even if the reply was lost.
        s.ScreenOff=null;
        if(SessionFor(selected)!=s)return;
        UpdateScreenSwitch(s);
        if(page==3&&!busy)Note(L.T("Ui.ScreenPower.ScreenStatusUnknownClickWakeScreen"));
    }
}
