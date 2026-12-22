using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Threading.Tasks;

internal partial class Wizard {
    static string profileHome=Profile.Portable;
    static string memoryPath=Path.Combine(profileHome,"last-phone.txt");
    string lastKey="",lastModel="";
    bool hasRecord,homeManual,waitManual,adding;
    DateTime nextTry=DateTime.MinValue;
    static string Fingerprint(string id){
        if(string.IsNullOrEmpty(id))return "";
        string name=id.Split('.')[0];
        if(!name.StartsWith("adb-"))return "";
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(name))).Replace("-","");
    }
    static string Model(Phone p){
        var label=(p.Display??p.Name??"").Split(new[]{"     ·     "},StringSplitOptions.None)[0].Trim();
        return string.IsNullOrEmpty(label)?"Android 手机":label;
    }
    void ReadLast(){
        try {
            var lines=File.ReadAllLines(memoryPath);
            if(lines.Length==2 && lines[0].Length<=64 && lines[1].Length<=100){
                lastKey=lines[0];lastModel=lines[1];hasRecord=true;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void Remember(Phone p){
        var key=p==null?"":Fingerprint(p.Id);
        var label=p==null?"":Model(p).Replace("\r"," ").Replace("\n"," ");
        if(hasRecord&&lastKey==key&&lastModel==label)return;
        lastModel=label;lastKey=key;hasRecord=true;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(memoryPath));
            File.WriteAllLines(memoryPath,new[]{key,label},Encoding.UTF8);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    Action<string> openRepository=url=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    void SetupRepository(string platform,string url){
        var button=Find<Button>(platform+"Link");
        button.ToolTip="打开 "+platform+" 开源仓库\n"+url;
        System.Windows.Automation.AutomationProperties.SetName(button,"打开 "+platform+" 开源仓库");
        button.Click+=delegate{
            try{openRepository(url);}
            catch(System.ComponentModel.Win32Exception){Note("无法打开浏览器，请访问 "+url);}
            catch(InvalidOperationException){Note("无法打开浏览器，请访问 "+url);}
        };
    }
    static void SetupButtonFocus(Window window){
        // Logical focus can survive a round trip to scrcpy. Only navigation keys opt in to a visible ring.
        var resources=window.Resources;
        var outline=C("047364");
        Action<Brush> setRing=brush=>{
            if(resources["KeyboardOutline"]!=brush)resources["KeyboardOutline"]=brush;
        };
        setRing(Brushes.Transparent);
        window.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key==Key.Tab||e.Key==Key.Left||e.Key==Key.Right||e.Key==Key.Up||e.Key==Key.Down)
                setRing(outline);
        };
        window.PreviewMouseDown+=delegate{setRing(Brushes.Transparent);};
        window.PreviewTouchDown+=delegate{setRing(Brushes.Transparent);};
        window.Deactivated+=delegate{setRing(Brushes.Transparent);};
    }
    void HomeSetup(){
        SetupButtonFocus(win);
        Find<Grid>("Home").SizeChanged+=delegate(object sender,SizeChangedEventArgs e){
            // Keep the action labels legible when the header has little space.
            bool compact=e.NewSize.Width<850;
            foreach(string name in new[]{"GameIcon","HelpIcon","FilesIcon"})
                Find<FrameworkElement>(name).Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        };
        SetupRepository("GitHub",MirrorRelease.GitHubRepo);
        SetupRepository("Gitee",MirrorRelease.GiteeRepo);
        SetupRepository("CNB",MirrorRelease.CNBRepo);
        ReadLast();MouseSetup();SetupDetails();
        Find<Button>("GameButton").Click+=delegate{EditGames();};
        Find<Button>("FilesButton").Click+=delegate{OpenFiles();};
        Find<Button>("HomeHelp").Click+=delegate{Help();};
        Find<Button>("AddPhone").Click+=delegate{StartAdding();};
        Find<Button>("ReturnHome").Click+=delegate{Ready();};
        Find<System.Windows.Controls.Primitives.ToggleButton>("ScreenPower").Click+=delegate{SwitchScreen();};
        Find<Button>("PinButton").Click+=delegate{TogglePin();};
        SetupApps();
        Find<Button>("Cast").Click+=delegate{Open(null,true);};
        Find<Button>("Watch").Click+=delegate{Open(null,false);};
        SetupCards();
        Find<Button>("HomeAction").Click+=delegate{
            if(selected!=null){
                ShowDetails(selected);
            }else if(!hasRecord){StartAdding();}
            else ManualHome();
        };
        Find<Button>("KnownManual").Click+=delegate{ManualHome();};
    }
    Phone detailDevice;
    readonly System.Windows.Threading.DispatcherTimer copyReset=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1.6)};
    void SetupDetails(){
        Find<Button>("DetailClose").Click+=delegate{DismissDetails();};
        Find<Border>("DetailShade").MouseLeftButtonDown+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs e){
            e.Handled=true;DismissDetails();
        };
        win.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){
            if(detailDevice!=null && e.Key==System.Windows.Input.Key.Escape){e.Handled=true;DismissDetails();}
        };
        foreach(string id in new[]{"Phone","Pc"}){
            var btn=Find<Button>("Copy"+id);
            btn.Click+=delegate{
                var value=btn.Tag as string;
                if(string.IsNullOrEmpty(value))return;
                ResetCopyButtons();
                try{Clipboard.SetText(value);btn.Content="已复制";}
                catch(System.Runtime.InteropServices.ExternalException){btn.Content="请重试";}
                copyReset.Start();
            };
        }
        copyReset.Tick+=delegate{ResetCopyButtons();};
        win.Closed+=delegate{copyReset.Stop();};
    }
    void ResetCopyButtons(){
        copyReset.Stop();
        Find<Button>("CopyPhone").Content=Find<Button>("CopyPc").Content="复制";
    }
    void ShowDetails(Phone device){
        detailDevice=device;
        Find<Grid>("Home").IsEnabled=false;
        Find<Grid>("DetailLayer").Visibility=Visibility.Visible;
        Find<ScrollViewer>("DetailScroll").ScrollToTop();
        UpdateDetails();
        Find<Button>("DetailClose").Focus();
    }
    void DismissDetails(){
        if(detailDevice==null)return;
        detailDevice=null;ResetCopyButtons();
        Find<Grid>("DetailLayer").Visibility=Visibility.Collapsed;
        Find<Grid>("Home").IsEnabled=!busy;
        if(snapshot.Phones.Count==1)Find<Button>("HomeAction").Focus();
    }
    void DetailAddress(string id,string value,string missing){
        var label=Find<TextBlock>("Detail"+id);
        var copy=Find<Button>("Copy"+id);
        if(!object.Equals(copy.Tag,value))copy.Content="复制";
        bool available=!string.IsNullOrWhiteSpace(value);
        label.Text=available?value:missing;
        label.FontSize=available?18:14;
        label.Foreground=C(available?"122E30":"59716E");
        copy.IsEnabled=available;
        copy.Tag=value;
    }
    void UpdateDetails(){
        if(detailDevice==null)return;
        var live=snapshot.Phones.FirstOrDefault(p=>p.Id==detailDevice.Id);
        if(live!=null)detailDevice=live;
        ReportDetails(live);
        var model=Find<TextBlock>("DetailModel");
        model.Text=Model(detailDevice);model.ToolTip=model.Text;
        var state=Find<TextBlock>("DetailStatus");
        state.Text=live!=null?"无线调试已连接":"连接已断开";
        state.Foreground=C(live!=null?"B8F9DC":"FFE2A6");
        Find<System.Windows.Shapes.Ellipse>("DetailDot").Fill=C(live!=null?"81F4BF":"FFC572");
        DetailAddress("Phone",live==null?null:Bridge.Address(live,snapshot),live==null?"手机已离线":"暂未获取地址");
        var ips=LocalIps();
        DetailAddress("Pc",ips.Length==0?null:string.Join(Environment.NewLine,ips),"暂未获取地址");
    }

    void StartAdding(){
        brand=BrandGuide.ById("android");adding=true;homeManual=false;waitManual=false;PreparePhone();
    }
    void ManualHome(){
        homeManual=true;waitManual=false;adding=false;
        Layout(2,"手动连接已配对的手机","打开手机「无线调试」主页，输入当前的 IP 地址和端口。");
        Find<Border>("GuideBar").Visibility=Visibility.Collapsed;
        Grid.SetColumn(Find<Grid>("GuideContent"),0);Grid.SetColumnSpan(Find<Grid>("GuideContent"),2);
        Find<Grid>("GuideContent").MaxWidth=680;
        Find<TextBlock>("Kicker").Text="随手投屏    /    我的设备";
        var wireless=Txt("请填写手机当前显示的连接地址，端口可能会随重连而改变。",14);wireless.Margin=new Thickness(0,0,0,12);body.Children.Add(wireless);
        manualBox=Field("手机当前的 IP 地址和端口");
        var addresses=snapshot.Services.Where(s=>s.Kind=="connect").ToList();
        var known=addresses.FirstOrDefault(s=>lastKey!=""&&Fingerprint(s.Name)==lastKey);
        if(known!=null)manualBox.Text=known.Address;
        else if(addresses.Count==1)manualBox.Text=addresses[0].Address;
        Item("i","找不到本机授权？","若这台电脑已从手机的已配对设备中移除，请返回首页，点「配对新手机」重新授权。");
        Bar("返回首页",Ready,"连接手机",()=>ConnectEntered());
        manualBox.Focus();
    }
    void SetPane(string pane){
        foreach(string name in new[]{"Home","Setup","Splash"})Find<Grid>(name).Visibility=name==pane?Visibility.Visible:Visibility.Collapsed;
    }
    void GuideFrame(){
        SetPane("Setup");
        Find<Border>("GuideBar").Visibility=Visibility.Visible;
        Grid.SetColumn(Find<Grid>("GuideContent"),1);Grid.SetColumnSpan(Find<Grid>("GuideContent"),1);
        Find<Grid>("GuideContent").MaxWidth=double.PositiveInfinity;
    }
    void Ready(){
        bool entering=page!=3;
        if(secret!=null)secret.Clear();
        qrName=qrPass=null;pairBox=manualBox=null;secret=null;lastAuto="";
        if(entering){body.Children.Clear();left.Children.Clear();right.Children.Clear();Find<ScrollViewer>("HomeScroll").ScrollToTop();}
        revision++;page=3;adding=false;homeManual=false;waitManual=false;
        SetPane("Home");
        SyncHome();
    }
    void SyncHome(){
        var all=snapshot.Phones;
        var current=selected;
        selected=all.FirstOrDefault(p=>current!=null&&p.Id==current.Id)
            ??all.FirstOrDefault(p=>!p.Info.Blocked&&lastKey!=""&&Fingerprint(p.Id)==lastKey)
            ??all.FirstOrDefault(p=>!p.Info.Blocked)
            ??all.FirstOrDefault();
        bool online=selected!=null;
        ModeBar();UpdateCapabilityLabel();
        if(online&&!selected.Info.Blocked)Remember(selected);
        bool waiting=hasRecord&&!online;
        Find<TextBlock>("LiveText").Text=online?"已配对  ·  已连接":waiting?"等待手机上线":"还没有连接手机";
        Find<TextBlock>("LiveText").Foreground=C(waiting?"FFE2A6":"B2FADB");
        Find<System.Windows.Shapes.Ellipse>("LiveDot").Fill=C(waiting?"FFC572":"8BF2C0");
        Find<TextBlock>("Model").Text=online?Model(selected):waiting?(lastModel==""?"已配对的手机":lastModel):"连接你的手机";
        Find<TextBlock>("Model").ToolTip=Find<TextBlock>("Model").Text;
        string ep=online?Bridge.Address(selected,snapshot):null;
        Find<TextBlock>("Details").Text=online?selected.Info.SystemLabel+(ep==null?"":"    ·    "+ep.Split(':')[0]):
            waiting?"请连接同一 Wi-Fi 并打开无线调试，正在自动查找…":"已配对设备将自动连接，首次使用请先配对。";
        Find<Button>("HomeAction").Content=online?"连接详情   ›":waiting?"手动连接   ›":"开始配对   ›";
        Find<Button>("KnownManual").Visibility=(!hasRecord&&!online)?Visibility.Visible:Visibility.Collapsed;
        UpdateCards();
        Find<FrameworkElement>("SuccessStamp").Visibility=online?Visibility.Visible:Visibility.Collapsed;
        Find<Grid>("Art").Opacity=online?1:.78;
        Find<FrameworkElement>("Modes").IsEnabled=online&&!selected.Info.Blocked;
        Find<Button>("FilesButton").IsEnabled=online&&!selected.Info.Blocked;
        RefreshApps();
        if(online&&selected.Info.Blocked){Note(selected.Info.BlockReason);return;}
        if(all.Count>1){CardHint();return;}
        Note(online?ModeHint():waiting?"若手机已取消对本机的授权，请点「配对新手机」重新配对。":"如果手机已向本机授权，也可以手动输入连接地址。",false);
    }
    static string Signature(Snapshot s){
        return string.Join("|",s.Phones.Select(x=>x.Id+"#"+x.Transport+"#"+x.Info.SystemLabel+"#"+x.Info.Status+"="+x.Display+"@"+Bridge.Address(x,s)).OrderBy(x=>x));
    }
    string ReconnectCandidate(Snapshot s){
        if(page!=3||s.Phones.Count>0||string.IsNullOrEmpty(lastKey)||DateTime.UtcNow<nextTry)return null;
        var service=s.Services.FirstOrDefault(a=>a.Kind=="connect" && Fingerprint(a.Name)==lastKey);
        if(service==null)return null;
        return service.Address;
    }
    void InitialPage(){
        if(showPairing){adding=true;PairQR();}
        else Ready();
    }
}
