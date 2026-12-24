using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;

internal enum InstallState { Unknown, Installed, Missing }

internal sealed class AppLink {
    public readonly string Key,Package;
    readonly string titleKey,editionKey;
    public string Title {get{return L.T(titleKey);}}
    public string Edition {get{return L.Caption(editionKey);}}
    AppLink(string key,string title,string package,string edition=""){Key=key;titleKey=title;Package=package;editionKey=edition;}
    public static readonly AppLink[] All={
        new AppLink("Novel","Ui.Wizard.FanqieReader","com.dragon.read"),
        new AppLink("Douyin","Ui.Wizard.Douyin","com.ss.android.ugc.aweme"),
        new AppLink("Fruit","Ui.Wizard.Hongguo","com.phoenix.read"),
        new AppLink("Bili","Ui.Wizard.Bilibili","tv.danmaku.bili"),
        new AppLink("Genshin","Ui.Wizard.GenshinImpact","com.miHoYo.Yuanshen","Ui.Apps.China"),
        new AppLink("Genshin","Ui.Wizard.GenshinImpact","com.miHoYo.GenshinImpact","Ui.Apps.GlobalEdition")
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
        string reply=Bridge.Shell(phone,"am start --user current --display 0 -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -p "+Package);
        return reply.Contains("Starting:")&&!reply.Contains("Error")&&!reply.Contains("Exception")&&!reply.StartsWith("ERROR");
    }
}

internal partial class Wizard {
    // Original pictograms. Package names and adjacent text identify the apps.
    static readonly System.Collections.Generic.Dictionary<string,ImageSource> icons=
        new System.Collections.Generic.Dictionary<string,ImageSource>();
    ImageSource View(string name){
        ImageSource image;
        if(icons.TryGetValue(name,out image))return image;
        string top,bottom,accent,shape,detail;
        switch(name){
            case "novel":
                top="FF9E50";bottom="E6522F";accent="FFE5A3";
                shape="M6,9 Q11,7 16,10 V26 Q11,23 6,25 Z M18,10 Q23,7 28,9 V25 Q23,23 18,26 Z";
                detail="M21,7 H25 V17 L23,15 L21,17 Z";break;
            case "douyin":
                top="3F467C";bottom="171B35";accent="87E4D5";
                shape="M7,14 H10 V21 H7 Z M15.5,6 H18.5 V28 H15.5 Z M24,13 H27 V20 H24 Z";
                detail="M11,10 H14 V24 H11 Z M20,9 H23 V23 H20 Z";break;
            case "fruit":
                top="FF8666";bottom="E33252";accent="FFE7A0";
                shape="M6,14 H28 V24 Q28,27 25,27 H9 Q6,27 6,24 Z M14,17 V24 L21,20.5 Z M5,9 L26,5 L27,10 L6,14 Z";
                detail="M9,8 L12,7.4 L16,11.7 L13,12.3 Z M18,6.5 L21,5.9 L25,10.2 L22,10.8 Z";break;
            case "bili":
                top="63BBF4";bottom="3571D0";accent="BBE8FF";
                shape="M8,8 H26 Q29,8 29,11 V21 Q29,24 26,24 H8 Q5,24 5,21 V11 Q5,8 8,8 Z M14,11.5 V20.5 L22,16 Z";
                detail="M11,26 H23 V28 H11 Z";break;
            case "genshin":
            case "genshin-cn":
                bool global=name=="genshin";
                top=global?"579CC9":"8A80C9";bottom=global?"253D74":"44376D";accent="FFE59A";
                shape="M17,4 L20.5,13.5 L30,17 L20.5,20.5 L17,30 L13.5,20.5 L4,17 L13.5,13.5 Z M17,12 L21,17 L17,22 L13,17 Z";
                detail="M25,4 L26.5,7.5 L30,9 L26.5,10.5 L25,14 L23.5,10.5 L20,9 L23.5,7.5 Z M8,22 L9,24.5 L11.5,25.5 L9,26.5 L8,29 L7,26.5 L4.5,25.5 L7,24.5 Z";break;
            default:throw new ArgumentException("Unknown shortcut","name");
        }
        var drawing=new DrawingGroup();
        using(var dc=drawing.Open()){
            dc.DrawRoundedRectangle(new LinearGradientBrush(C(top).Color,C(bottom).Color,65),null,new Rect(0,0,34,34),9,9);
            dc.DrawGeometry(Brushes.White,null,Geometry.Parse(shape));
            dc.DrawGeometry(C(accent),null,Geometry.Parse(detail));
        }
        image=new DrawingImage(drawing);image.Freeze();icons[name]=image;return image;
    }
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
    InstallState[] lastApps;
    void RenderApps(InstallState[] states){
        lastApps=states;
        bool online=selected!=null&&!selected.Info.Blocked;
        var refresh=Find<Button>("RetryApps");
        refresh.IsEnabled=online&&!checkingApps;
        Find<TextBlock>("RefreshText").Text=checkingApps?L.T("Ui.Apps.Checking"):L.T("Ui.Wizard.CheckAgain");
        foreach(var group in Enumerable.Range(0,AppLink.All.Length).GroupBy(i=>AppLink.All[i].Key)){
            // Prefer the domestic client if both editions are present.
            int index=group.First();
            if(states!=null)foreach(var i in group){
                if(states[i]==InstallState.Installed){index=i;break;}
                if(states[i]==InstallState.Unknown)index=i;
            }
            var item=AppLink.All[index];
            string asset=item.Key=="Genshin"?(item.Package=="com.miHoYo.GenshinImpact"&&states!=null&&states[index]==InstallState.Installed?"genshin":"genshin-cn"):item.Key.ToLowerInvariant();
            Find<Border>(item.Key+"Icon").Background=new ImageBrush(View(asset)){Stretch=Stretch.Uniform};
            var button=Find<Button>(item.Key);
            var label=Find<TextBlock>(item.Key+"State");
            var state=states==null?InstallState.Unknown:states[index];
            // An enclosing overlay or busy state may temporarily disable the entire Home panel.
            bool available=online&&!checkingApps&&state==InstallState.Installed;
            button.IsEnabled=available;
            label.Text=selected==null?L.T("Ui.Apps.Offline"):!online?L.T("Ui.Apps.Unsupported"):checkingApps?L.T("Ui.Apps.Checking"):
                state==InstallState.Installed?L.T("Ui.Apps.Installed"):state==InstallState.Missing?L.T("Ui.Apps.NotInstalled"):L.T("Ui.Apps.CheckFailed");
            button.Tag=available?item:null;
            if(available&&item.Edition!="")label.Text=L.F("Ui.Apps.EditionInstalled",item.Edition);
            bool failed=online&&!checkingApps&&state==InstallState.Unknown;
            label.Foreground=C(available?"08796B":failed?"99460F":"526563");
            button.ToolTip=available?L.F("Ui.Apps.OpenOnThisPhoneAndStart",item.Title):
                failed?L.T("Ui.Apps.UnlockYourPhoneAndCheckAgain"):item.Title+" · "+label.Text;
            AutomationProperties.SetName(button,item.Title+(L.Chinese?"，":", ")+label.Text);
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
