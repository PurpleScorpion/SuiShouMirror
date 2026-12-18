using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;

internal enum InstallState { Unknown, Installed, Missing }

internal sealed class AppLink {
    public readonly string Key,Title,Package,Edition;
    AppLink(string key,string title,string package,string edition=""){Key=key;Title=title;Package=package;Edition=edition;}
    public static readonly AppLink[] All={
        new AppLink("Novel","番茄小说","com.dragon.read"),
        new AppLink("Douyin","抖音","com.ss.android.ugc.aweme"),
        new AppLink("Fruit","红果短剧","com.phoenix.read"),
        new AppLink("Bili","哔哩哔哩","tv.danmaku.bili"),
        new AppLink("Genshin","原神","com.miHoYo.Yuanshen","国服"),
        new AppLink("Genshin","原神","com.miHoYo.GenshinImpact","国际服")
    };
    // Keep the query scoped to the fixed package names, in one ADB round trip.
    public static InstallState[] Probe(Phone phone,AppLink[] apps){
        string query="u=$(am get-current-user) || exit 1; case $u in ''|*[!0-9]*) exit 1;; esac; "+
            string.Join(" ",apps.Select(a=>"echo SSM_BEGIN; pm list packages --user $u "+a.Package+" 2>&1 && echo SSM_OK;"));
        try{return Parse(Bridge.Shell(phone,query),apps);}
        catch(TimeoutException){return new InstallState[apps.Length];}
        catch(System.ComponentModel.Win32Exception){return new InstallState[apps.Length];}
    }
    public static InstallState[] Parse(string output,AppLink[] apps){
        var result=new InstallState[apps.Length];
        if(output.StartsWith("ERROR"))return result;
        int index=-1;
        bool valid=false,found=false;
        foreach(string line in output.Replace("\r","").Split('\n').Select(l=>l.Trim())){
            if(line=="SSM_BEGIN"){index++;valid=true;found=false;continue;}
            if(!valid||index<0||index>=apps.Length||line=="")continue;
            if(line=="SSM_OK"){
                result[index]=found?InstallState.Installed:InstallState.Missing;
                valid=false;
            }else if(line.StartsWith("package:")){
                if(line=="package:"+apps[index].Package)found=true;
            }else valid=false;
        }
        return result;
    }
    public bool Launch(Phone phone){
        string reply=Bridge.Shell(phone,"am start --user current -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -p "+Package);
        return reply.Contains("Starting:")&&!reply.Contains("Error")&&!reply.Contains("Exception")&&!reply.StartsWith("ERROR");
    }
}

internal partial class Wizard {
    int appRequest;
    bool checkingApps;
    string appDevice;
    void SetupApps(){
        foreach(var item in AppLink.All.GroupBy(a=>a.Key).Select(g=>g.First())){
            var button=Find<Button>(item.Key);
            button.Click+=delegate{var app=button.Tag as AppLink;if(app!=null)Open(app,true);};
            ToolTipService.SetShowOnDisabled(button,true);
        }
        Find<Button>("RetryApps").Click+=delegate{RefreshApps(true);};
    }
    void RenderApps(InstallState[] states){
        bool online=selected!=null&&!selected.Info.Blocked;
        var refresh=Find<Button>("RetryApps");
        refresh.IsEnabled=online&&!checkingApps;
        Find<TextBlock>("RefreshText").Text=checkingApps?"检测中…":"重新检测";
        foreach(var group in Enumerable.Range(0,AppLink.All.Length).GroupBy(i=>AppLink.All[i].Key)){
            // Prefer the domestic client if both editions are present.
            int index=group.First();
            if(states!=null)foreach(var i in group){
                if(states[i]==InstallState.Installed){index=i;break;}
                if(states[i]==InstallState.Unknown)index=i;
            }
            var item=AppLink.All[index];
            string asset=item.Key=="Genshin"?(item.Edition=="国际服"&&states!=null&&states[index]==InstallState.Installed?"genshin":"genshin-cn"):item.Key.ToLowerInvariant();
            Find<Border>(item.Key+"Icon").Background=new ImageBrush(View(asset)){Stretch=Stretch.Uniform};
            var button=Find<Button>(item.Key);
            var label=Find<TextBlock>(item.Key+"State");
            var state=states==null?InstallState.Unknown:states[index];
            // An enclosing overlay or busy state may temporarily disable the entire Home panel.
            bool available=online&&!checkingApps&&state==InstallState.Installed;
            button.IsEnabled=available;
            label.Text=selected==null?"待连接":!online?"暂不支持":checkingApps?"检测中…":
                state==InstallState.Installed?"已安装":state==InstallState.Missing?"未安装":"检测失败";
            button.Tag=available?item:null;
            if(available&&item.Edition!="")label.Text=item.Edition+"已安装";
            label.Foreground=C(available?"08796B":label.Text=="检测失败"?"99460F":"526563");
            button.ToolTip=available?"在当前手机上打开"+item.Title+"并投屏":
                label.Text=="检测失败"?"请解锁手机后重新检测":item.Title+" · "+label.Text;
            AutomationProperties.SetName(button,item.Title+"，"+label.Text);
        }
    }
    async void RefreshApps(bool force=false){
        var phone=selected;
        string key=phone==null||phone.Info.Blocked?null:phone.Id+"#"+phone.Transport;
        if(!force&&key!=null&&key==appDevice)return;
        appDevice=key;
        int request=++appRequest;
        checkingApps=key!=null&&started;
        RenderApps(null);
        if(!checkingApps)return;
        InstallState[] states=null;
        try{states=await Task.Run(()=>AppLink.Probe(phone,AppLink.All));}
        catch(Exception){/* Keep the two projection modes available if the query fails. */}
        if(closed||request!=appRequest)return;
        checkingApps=false;
        RenderApps(states);
    }
}
