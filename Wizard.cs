using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Runtime.InteropServices;
[assembly: AssemblyTitle("随手投屏")]
[assembly: AssemblyDescription("Android 无线投屏与应用快捷启动")]
[assembly: AssemblyVersion("1.19.0.0")]

internal partial class Wizard {
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr w,int cmd);
    [STAThread] public static int Main(string[] args) {
        AppDomain.CurrentDomain.AssemblyResolve+=(sender,e)=>{
            if(new AssemblyName(e.Name).Name!="QRCoder")return null;
            using(var s=Bridge.Resource("qr.dll"))using(var b=new MemoryStream()){s.CopyTo(b);return Assembly.Load(b.ToArray());}
        };
        bool trial=args.Length==3&&args[0]=="--finish-upgrade";
#if !TEST
        bool restored=args.Length==3&&args[0]=="--upgrade-failed";
#endif
        try{
#if TEST
            AppContext.SetSwitch("Switch.System.Windows.Media.ShouldRenderEvenWhenNoDisplayDevicesAreAvailable",true);
            AppContext.SetSwitch("Switch.System.Windows.Media.ShouldNotRenderInNonInteractiveWindowStation",false);
            try{return Tests(args);}catch(Exception e){Console.Error.WriteLine(e);return 1;}finally{Bridge.Server.Dispose();}
#else
            using(var gate=new Mutex(false,Installation.Gate)){
                bool owner=false;
                bool removing=args.Contains("--uninstall")||args.Contains("--remove-confirm");
                try {owner=gate.WaitOne(trial||restored||args.Contains("--after-update")||args.Contains("--remove-confirm")?30000:0);}catch(AbandonedMutexException){owner=true;}
                if((trial||restored)&&(!owner||!Installation.Installed))return 1;
                if(!owner&&removing){
                    if(args.Contains("--uninstall")&&Profile.Same(Installation.Active,Installation.Self)&&WakeOther(RemoveName))return 0;
                    new AppPrompt(PromptKind.RemovalInfo,"请先从托盘退出正在运行的随手投屏，再从控制面板重试。").Show(null);
                    return 1;
                }
                if(!owner){if(WakeOther())return 0;
                    foreach(var other in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName))
                        if(other.MainWindowTitle==WindowCaption||other.MainWindowTitle=="随手投屏"){FocusWindow(other);return 0;}
                    new AppPrompt(PromptKind.InUse,"").Show(null);return 0;
                }
                var application=Profile.CreateApp();
                if(removing){
                    application.ShutdownMode=ShutdownMode.OnExplicitShutdown;
                    bool worker=args.Contains("--remove-confirm");
                    try{
                        return RunRemoval(gate,delegate{
                            if(worker)return FinishRemoval();
                            QueueRemoval(null);
                            return null;
                        });
                    }finally{if(worker)ReleaseWorker();}
                }
                if(Installation.Installed&&args.Contains("--after-update"))
                    Installation.Promote(Installation.Self,MirrorRelease.Number(DisplayVersion));
                profileHome=Installation.Installed?Installation.Here:Profile.Portable;
                memoryPath=Path.Combine(Profile.Resolve(profileHome),"last-phone.txt");
                var wizard=new Wizard();
                if(trial)wizard.finishUpgrade=delegate{
                    if(!Upgrade.Confirm(args[1]))throw new IOException("安装切换失败。");
                    Upgrade.CleanupLater(args[1],args[2]);
                };
                if(restored){
                    Upgrade.CleanupLater(args[1],args[2]);
                    wizard.win.Loaded+=delegate{
                        new AppPrompt(PromptKind.UpdateFailed,"新版安装或启动未完成，已恢复 "+DisplayVersion+"。请检查磁盘空间和安装目录权限后再试。").Show(wizard.win);
                    };
                }
                wizard.showPairing=args.Contains("--pair");
                wizard.win.SourceInitialized+=delegate{wizard.TraySetup();};wizard.win.ContentRendered+=delegate{wizard.Init();wizard.OnUpdateStartup();};
                try{wizard.RunWindow(application);}finally{gate.ReleaseMutex();}
                GC.KeepAlive(gate);
            }
            return 0;
#endif
        }catch(Exception e){if(!trial)new AppPrompt(PromptKind.Error,e.GetBaseException().Message).Show(null);return 1;}
    }
    void RunWindow(Application application){
        // Closing the launcher only hides it. The loop ends on real tray exit.
        try{application.Run(win);}
        finally{
            try{
                // Let scrcpy finish its last commands while the private server is alive.
                var clock=Stopwatch.StartNew();
                foreach(var p in sessions.Values.Select(s=>s.Client).Concat(new[]{startingMirror})){
                    if(p==null||clock.ElapsedMilliseconds>=1000)continue;
                    try{p.WaitForExit(Math.Max(0,1000-(int)clock.ElapsedMilliseconds));}
                    catch(InvalidOperationException){}
                }
            }finally{
                updateLife.Cancel();
                Bridge.Server.Dispose();
                if(downloadTask!=null)try{
                    if(downloadTask.Wait(2000)&&update!=null)update.DiscardSetup();
                }catch(AggregateException){}
            }
        }
    }
    static void FocusWindow(Process proc){var h=proc.MainWindowHandle;if(IsIconic(h))ShowWindow(h,9);SetForegroundWindow(h);}
    static readonly string DisplayVersion="v"+typeof(Wizard).Assembly.GetName().Version.ToString(3);
    static readonly string WindowCaption="随手投屏 "+DisplayVersion;
    Window win;
    StackPanel body,left,right;
    T Find<T>(string name) where T:FrameworkElement {return (T)win.FindName(name);}
    DispatcherTimer poll=new DispatcherTimer();
    Snapshot snapshot=new Snapshot();
    bool busy,scanning,closed,started;
    int page=-1,revision;
    string qrName,qrPass,lastAuto="";
    DateTime qrExpiry;
    TextBox pairBox,manualBox;
    PasswordBox secret;
    TextBlock qrStatus;
    Phone selected;
    bool showPairing=false;
    DispatcherTimer watch=new DispatcherTimer();
    Wizard(){
        using(var x=Bridge.Resource("wizard.xaml"))win=(Window)XamlReader.Load(x);
        win.Title=WindowCaption;
        Find<TextBlock>("VersionLabel").Text=DisplayVersion;
        win.MaxHeight=SystemParameters.WorkArea.Height;
        win.MaxWidth=SystemParameters.WorkArea.Width;
        win.MinHeight=Math.Min(win.MinHeight,win.MaxHeight);
        win.MinWidth=Math.Min(win.MinWidth,win.MaxWidth);
        body=Find<StackPanel>("Body");left=Find<StackPanel>("Left");right=Find<StackPanel>("Right");
        HomeSetup();UpdateSetup();
        Find<Button>("Help").Click+=delegate{Help();};
        win.Closed+=delegate{closed=true;poll.Stop();watch.Stop();qrPass=null;};
        poll.Interval=TimeSpan.FromSeconds(1.8);poll.Tick+=delegate{Refresh();};
        watch.Interval=TimeSpan.FromSeconds(1);watch.Tick+=delegate{PruneSessions();};
    }
    static SolidColorBrush C(string color){var b=(SolidColorBrush)new BrushConverter().ConvertFromString("#"+color);b.Freeze();return b;}
    static TextBlock Txt(string text,double size=14,string color="274646",bool bold=false){
        return new TextBlock{Text=text,FontSize=size,LineHeight=Math.Ceiling(size*1.55),Foreground=C(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center};
    }
    static Button Btn(string text,Action fn,bool primary=false){
        var b=new Button{Content=text,Foreground=C(primary?"FFFFFF":"12665D"),Background=C(primary?"08796B":"EAF3F0")};
        if(fn!=null)b.Click+=delegate{fn();};return b;
    }
    static Border Box(UIElement child,string bg="F0F6F4",int pad=14){
        return new Border{Background=C(bg),CornerRadius=new CornerRadius(10),Padding=new Thickness(pad),Child=child,Margin=new Thickness(0,0,0,10)};
    }
    void Item(string n,string title,string detail,bool accent=false,Guide? example=null){
        var grid=new DockPanel();
        var number=Txt(n,14,accent?"924816":"006E5F",true);number.HorizontalAlignment=HorizontalAlignment.Center;
        var label=Box(number,accent?"FFE8C9":"D6EFE8",0);
        label.Width=32;label.Height=32;label.Margin=new Thickness(0,0,13,0);label.VerticalAlignment=VerticalAlignment.Top;
        grid.Children.Add(label);
        var text=new StackPanel();
        text.Children.Add(Txt(title,16,"143936",true));
        var info=Txt(detail,14,"465F60");info.Margin=new Thickness(0,4,0,0);
        text.Children.Add(info);if(example.HasValue)text.Children.Add(Example(example.Value,310));grid.Children.Add(text);
        body.Children.Add(Box(grid,accent?"FFF6E9":"F0F6F4",10));
    }
    void Bar(string prev,Action back,string next,Action forward,string alt=null,Action other=null){
        if(back!=null)left.Children.Add(Btn(prev,back));
        if(other!=null){var b=Btn(alt,other);b.Margin=new Thickness(0,0,10,0);right.Children.Add(b);}
        if(forward!=null){var b=Btn(next,forward,true);b.IsDefault=true;right.Children.Add(b);}
    }
    void Note(string msg,bool error=true){
        var t=Find<TextBlock>(page==3?"HomeMessage":"Message");t.Text=msg;t.Foreground=C(error?"A24A19":"18695D");
    }
    void Lock(bool value){
        busy=value;Find<Grid>("Home").IsEnabled=!value&&detailDevice==null&&!AdvancedOpen;
        Find<ProgressBar>("HomeProgress").Visibility=value?Visibility.Visible:Visibility.Hidden;
        Find<Button>("ReturnHome").IsEnabled=!value;
        body.IsEnabled=left.IsEnabled=right.IsEnabled=!value;
        Find<StackPanel>("Steps").IsEnabled=!value;
        Find<Button>("Help").IsEnabled=!value;
        Find<ProgressBar>("Progress").Visibility=value?Visibility.Visible:Visibility.Hidden;
    }
    void Steps(){
        var menu=Find<StackPanel>("Steps");menu.Children.Clear();
        var names=new[]{"选择品牌","无线调试","扫码配对"};
        for(int i=0;i<3;i++){
            int idx=i;
            var b=Btn("",()=>Navigate(idx));
            var sp=new StackPanel{Orientation=Orientation.Horizontal};
            var n=Txt((i+1).ToString("00"),13,i==page?"0F3837":"89C9BC",true);
            n.Width=34;sp.Children.Add(n);sp.Children.Add(Txt(names[i],15,i==page?"0F3837":"E0F2EF",true));
            b.Content=sp;b.Background=i==page?C("A4EBD9"):Brushes.Transparent;
            b.Height=50;b.Margin=new Thickness(0,3,0,3);b.Padding=new Thickness(5);
            menu.Children.Add(b);
        }
    }
    void Layout(int step,string title,string desc){
        revision++;page=step;GuideFrame();
        if(secret!=null)secret.Clear();
        qrName=qrPass=null;pairBox=manualBox=null;secret=null;lastAuto="";
        body.Children.Clear();left.Children.Clear();right.Children.Clear();
        Find<ScrollViewer>("Scroll").ScrollToTop();
        Find<TextBlock>("Kicker").Text=(step==0?"安卓手机连接向导":brand.Name+"  ·  连接向导")+"    /    0"+(step+1)+"  —  03";
        Find<TextBlock>("Headline").Text=title;
        Find<TextBlock>("Intro").Text=desc;
        Find<TextBlock>("Intro").FontSize=15;Find<TextBlock>("Intro").FontWeight=FontWeights.Normal;Find<TextBlock>("Intro").Foreground=C("445D5C");
        Steps();Note("");Status();
    }
    void Status(){
        int n=snapshot.Phones.Count;
        Find<TextBlock>("Connection").Text=n>0?"已连接 "+n+" 台手机":"等待手机连接";
        Find<System.Windows.Shapes.Ellipse>("Led").Fill=C(n>0?"098671":"809995");
    }
    void Navigate(int n){
        if(n==0)PreparePhone();
        if(n==1)WirelessSetup();
        if(n==2)PairQR();

    }
    Action finishUpgrade;
    async void Init(){
        if(started||busy)return;
        Lock(true);
        try{
            await Task.Run(()=>Bridge.Prepare());
            snapshot=await Task.Run(()=>Bridge.Scan());
            started=true;Find<Button>("ReturnHome").Visibility=Visibility.Visible;
            InitialPage();
            if(finishUpgrade!=null){
                if(quit||closed)return;
                finishUpgrade();finishUpgrade=null;WatchUninstall();
            }
            poll.Start();
            UpdateFileDevices(snapshot);
        }catch(Exception e){
            if(finishUpgrade!=null){ExitTray();return;}
            Layout(0,"暂时无法启动","正在检查组件");Find<StackPanel>("Steps").Children.Clear();Find<Button>("ReturnHome").Visibility=Visibility.Hidden;
            Find<TextBlock>("Intro").Text="请检查本机磁盘空间、调试服务和程序文件，再重试。";
            Note(e.GetBaseException().Message);right.Children.Clear();right.Children.Add(Btn("重新检查",Init,true));
        }finally{startingMirror=null;Lock(false);}
    }
    static string[] LocalIps(){
        try {
            var ips=System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n=>n.OperationalStatus==System.Net.NetworkInformation.OperationalStatus.Up &&
                    (n.NetworkInterfaceType==System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211||
                    n.NetworkInterfaceType==System.Net.NetworkInformation.NetworkInterfaceType.Ethernet))
                .OrderByDescending(n=>n.NetworkInterfaceType==System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211)
                .Where(n=>n.GetIPProperties().GatewayAddresses.Count>0)
                .SelectMany(n=>n.GetIPProperties().UnicastAddresses)
                .Where(a=>a.Address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork)
                .Select(a=>a.Address.ToString()).Distinct().Take(2).ToArray();
            return ips;
        }catch{}
        return new string[0];
    }
    static string LocalAddress(){
        var ips=LocalIps();
        return ips.Length>0?"电脑 IP  "+string.Join(" / ",ips):"请确认电脑已联网";
    }
    string network="";
    DateTime lastNetwork;
    void PairingState(){
        if(qrStatus==null||qrName==null)return;
        if(DateTime.UtcNow>lastNetwork.AddSeconds(6)){
            network=LocalAddress();lastNetwork=DateTime.UtcNow;
        }
        var seconds=Math.Max(0,(int)Math.Ceiling((qrExpiry-DateTime.UtcNow).TotalSeconds));
        bool found=snapshot.Services.Any(s=>s.Kind=="connect");
        qrStatus.Text=network+"\n"+(found?"已发现调试服务，等待扫码":"尚未发现无线调试服务")+"  ·  "+seconds+" 秒";
        var wrong=snapshot.Services.Any(s=>s.Kind=="pairing" && !s.Name.StartsWith("studio-"));
        if(wrong)Note("检测到手机打开了六位码配对，请点右下角「用配对码」，或改用无线调试中的扫码器。");
        else if(!found && seconds<112)Note("还没收到请求。请确认手机与电脑连接同一 Wi-Fi 并已开启无线调试，或改用配对码。");
        else if(Find<TextBlock>("Message").Text.StartsWith("还没收到") || Find<TextBlock>("Message").Text.StartsWith("检测到手机"))Note("");
    }
    void PairQR(){
        Layout(2,"请用手机「无线调试」里的扫码器","请勿使用相机、微信或系统扫一扫");
        var intro=Find<TextBlock>("Intro");intro.FontSize=18;intro.FontWeight=FontWeights.SemiBold;intro.Foreground=C("AD421D");
        var row=new DockPanel();
        qrName="studio-"+Bridge.RandomId(5);qrPass=Bridge.RandomId(10);qrExpiry=DateTime.UtcNow.AddMinutes(2);
        var qr=new Image{Width=221,Height=221,Source=Bridge.QR(qrName,qrPass)};
        RenderOptions.SetBitmapScalingMode(qr,BitmapScalingMode.NearestNeighbor);
        var box=Box(qr,"FFFFFF",2);box.VerticalAlignment=VerticalAlignment.Center;box.Margin=new Thickness(0,0,20,0);row.Children.Add(box);
        var guide=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        guide.Children.Add(Txt("①  设置 → "+brand.Menu,15,"143936",true));
        guide.Children.Add(Txt("②  打开「无线调试」",17,"143936",true));
        var desc=Txt("③  点「扫描二维码配对设备」",18,"007160",true);desc.Margin=new Thickness(0,2,0,0);guide.Children.Add(desc);
        var scan=PairExample(Guide.Scan,300,true);scan.Margin=new Thickness(0,4,0,6);guide.Children.Add(scan);
        qrStatus=Txt("",13,"087469",true);guide.Children.Add(qrStatus);PairingState();
        var renew=Btn("刷新二维码",PairQR);renew.Padding=new Thickness(12,5,12,5);renew.MinHeight=32;renew.Margin=new Thickness(0,5,0,0);renew.HorizontalAlignment=HorizontalAlignment.Left;guide.Children.Add(renew);
        row.Children.Add(guide);body.Children.Add(Box(row));
        body.Children.Add(Txt("扫码将授权本机调试手机，请勿分享此码。没有扫码入口？点「用配对码」。",14,"4B6463"));
        Bar("上一步",WirelessSetup,"用配对码",PairDigits,"已配对，手动连接",()=>Manual(""));
    }
    TextBox Field(string title){
        body.Children.Add(Txt(title,14,"214A47",true));
        var box=new TextBox{MaxLength=24,Margin=new Thickness(0,6,0,12)};
        System.Windows.Automation.AutomationProperties.SetName(box,title);
        body.Children.Add(box);return box;
    }
    void PairDigits(){
        Layout(2,"输入六位配对码","在手机「无线调试」中点「输入配对码配对设备」，保持弹窗打开。");
        var codeRow=PairExample(Guide.Code,358);codeRow.Margin=new Thickness(0,0,0,10);body.Children.Add(codeRow);
        pairBox=Field("配对弹窗里的 IP 地址和端口");
        body.Children.Add(Txt("电脑会尝试自动填写。请核对弹窗中的地址，例如 192.168.1.8:37123。",13,"536F6B"));
        var label=Txt("六位 Wi-Fi 配对码",14,"214A47",true);label.Margin=new Thickness(0,18,0,5);body.Children.Add(label);
        secret=new PasswordBox{MaxLength=6,Height=44,FontSize=18,Padding=new Thickness(10,7,10,7),BorderBrush=C("AFC5C2")};
        System.Windows.Automation.AutomationProperties.SetName(secret,"六位 Wi-Fi 配对码");body.Children.Add(secret);
        var hint=Txt("仅在本机输入。配对代表你允许这台电脑调试手机，配对码不会保存。",13,"536F6B");hint.Margin=new Thickness(0,11,0,0);body.Children.Add(hint);
        Bar("扫码配对",PairQR,"配对并连接",()=>{
            string ep=Bridge.Endpoint(pairBox.Text);
            if(ep==null){Note("请填写配对弹窗中的 IPv4 地址和端口，用冒号分隔。");return;}
            if(!Regex.IsMatch(secret.Password,@"^[0-9]{6}$")){Note("配对码应为 6 位数字。");return;}
            string code=secret.Password;secret.Clear();Pair(ep,code,false);
        },"已配对，手动连接",()=>Manual(""));
        FillPair();secret.Focus();
    }
    void FillPair(){
        if(pairBox==null)return;
        var found=snapshot.Services.Where(s=>s.Kind=="pairing" && !s.Name.StartsWith("studio-")).Select(s=>s.Address).Distinct().ToList();
        if(found.Count==1 && (pairBox.Text==lastAuto||pairBox.Text=="")&&!pairBox.IsKeyboardFocused){
            pairBox.Text=lastAuto=found[0];
        }
    }
    void Manual(string msg,string preferredIP=null){
        Layout(2,"连接已配对的手机","打开手机「无线调试」主页面，使用页面上的连接端口。配对弹窗的临时端口仅用于配对。");
        var wireless=PairExample(Guide.Wireless,358);wireless.Margin=new Thickness(0,0,0,12);body.Children.Add(wireless);
        manualBox=Field("无线调试主页面的 IP 地址和端口");
        var found=snapshot.Services.Where(s=>s.Kind=="connect"&&(preferredIP==null||s.IP==preferredIP)).Select(s=>s.Address).Distinct().ToList();
        if(found.Count==1)manualBox.Text=found[0];
        Item("i","每次重新开启，端口可能变化","示例 192.168.1.8:43210。请以手机当前显示为准。如果手机的「已配对设备」中没有这台电脑，请先扫码或使用配对码。");
        Bar("扫码配对",PairQR,"连接手机",ConnectEntered,"用配对码",PairDigits);
        Note(msg,false);manualBox.Focus();
    }
    async void ConnectEntered(){
            string ep=Bridge.Endpoint(manualBox.Text);
            if(ep==null){Note("请填写完整的 IPv4 地址和端口，例如 192.168.1.8:43210。");return;}
            Lock(true);Note("正在连接…",false);
            try{
                var phone=await Task.Run(()=>Bridge.Join(ep));
                if(phone==null){Note("未连上。请确认手机已与本机配对，检查当前端口、Wi-Fi 和设备隔离设置。");return;}
                await Connected(phone);
            }catch(Exception e){Note(e.GetBaseException().Message);}finally{startingMirror=null;Lock(false);}

    }
    async Task Connected(Phone p){
        snapshot=await Task.Run(()=>Bridge.Scan());
        selected=p;if(!p.Info.Blocked)Remember(p);
        if(snapshot.Phones.Any(x=>x.Id==p.Id)){Ready();if(selected!=null&&selected.Info.Blocked)return;Note("已连接。下次打开无线调试后，电脑会自动查找这部手机。",false);}
        else Manual("配对完成。请确认无线调试已开启，填写当前连接端口。");
    }
    async void Pair(string ep,string pass,bool qr){
        if(busy)return;
        qrName=qrPass=null;Lock(true);Note("正在配对，请保持手机亮屏…",false);
        bool paired=false;
        try{
            paired=await Task.Run(()=>Bridge.Pair(ep,pass));
            pass=null;
            if(!paired){
                if(qr)PairQR();else{pairBox.Clear();secret.Focus();}
                Note("配对失败。请重新打开手机配对弹窗，或刷新二维码后重试。");return;
            }
            Note("已配对，正在查找连接端口…",false);
            var phone=await Task.Run(()=>Bridge.AfterPair(ep));
            if(phone==null){if(!hasRecord)Remember(null);waitManual=true;Manual("配对已成功，请在无线调试主页面核对连接地址。",ep.Split(':')[0]);return;}
            await Connected(phone);
        }catch(Exception e){
            if(paired){if(!hasRecord)Remember(null);waitManual=true;Manual("配对已完成，请核对连接地址。",ep.Split(':')[0]);}
            else {if(qr)PairQR();Note(e.GetBaseException().Message);}
        }finally{pass=null;Lock(false);}
    }
    async void Refresh(){
        if(busy||scanning||closed||((concealed||inTray)&&!TransferPolling))return;
        scanning=true;
        int rev=revision;
        try{
            var updated=await Task.Run(()=>Bridge.Scan());
            if(busy||closed||rev!=revision)return;
            var before=Signature(snapshot);
            var address=ReconnectCandidate(updated);
            if(address!=null){
                nextTry=DateTime.UtcNow.AddSeconds(18);
                await Task.Run(()=>Bridge.Join(address));
                if(busy||closed||rev!=revision)return;
                updated=await Task.Run(()=>Bridge.Scan());
                if(busy||closed||rev!=revision)return;
            }
            snapshot=updated;UpdateFileDevices(snapshot);Status();UpdateDetails();
            if(qrName!=null){
                if(DateTime.UtcNow>=qrExpiry){PairQR();Note("二维码已自动刷新，请扫描新码。",false);return;}
                PairingState();
                var service=updated.Services.FirstOrDefault(x=>x.Kind=="pairing" && x.Name==qrName);
                if(service!=null){Pair(service.Address,qrPass,true);return;}
            }
            FillPair();
            if(page==3 && before!=Signature(updated))SyncHome();
            if(page!=3 && !adding && homeManual && before=="" && snapshot.Phones.Count>0)Ready();
            if(page!=3 && waitManual && manualBox!=null && before=="" && snapshot.Phones.Count==1)Ready();
        }catch(Exception){if(!busy&&rev==revision)Note("自动查找暂时不可用。请确认调试服务已开启，或使用手动连接。");}
        finally{scanning=false;}
    }
    bool IsPreviousReader(Process proc,Phone device){
        try{
            string old=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","FanqieMirror");
            string source=Path.Combine(old,"Reader.cs");
            if(!proc.MainModule.FileName.StartsWith(old+"\\",StringComparison.OrdinalIgnoreCase)||!File.Exists(source))return false;
            var sn=Regex.Match(device.Id,@"^adb-([A-Za-z0-9]+)-");
            return sn.Success && File.ReadAllText(source).Contains("const string Serial=\""+sn.Groups[1].Value+"\"");
        }catch{return false;}
    }
    async void Open(AppLink app,bool control){
        if(selected==null||busy)return;
        if(selected.Info.Blocked){Note(selected.Info.BlockReason);return;}
        var device=selected;
        string title=control?"手机投屏":"手机投屏（仅看画面）";
        if(app!=null&&!Find<Button>(app.Key).IsEnabled)return;
        Lock(true);Note("正在确认手机状态…",false);
        try{
            PruneSessions();
            var existing=SessionFor(device);
            if(app!=null&&existing!=null&&!existing.Control){
                Note("当前是「仅看画面」。请先关闭这台手机的投屏窗口，再点击应用。");return;
            }
            if(app!=null){
                var status=await Task.Run(()=>AppLink.Probe(device,new[]{app})[0]);
                if(status!=InstallState.Installed){
                    Note(status==InstallState.Missing?"当前手机未安装"+app.Title+"。":"无法确认应用状态，请解锁手机后重新检测。");
                    RefreshApps(true);return;
                }
            }
            if(existing!=null){
                if(app!=null){
                    EndGame(existing);
                    if(!await Task.Run(()=>app.Launch(device))){
                        Note("未能打开"+app.Title+"，请在手机上确认应用是否可用。");return;
                    }
                    if(SessionFor(device)!=existing){Note("投屏窗口已关闭，请重新投屏。");return;}
                    existing.App=app;
                    UpdateWindowControls();UpdateCards();
                    Note("已在当前投屏窗口打开"+app.Title+"。",false);
                }else if(existing.Control!=control||Changed())
                    Note("这台手机已在投屏。要更换模式，请先关闭它的投屏窗口，其他手机不受影响。");
                else Note("已切换到这台手机的投屏窗口。",false);
                TrackMirror(existing.Client);return;
            }
            if(app!=null&&app.Key=="Novel"&&!useVirtual)foreach(var proc in Process.GetProcessesByName("scrcpy")){
                if(proc.MainWindowTitle=="番茄阅读" && snapshot.Phones.Count==1 && IsPreviousReader(proc,device)){
                    otherReader=proc;TrackMirror(proc);Note("已切换到原有的番茄阅读窗口。",false);return;
                }
            }
            if(await Task.Run(()=>Bridge.Shell(device,"getprop sys.boot_completed"))!="1"){Note("手机还未就绪，请解锁后检查无线调试。");return;}
            bool fallback=control&&useVirtual&&device.Info.AvoidHid;
            bool actualVirtual=useVirtual&&!fallback;
            if(control&&!actualVirtual){
                device.Info.DirectAccepted=await Task.Run(()=>Bridge.Control(device));
                if(!device.Info.DirectAccepted){
                    if(fallback)Note("虚拟输入不可用，手机也未允许普通点击。可选择「仅看画面」，或到「高级设置」查看说明。");
                    else MouseSettings(true);
                    return;
                }
            }
            Note("正在打开"+(app==null?title:app.Title)+"…",false);
            string caption=ProjectionTitle(device,title);
            var client=await Task.Run(()=>Bridge.Mirror(device,app,control,caption,actualVirtual,Scale,MirrorStarting,localCursor));
            RegisterMirror(device,client,app,control,fallback);
            TrackMirror(client);
            if(fallback){Note("虚拟输入不可用，本次投屏已改用普通点击。已保存的偏好不变。",false);return;}
            if(control&&actualVirtual){
                Note("已启动投屏，正在确认虚拟输入设备…",false);
                await VerifyInput(device,localCursor,client);
                if(!(localCursor?device.Info.TouchSeen:device.Info.MouseSeen)||SessionFor(device)==null)return;
            }
            if(snapshot.Phones.Count>1){CardHint();return;}
            Note(control&&actualVirtual?ModeHint():"已启动"+title+"。关闭投屏窗口即可结束本次显示。",false);
        }catch(Exception e){Note(e.GetBaseException().Message);}finally{startingMirror=null;Lock(false);}
    }
}
