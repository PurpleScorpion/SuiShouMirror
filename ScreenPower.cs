using System;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;

internal partial class Wizard {
    void UpdateScreenSwitch(Projection s){
        var toggle=Find<ToggleButton>("ScreenPower");
        bool available=s!=null&&s.Control&&!s.WaitingForWindow;
        toggle.IsEnabled=available&&!s.SwitchingScreen;
        toggle.IsChecked=available?s.ScreenOff:false;
        toggle.ToolTip=s==null?"开始「手机投屏」或快捷打开应用后可用":
            !s.Control?"「仅看画面」不控制手机。请改用「手机投屏」。":
            s.WaitingForWindow?"正在等待投屏窗口…":
            s.SwitchingScreen?"正在等待手机确认…":
            s.ScreenOff==null?"未确认手机状态，点击尝试恢复亮屏。也可在投屏窗口按左 Alt + Shift + O。":
            s.ScreenOff.Value?"点击恢复手机亮屏  ·  左 Alt + Shift + O":
            "关闭手机屏幕，电脑继续投屏  ·  左 Alt + O";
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
                if(page==3&&!busy)Note(off?"手机已息屏，电脑继续投屏。关闭开关或按左 Alt + Shift + O 恢复亮屏。":"已恢复手机亮屏。",false);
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
            Note("暂时无法操作，请确认投屏窗口仍在运行。");return;
        }
        int request=++s.ScreenRequest;
        s.SwitchingScreen=true;UpdateScreenSwitch(s);
        Note(turnOn?"正在恢复手机亮屏…":"正在关闭手机屏幕…",false);
        await Task.Delay(2500);
        if(!CurrentSession(s)||!s.SwitchingScreen||request!=s.ScreenRequest)return;
        s.SwitchingScreen=false;
        // Never claim success on timeout. Make recovery available even if the reply was lost.
        s.ScreenOff=null;
        if(SessionFor(selected)!=s)return;
        UpdateScreenSwitch(s);
        if(page==3&&!busy)Note("未确认手机屏幕状态。点击「尝试亮屏」或在投屏窗口按左 Alt + Shift + O 恢复。");
    }
}
