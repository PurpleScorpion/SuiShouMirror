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
    public bool TouchSeen,MouseSeen,ScreenSeen,DirectAccepted;
    public bool TouchChecked,MouseChecked;
    public string GuideId {get{return BrandGuide.Match(Brand,Maker);}}
    public bool Blocked {get{return GuideId=="huawei"||(Api>0&&Api<30);}}
    public bool AvoidHid {get{return (Hid=="missing"||Hid=="restricted")&&!TouchSeen&&!MouseSeen;}}
    public string BlockReason {get{return GuideId=="huawei"?"华为设备暂不支持":"无线配对需要 Android 11 或更高版本";}}
    public string SystemLabel {get{
        var name=Brand!=""?Brand:Maker;
        var os=Release!=""?"Android "+Release:Api>0?"Android API "+Api:"系统版本未知";
        return (name==""?"":name+"  ·  ")+os;
    }}
    public string Status {get{
        if(Blocked)return BlockReason;
        if(TouchSeen)return "已识别虚拟触屏";
        if(MouseSeen)return "已识别虚拟鼠标";
        if(AvoidHid)return Hid=="restricted"?"虚拟输入权限受限":"未检测到虚拟输入接口";
        if(TouchChecked||MouseChecked)return "暂未确认虚拟输入";
        if(Hid=="rw")return "虚拟输入接口可用";
        return "虚拟输入待验证";
    }}
    public string Guidance {get{
        if(Blocked)return "当前版本不提供这台设备的投屏和控制。";
        if(AvoidHid)return "两种虚拟模式都依赖 UHID。投屏时会尝试普通点击，也可以选择仅看画面。";
        if(TouchSeen||MouseSeen)return "设备已注册，实际点按和拖动效果请在投屏窗口确认。";
        if(TouchChecked||MouseChecked)return "系统未返回可确认的输入设备。若无法点击，请在高级设置切换模式。";
        return "打开可控制的投屏后，会继续检测手机是否识别虚拟输入设备。";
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
        Find<TextBlock>("CheckSystem").Text=info==null?"设备离线":info.SystemLabel;
        Find<TextBlock>("CheckInput").Text=info==null?"重新连接后自动检测":info.Status;
        Find<TextBlock>("CheckInput").Foreground=C(info!=null&&(info.Blocked||info.AvoidHid)?"A24A19":"086D60");
        Find<TextBlock>("CheckTip").Text=info==null?"":info.Guidance;
        Find<TextBlock>("CheckLive").Text=info==null||info.Blocked?"":(info.ScreenSeen?"已启动投屏窗口":"无线调试已连接")+
            (info.DirectAccepted?"  ·  普通点击权限检查通过":"");
    }
    async Task VerifyInput(Phone p,bool local,System.Diagnostics.Process active){
        bool seen=await Task.Run(()=>DeviceInfo.Verify(p,local));
        var session=SessionFor(p);
        if(closed||session==null||session.Client!=active)return;
        if(local){p.Info.TouchSeen=seen;p.Info.TouchChecked=true;}
        else{p.Info.MouseSeen=seen;p.Info.MouseChecked=true;}
        if(selected!=null&&selected.Info==p.Info&&page==3){
            UpdateDetails();UpdateCapabilityLabel();
            if(!seen)Note("未能确认虚拟输入。若无法点按，请在「高级设置」尝试"+(local?"兼容模式":"普通点击")+"，然后重开投屏。");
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
