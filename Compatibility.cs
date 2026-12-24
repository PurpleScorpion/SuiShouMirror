using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal sealed class DeviceInfo {
    public string Brand="",Maker="",Release="",Label="",Hid="unknown";
    public int Api;
    internal string Launcher;
    public bool TouchSeen,MouseSeen,ScreenSeen,DirectAccepted;
    public bool TouchChecked,MouseChecked;
    public string GuideId {get{return BrandGuide.Match(Brand,Maker);}}
    public bool Blocked {get{return GuideId=="huawei"||(Api>0&&Api<30);}}
    public bool AvoidHid {get{return (Hid=="missing"||Hid=="restricted")&&!TouchSeen&&!MouseSeen;}}
    public string BlockReason {get{return GuideId=="huawei"?L.T("Ui.Compatibility.HuaweiDevicesArentSupportedYet"):L.T("Ui.Compatibility.WirelessPairingRequiresAndroid11Or");}}
    public string SystemLabel {get{
        var name=Brand!=""?Brand:Maker;
        var os=Release!=""?"Android "+Release:Api>0?"Android API "+Api:L.T("Ui.Compatibility.UnknownAndroidVersion");
        return (name==""?"":name+"  ·  ")+os;
    }}
    public string Status {get{
        if(Blocked)return BlockReason;
        if(TouchSeen)return L.T("Ui.Compatibility.VirtualTouchscreenDetected");
        if(MouseSeen)return L.T("Ui.Compatibility.VirtualMouseDetected");
        if(AvoidHid)return Hid=="restricted"?L.T("Ui.Compatibility.VirtualInputRestricted"):L.T("Ui.Compatibility.NoVirtualInputInterface");
        if(TouchChecked||MouseChecked)return L.T("Ui.Compatibility.VirtualInputUnconfirmed");
        if(Hid=="rw")return L.T("Ui.Compatibility.VirtualInputAvailable");
        return L.T("Ui.Compatibility.VirtualInputPending");
    }}
    public string Guidance {get{
        if(Blocked)return L.T("Ui.Compatibility.ThisVersionCantMirrorOrControl");
        if(AvoidHid)return L.T("Ui.Compatibility.BothVirtualModesNeedUHIDWell");
        if(TouchSeen||MouseSeen)return L.T("Ui.Compatibility.InputDeviceRegisteredTryClickingAnd");
        if(TouchChecked||MouseChecked)return L.T("Ui.Compatibility.NoInputDeviceCouldBeVerified");
        return L.T("Ui.Compatibility.StartMirroringWithControlToCheck");
    }}
    const string Probe="echo SSM_BEGIN; getprop ro.product.brand; getprop ro.product.manufacturer; getprop ro.build.version.release; getprop ro.build.version.sdk; getprop ro.product.marketname; if [ -c /dev/uhid ] && [ -r /dev/uhid ] && [ -w /dev/uhid ]; then echo rw; elif [ -e /dev/uhid ]; then echo restricted; else echo missing; fi; echo SSM_END";
    static string Clean(string value,int limit){
        return value.Length<=limit && !value.Any(char.IsControl)?value.Trim():"";
    }
    public static DeviceInfo Parse(string output){
        var info=new DeviceInfo();
        var lines=output.Replace("\r","").Split('\n');
        int pos=Array.IndexOf(lines,"SSM_BEGIN");
        if(pos<0||pos+7>=lines.Length||lines[pos+7]!="SSM_END")return info;
        info.Brand=Clean(lines[pos+1],40);info.Maker=Clean(lines[pos+2],40);
        info.Release=Clean(lines[pos+3],18);
        int api;if(int.TryParse(lines[pos+4],out api)&&api>0&&api<1000)info.Api=api;
        info.Label=Clean(lines[pos+5],64);
        string hid=lines[pos+6];
        if(hid=="rw"||hid=="missing"||hid=="restricted")info.Hid=hid;
        return info;
    }
    public static DeviceInfo Read(Phone p){
        try{return Parse(Bridge.Run("-s "+p.Id+" shell "+Probe,null,3500));}
        catch(TimeoutException){return new DeviceInfo();}
    }
    public static bool MatchesInput(string events,bool local){
        if(string.IsNullOrEmpty(events)||events.StartsWith("ERROR"))return false;
        foreach(var group in Regex.Split(events,@"(?m)^\s*add device \d+:")){
            if(local && Regex.IsMatch(group,"name:\\s*\"SSM Touch\"") && group.Contains("INPUT_PROP_DIRECT"))return true;
            if(!local && Regex.IsMatch(group,"name:\\s*\"scrcpy\"")&&group.Contains("REL_X")&&group.Contains("REL_Y"))return true;
        }
        return false;
    }
    public static bool Verify(Phone p,bool local){
        try{
            for(int n=0;n<3;n++){
                Thread.Sleep(n==0?200:400);
                var data=Bridge.Run("-s "+p.Id+" shell getevent -pl | grep -E 'add device |name:|INPUT_PROP_DIRECT|REL_X|REL_Y'",null,2000);
                if(MatchesInput(data,local))return true;
                if(data.StartsWith("ERROR"))break;
            }
        }catch(TimeoutException){}
        return false;
    }
}

internal partial class Wizard {
    void ReportDetails(Phone phone){
        var info=phone==null?null:phone.Info;
        Find<TextBlock>("CheckSystem").Text=info==null?L.T("Ui.Compatibility.DeviceOffline"):info.SystemLabel;
        Find<TextBlock>("CheckInput").Text=info==null?L.T("Ui.Compatibility.RecheckOnReconnect"):info.Status;
        Find<TextBlock>("CheckInput").Foreground=C(info!=null&&(info.Blocked||info.AvoidHid)?"A24A19":"086D60");
        Find<TextBlock>("CheckTip").Text=info==null?"":info.Guidance;
        Find<TextBlock>("CheckLive").Text=info==null||info.Blocked?"":(info.ScreenSeen?L.T("Ui.Compatibility.MirrorWindowOpened"):L.T("Ui.Wizard.WirelessDebuggingConnected"))+
            (info.DirectAccepted?L.T("Ui.Compatibility.DirectTouchAllowed"):"");
    }
    async Task VerifyInput(Phone p,bool local,System.Diagnostics.Process active){
        bool seen=await Task.Run(()=>DeviceInfo.Verify(p,local));
        var session=SessionFor(p);
        if(closed||session==null||session.Client!=active)return;
        if(local){p.Info.TouchSeen=seen;p.Info.TouchChecked=true;}
        else{p.Info.MouseSeen=seen;p.Info.MouseChecked=true;}
        if(selected!=null&&selected.Info==p.Info&&page==3){
            UpdateDetails();UpdateCapabilityLabel();
            if(!seen)Note(L.F("Ui.Compatibility.CouldntVerifyVirtualInputIfClicks",local?L.T("Ui.Compatibility.Compatibility"):L.T("Ui.Compatibility.DirectTouch")));
        }
    }
    void UpdateCapabilityLabel(){
        var text=Find<TextBlock>("Capability");
        text.Visibility=selected==null?Visibility.Collapsed:Visibility.Visible;
        if(selected==null)return;
        var i=selected.Info;
        text.Text=i.Status;
        text.Foreground=C(i.Blocked||i.AvoidHid?"FFDE9D":"B2FADB");
        text.ToolTip=i.SystemLabel+" · "+i.Guidance;
    }
}
