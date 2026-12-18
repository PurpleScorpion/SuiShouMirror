using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;

internal sealed class BrandGuide {
    public readonly string Id,Name,About,Number,Menu,Hint;
    public BrandGuide(string id,string name,string about,string number,string menu,string hint){
        Id=id;Name=name;About=about;Number=number;Menu=menu;Hint=hint;
    }
    public static readonly BrandGuide[] All={
        new BrandGuide("xiaomi","小米 / Redmi","我的设备 → 全部参数与信息","OS 版本或 MIUI 版本","更多设置 → 开发者选项","部分系统在「关于手机」里直接显示版本号。POCO 可参考此路径。"),
        new BrandGuide("oppo","OPPO / 一加","关于本机 → 版本信息","版本号","系统与更新 → 开发者选项","部分版本的入口在「系统设置」或「其他设置」中。"),
        new BrandGuide("vivo","vivo / iQOO","关于手机 → 版本信息","软件版本号","系统管理与升级 → 开发者选项","旧版系统可在「系统管理 → 关于手机」中查找软件版本号。"),
        new BrandGuide("realme","真我 realme","关于本机 → 版本","版本号","其他设置 → 开发者选项","部分版本显示「关于手机」或「系统设置」。"),
        new BrandGuide("samsung","三星 Galaxy","关于手机 → 软件信息","编译编号","开发者选项","有些系统称为「版本号」或「Build number」。开发者选项通常在设置底部。"),
        new BrandGuide("honor","荣耀 HONOR","关于手机","版本号","系统和更新 → 开发人员选项","可在设置中搜索「开发人员选项」或「开发者选项」。"),
        new BrandGuide("pixel","Google Pixel","关于手机","版本号（Build number）","系统 → 开发者选项","使用英文系统时，搜索 Developer options → Wireless debugging。"),
        new BrandGuide("huawei","华为","","","","暂不支持"),
        new BrandGuide("android","其他安卓","关于手机","版本号（Build number）","系统 → 开发者选项","也可以在「软件信息」或「版本信息」中查找。各品牌菜单可能不同。")
    };
    public static BrandGuide ById(string id){return All.FirstOrDefault(x=>x.Id==id)??All.Last();}
    public static string Match(string brand,string maker){
        var b=(brand??"").Trim().ToLowerInvariant();
        var m=(maker??"").Trim().ToLowerInvariant();
        foreach(string s in new[]{b,m}){
            if(s=="honor"||s=="荣耀")return "honor";
            if(s=="huawei"||s=="华为")return "huawei";
        }
        foreach(string s in new[]{b,m}){
            switch(s){
                case "xiaomi":case "redmi":case "poco":return "xiaomi";
                case "oneplus":case "oppo":return "oppo";
                case "realme":return "realme";
                case "vivo":case "iqoo":return "vivo";
                case "samsung":return "samsung";
                case "google":return "pixel";
            }
        }
        return "android";
    }
}
internal partial class Wizard {
    BrandGuide brand=BrandGuide.ById("android");
    void SelectBrand(BrandGuide choice){
        if(choice.Id=="huawei")return;
        brand=choice;PreparePhone();
    }
    void PreparePhone(){
        Layout(0,"选择手机品牌","选择后会显示对应的设置路径。已开启无线调试可直接去配对。");
        var choices=new UniformGrid{Columns=3,Rows=3,Margin=new Thickness(-3,-3,-3,9)};
        foreach(var option in BrandGuide.All){
            bool active=option==brand,blocked=option.Id=="huawei";
            var button=Btn(option.Name,()=>SelectBrand(option),active);
            button.Margin=new Thickness(3);button.Padding=new Thickness(2,6,2,6);button.MinHeight=36;
            button.Tag=option.Id;
            AutomationProperties.SetName(button,option.Name+(active?"，已选":""));
            if(blocked){
                button.IsEnabled=false;button.Background=C("E0E4E5");button.Foreground=C("485455");
                button.Cursor=System.Windows.Input.Cursors.Arrow;
                button.ToolTip="暂不支持";ToolTipService.SetShowOnDisabled(button,true);
                ToolTipService.SetInitialShowDelay(button,150);
                AutomationProperties.SetHelpText(button,"暂不支持");
            }else if(!active){button.Background=C("EBF3F0");button.Foreground=C("345954");}
            choices.Children.Add(button);
        }
        body.Children.Add(choices);
        Item("1","设置 → "+brand.About,"连续点 7 次「"+brand.Number+"」，直到看到开发者模式提示。"+brand.Hint);
        Item("2","设置 → "+brand.Menu,"打开这个菜单，再点下一步。手机和电脑需要连接同一可信局域网。");
        Bar(null,null,"下一步  ·  无线调试",WirelessSetup,"已开启，去配对",PairQR);
    }
    bool XiaomiGuide {get{return brand.Id=="xiaomi";}}
    void WirelessSetup(){
        Layout(1,"打开无线调试","手机和电脑请连接同一可信局域网。电脑也可通过网线连接同一路由器。");
        Item("1","找到无线调试","设置 → "+brand.Menu+" → 无线调试。",false,XiaomiGuide?(Guide?)Guide.Entry:null);
        Item("2","点进这一行，打开开关","核对 Wi-Fi 名称，按提示点「允许」。留在这个页面，下一步用它扫码。",false,XiaomiGuide?(Guide?)Guide.Wireless:null);
        if(!XiaomiGuide)Item("i","没有找到这个选项？","尝试在设置里搜索「无线调试」或「Wireless debugging」。手机需运行 Android 11 或更高版本，且系统已开放 ADB 无线配对。");
        Bar("上一步",PreparePhone,"下一步  ·  扫码配对",PairQR);
    }
    FrameworkElement PairExample(Guide g,double width,bool compact=false){
        if(XiaomiGuide)return Example(g,width,compact);
        string text=g==Guide.Scan?"也可能显示「使用二维码配对设备」":g==Guide.Code?"也可能显示「使用配对码配对设备」":"请使用当前页面的「IP 地址和端口」。";
        return Txt(text,14,"466965");
    }
}
