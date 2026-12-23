using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;

internal sealed class BrandGuide {
    public readonly string Id;
    readonly string nameKey,aboutKey,numberKey,menuKey,hintKey;
    public string Name {get{return L.Caption(nameKey);}}
    public string About {get{return L.Caption(aboutKey);}}
    public string Number {get{return L.Caption(numberKey);}}
    public string Menu {get{return L.Caption(menuKey);}}
    public string Hint {get{return L.Caption(hintKey);}}
    public BrandGuide(string id,string name,string about,string number,string menu,string hint){
        Id=id;nameKey=name;aboutKey=about;numberKey=number;menuKey=menu;hintKey=hint;
    }
    public static readonly BrandGuide[] All={
        new BrandGuide("xiaomi","Ui.Brands.XiaomiRedmi","Ui.Brands.MyDeviceAllSpecs","Ui.Brands.OSVersionOrMIUIVersion","Ui.Brands.AdditionalSettingsDeveloperOptions","Ui.Brands.SomeVersionsShowTheVersionDirectly"),
        new BrandGuide("oppo","Ui.Brands.OPPOOnePlus","Ui.Brands.AboutDeviceVersionInfo","Ui.Brands.BuildNumber","Ui.Brands.SystemUpdatesDeveloperOptions","Ui.Brands.SomeVersionsListItUnderSystem"),
        new BrandGuide("vivo","vivo / iQOO","Ui.Brands.AboutPhoneVersionInfo","Ui.Brands.SoftwareVersion","Ui.Brands.SystemManagementUpgradeDeveloperOptions","Ui.Brands.OnOlderVersionsLookForSoftware"),
        new BrandGuide("realme","Ui.Brands.Realme","Ui.Brands.AboutDeviceVersion","Ui.Brands.BuildNumber","Ui.Brands.OtherSettingsDeveloperOptions","Ui.Brands.OnSomeVersionsLookForAbout"),
        new BrandGuide("samsung","Ui.Brands.SamsungGalaxy","Ui.Brands.AboutPhoneSoftwareInformation","Ui.Brands.BuildNumber2","Ui.Brands.DeveloperOptions","Ui.Brands.ItMayAlsoBeCalledVersion"),
        new BrandGuide("honor","Ui.Brands.HONOR","Ui.Brands.AboutPhone","Ui.Brands.BuildNumber","Ui.Brands.SystemUpdatesDeveloperOptions2","Ui.Brands.YouCanSearchSettingsForDeveloper"),
        new BrandGuide("pixel","Google Pixel","Ui.Brands.AboutPhone","Ui.Brands.BuildNumber3","Ui.Brands.SystemDeveloperOptions","Ui.Brands.SearchSettingsForDeveloperOptionsWireless"),
        new BrandGuide("huawei","Ui.Brands.Huawei","","","","Ui.Apps.Unsupported"),
        new BrandGuide("android","Ui.Brands.OtherAndroid","Ui.Brands.AboutPhone","Ui.Brands.BuildNumber3","Ui.Brands.SystemDeveloperOptions","Ui.Brands.AlsoCheckSoftwareInformationOrVersion")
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
        Layout(0,L.T("Ui.Brands.ChooseYourPhoneBrand"),L.T("Ui.Brands.SelectABrandForInstructionsIf"));
        var choices=new UniformGrid{Columns=3,Rows=3,Margin=new Thickness(-3,-3,-3,9)};
        foreach(var option in BrandGuide.All){
            bool active=option==brand,blocked=option.Id=="huawei";
            var button=Btn(option.Name,()=>SelectBrand(option),active);
            button.Margin=new Thickness(3);button.Padding=new Thickness(2,6,2,6);button.MinHeight=36;
            button.Tag=option.Id;
            AutomationProperties.SetName(button,option.Name+(active?L.T("Ui.LanguageMenu.Selected"):""));
            if(blocked){
                button.IsEnabled=false;button.Background=C("E0E4E5");button.Foreground=C("485455");
                button.Cursor=System.Windows.Input.Cursors.Arrow;
                button.ToolTip=L.T("Ui.Apps.Unsupported");ToolTipService.SetShowOnDisabled(button,true);
                ToolTipService.SetInitialShowDelay(button,150);
                AutomationProperties.SetHelpText(button,L.T("Ui.Apps.Unsupported"));
            }else if(!active){button.Background=C("EBF3F0");button.Foreground=C("345954");}
            choices.Children.Add(button);
        }
        body.Children.Add(choices);
        Item("1",L.T("Ui.Brands.Settings")+brand.About,L.F("Ui.Brands.TapSevenTimesUntilYouSee",brand.Number,brand.Hint));
        Item("2",L.T("Ui.Brands.Settings")+brand.Menu,L.T("Ui.Brands.OpenThisMenuThenSelectNext"));
        Bar(null,null,L.T("Ui.Brands.NextWirelessDebugging"),WirelessSetup,L.T("Ui.Brands.AlreadyOnPairNow"),PairQR);
    }
    bool XiaomiGuide {get{return brand.Id=="xiaomi";}}
    void WirelessSetup(){
        Layout(1,L.T("Ui.Brands.EnableWirelessDebugging"),L.T("Ui.Brands.UseTheSameTrustedNetworkYour"));
        Item("1",L.T("Ui.Brands.FindWirelessDebugging"),L.F("Ui.Brands.SettingsWirelessDebugging",brand.Menu),false,XiaomiGuide?(Guide?)Guide.Entry:null);
        Item("2",L.T("Ui.Brands.TapTheRowAndTurnOn"),L.T("Ui.Brands.CheckTheWiFiNameAnd"),false,XiaomiGuide?(Guide?)Guide.Wireless:null);
        if(!XiaomiGuide)Item("i",L.T("Ui.Brands.CantFindThisOption"),L.T("Ui.Brands.SearchSettingsForWirelessDebuggingYou"));
        Bar(L.T("Ui.Wizard.Back"),PreparePhone,L.T("Ui.Brands.NextScanToPair"),PairQR);
    }
    FrameworkElement PairExample(Guide g,double width,bool compact=false){
        if(XiaomiGuide)return Example(g,width,compact);
        string text=g==Guide.Scan?L.T("Ui.Brands.MayAlsoBeCalledPairUsing"):g==Guide.Code?L.T("Ui.Brands.MayAlsoBeCalledPairUsing2"):L.T("Ui.Brands.UseTheIPAddressAndPort");
        return Txt(text,14,"466965");
    }
}
