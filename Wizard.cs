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
[assembly: AssemblyVersion("1.22.0.0")]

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
            string installedRoot=Installation.Root;
            L.Select(L.ReadChoice((Installation.Installed||args.Contains("--remove-confirm"))&&installedRoot!=""?installedRoot:Profile.Portable));
            using(var gate=new Mutex(false,Installation.Gate)){
                bool owner=false;
                bool removing=args.Contains("--uninstall")||args.Contains("--remove-confirm");
                try {owner=gate.WaitOne(trial||restored||args.Contains("--after-update")||args.Contains("--remove-confirm")?30000:0);}catch(AbandonedMutexException){owner=true;}
                if((trial||restored)&&(!owner||!Installation.Installed))return 1;
                if(!owner&&removing){
                    if(args.Contains("--uninstall")&&Profile.Same(Installation.Active,Installation.Self)&&WakeOther(RemoveName))return 0;
                    new AppPrompt(PromptKind.RemovalInfo,L.T("Ui.Wizard.QuitAppFromTheSystemTray")).Show(null);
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
                // A trial is still rollback-eligible. Its installer cleans on commit.
                if(!trial)LegacyClientCleanup.Run(PlatformTools.Folder);
                if(!Installation.Installed&&!ToolsDialog.EnsurePortable())return 0;
                var wizard=new Wizard();
                application.MainWindow=wizard.win;
                if(trial)wizard.finishUpgrade=delegate{
                    if(!Upgrade.Confirm(args[1]))throw new IOException(L.T("Ui.Wizard.CouldntSwitchToTheNewVersion"));
                    Upgrade.CleanupLater(args[1],args[2]);
                };
                if(restored){
                    Upgrade.CleanupLater(args[1],args[2]);
                    wizard.win.Loaded+=delegate{
                        new AppPrompt(PromptKind.UpdateFailed,L.F("Ui.Wizard.TheNewVersionFailedToInstall",DisplayVersion)).Show(wizard.win);
                    };
                }
                Bridge.UseLocalLibraries=args.Contains("--use-local-libraries");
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
            StopAllAudio();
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
    static string WindowCaption {get{return L.T("Ui.Wizard.WindowTitle")+DisplayVersion;}}
    readonly LanguageMenu homeLanguage,guideLanguage;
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
        using(var x=Bridge.Resource("wizard.xaml"))win=L.Load(x);
        homeLanguage=new LanguageMenu(win,"HomeLanguage",ChooseLanguage);
        guideLanguage=new LanguageMenu(win,"GuideLanguage",ChooseLanguage);
        win.Title=WindowCaption;
        Find<TextBlock>("VersionLabel").Text=DisplayVersion;
        win.MaxHeight=SystemParameters.WorkArea.Height;
        win.MaxWidth=SystemParameters.WorkArea.Width;
        win.MinHeight=Math.Min(win.MinHeight,win.MaxHeight);
        win.MinWidth=Math.Min(win.MinWidth,win.MaxWidth);
        body=Find<StackPanel>("Body");left=Find<StackPanel>("Left");right=Find<StackPanel>("Right");
        HomeSetup();UpdateSetup();SetupProjectionTools();
        Find<Button>("Help").Click+=delegate{Help();};
        win.Closed+=delegate{closed=true;poll.Stop();watch.Stop();qrPass=null;};
        poll.Interval=TimeSpan.FromSeconds(1.8);poll.Tick+=delegate{Refresh();};
        watch.Interval=TimeSpan.FromSeconds(1);watch.Tick+=delegate{PruneSessions();};
    }
    void ChooseLanguage(string choice){
        if(busy)return;
        try{L.Save(profileHome,choice);}
        catch(Exception ex){Note(L.T("Ui.Wizard.CouldntSaveYourLanguagePreference")+ex.Message);return;}
        ChangeLanguage(choice);
    }
    internal void ChangeLanguage(string choice){
        string oldCode=L.Code;
        L.Select(choice);win.Title=WindowCaption;
        if(updateDialog!=null&&oldCode!=L.Code){
            updateDialog.Title=L.T("Ui.UpdatePanel.AppUpdates");
            updateDialog.FontFamily=win.FontFamily;
            DrawUpdate();
        }
        homeLanguage.Refresh();guideLanguage.Refresh();
        FitHome(Find<Grid>("Home").ActualWidth);
        RepositoryLabels();UpdateTray();ShowBadge();ResetCopyButtons();
        foreach(var manager in managers.Values)manager.LanguageChanged(oldCode);
        foreach(var session in sessions.Values){
            if(session.Game!=null)session.Game.LanguageChanged();
            if(session.Frame!=null)session.Frame.Relabel();
            if(oldCode!=L.Code)RefreshProjectionTitle(session);
        }
        lastNetwork=DateTime.MinValue;
        if(page==3){
            SyncHome();RenderApps(lastApps);UpdateDetails();
        }else if(page==2){
            // Keep the user's input and the current QR challenge. Do not reconnect on translation.
            if(manualBox!=null){
                string address=manualBox.Text;
                if(homeManual)ManualHome();else Manual("");
                manualBox.Text=address;
            }else if(pairBox!=null){
                string address=pairBox.Text;
                var old=secret;secret=null;
                PairDigits(old);pairBox.Text=address;
            }else PairQR(true);
        }else if(needsTools)ShowTools();
        else if(startError!=null)StartupError(L.Relabel(oldCode,startError));
        else if(started&&page>=0)Navigate(page);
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
        Find<Button>("GuideLanguage").IsEnabled=!value;
        Find<ProgressBar>("Progress").Visibility=value?Visibility.Visible:Visibility.Hidden;
    }
    void Steps(){
        var menu=Find<StackPanel>("Steps");menu.Children.Clear();
        var names=new[]{L.T("Ui.Wizard.PhoneBrand"),L.T("Ui.Wizard.WirelessDebugging"),L.T("Ui.Wizard.ScanToPair")};
        for(int i=0;i<3;i++){
            int idx=i;
            var b=Btn("",()=>Navigate(idx));
            var sp=new StackPanel{Orientation=Orientation.Horizontal};
            var n=Txt((i+1).ToString("00"),13,i==page?"0F3837":"89C9BC",true);
            sp.Width=162;n.Width=29;sp.Children.Add(n);sp.Children.Add(Txt(names[i],L.Chinese?15:14,i==page?"0F3837":"E0F2EF",true));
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
        Find<TextBlock>("Kicker").Text=(step==0?L.T("Ui.Wizard.AndroidSetup"):brand.Name+L.T("Ui.Wizard.Setup"))+"    /    0"+(step+1)+"  —  03";
        Find<TextBlock>("Headline").Text=title;
        Find<TextBlock>("Intro").Text=desc;
        Find<TextBlock>("Intro").FontSize=15;Find<TextBlock>("Intro").FontWeight=FontWeights.Normal;Find<TextBlock>("Intro").Foreground=C("445D5C");
        Steps();Note("");Status();
    }
    void Status(){
        int n=snapshot.Phones.Count;
        Find<TextBlock>("Connection").Text=n>0?L.F("Ui.Wizard.ConnectedPhones",n):L.T("Ui.Wizard.WaitingForAPhone");
        Find<System.Windows.Shapes.Ellipse>("Led").Fill=C(n>0?"098671":"809995");
    }
    void Navigate(int n){
        if(n==0)PreparePhone();
        if(n==1)WirelessSetup();
        if(n==2)PairQR();

    }
    string startError;
    void StartupError(string message){
        startError=message;
        Layout(0,L.T("Ui.Wizard.CouldntStart"),L.T("Ui.Wizard.CheckAvailableDiskSpaceTheDebugging"));
        Find<StackPanel>("Steps").Children.Clear();
        Find<Button>("ReturnHome").Visibility=Visibility.Hidden;
        Note(message);
        right.Children.Add(Btn(L.T("Ui.Wizard.TryAgain"),Init,true));
    }
    Action finishUpgrade;
    void FinishStartup(){
        if(finishUpgrade==null)return;
        finishUpgrade();finishUpgrade=null;WatchUninstall();
    }
    async void Init(){
        if(started||busy)return;
        Lock(true);
        try{
            if(!await Task.Run(()=>PlatformTools.Ready)){
                await Task.Run(()=>Bridge.PrepareFiles());
                if(quit||closed)return;
                ShowTools();
                FinishStartup();
                return;
            }
            needsTools=false;
            await Task.Run(()=>Bridge.Prepare());
            snapshot=await Task.Run(()=>Bridge.Scan());
            startError=null;
            started=true;Find<Button>("ReturnHome").Visibility=Visibility.Visible;
            InitialPage();
            if(quit||closed)return;
            FinishStartup();
            poll.Start();
            UpdateFileDevices(snapshot);
        }catch(Exception e){
            if(finishUpgrade!=null){ExitTray();return;}
            StartupError(e.GetBaseException().Message);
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
        return ips.Length>0?L.T("Ui.Wizard.PCIP2")+string.Join(" / ",ips):L.T("Ui.Wizard.CheckYourPCsNetworkConnection");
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
        qrStatus.Text=network+"\n"+(found?L.T("Ui.Wizard.DebuggingServiceFoundReadyToScan"):L.T("Ui.Wizard.WaitingForWirelessDebugging"))+"  ·  "+seconds+L.T("Ui.Wizard.Seconds");
        var wrong=snapshot.Services.Any(s=>s.Kind=="pairing" && !s.Name.StartsWith("studio-"));
        string codeHint=L.T("Ui.Wizard.YourPhoneIsShowingASix");
        string networkHint=L.T("Ui.Wizard.NoRequestYetCheckThatBoth");
        if(wrong)Note(codeHint);
        else if(!found&&seconds<112)Note(networkHint);
        else if(Find<TextBlock>("Message").Text==networkHint||Find<TextBlock>("Message").Text==codeHint)Note("");
    }
    void PairQR(){PairQR(false);}
    void PairQR(bool keep){
        string previousName=qrName,previousPass=qrPass;
        Layout(2,L.T("Ui.Wizard.UseTheScannerInWirelessDebugging"),L.T("Ui.Wizard.TheCameraWeChatAndOtherQR"));
        var intro=Find<TextBlock>("Intro");intro.FontSize=18;intro.FontWeight=FontWeights.SemiBold;intro.Foreground=C("AD421D");
        var row=new DockPanel();
        if(keep&&previousName!=null&&previousPass!=null&&qrExpiry>DateTime.UtcNow){
            qrName=previousName;qrPass=previousPass;
        }else{qrName="studio-"+Bridge.RandomId(5);qrPass=Bridge.RandomId(10);qrExpiry=DateTime.UtcNow.AddMinutes(2);}
        var qr=new Image{Width=221,Height=221,Source=Bridge.QR(qrName,qrPass)};
        RenderOptions.SetBitmapScalingMode(qr,BitmapScalingMode.NearestNeighbor);
        var box=Box(qr,"FFFFFF",2);box.VerticalAlignment=VerticalAlignment.Center;box.Margin=new Thickness(0,0,20,0);row.Children.Add(box);
        var guide=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        guide.Children.Add(Txt(L.T("Ui.Wizard.StepSettings")+brand.Menu,15,"143936",true));
        guide.Children.Add(Txt(L.T("Ui.Wizard.StepWireless"),17,"143936",true));
        var desc=Txt(L.T("Ui.Wizard.StepScan"),18,"007160",true);desc.Margin=new Thickness(0,2,0,0);guide.Children.Add(desc);
        var scan=PairExample(Guide.Scan,300,true);scan.Margin=new Thickness(0,4,0,6);guide.Children.Add(scan);
        qrStatus=Txt("",13,"087469",true);guide.Children.Add(qrStatus);PairingState();
        var renew=Btn(L.T("Ui.Wizard.RefreshQRCode"),PairQR);renew.Padding=new Thickness(12,5,12,5);renew.MinHeight=32;renew.Margin=new Thickness(0,5,0,0);renew.HorizontalAlignment=HorizontalAlignment.Left;guide.Children.Add(renew);
        row.Children.Add(guide);body.Children.Add(Box(row));
        body.Children.Add(Txt(L.T("Ui.Wizard.ScanningLetsThisPCDebugYour"),14,"4B6463"));
        Bar(L.T("Ui.Wizard.Back"),WirelessSetup,L.T("Ui.Wizard.UsePairingCode"),PairDigits,L.T("Ui.Wizard.AlreadyPairedConnect"),()=>Manual(""));
    }
    TextBox Field(string title){
        body.Children.Add(Txt(title,14,"214A47",true));
        var box=new TextBox{MaxLength=24,Margin=new Thickness(0,6,0,12)};
        System.Windows.Automation.AutomationProperties.SetName(box,title);
        body.Children.Add(box);return box;
    }
    void PairDigits(){PairDigits(null);}
    void PairDigits(PasswordBox previous){
        Layout(2,L.T("Ui.Wizard.EnterTheSixDigitPairingCode"),L.T("Ui.Wizard.InWirelessDebuggingTapPairDevice"));
        var codeRow=PairExample(Guide.Code,358);codeRow.Margin=new Thickness(0,0,0,10);body.Children.Add(codeRow);
        pairBox=Field(L.T("Ui.Wizard.IPAddressAndPortInThe"));
        body.Children.Add(Txt(L.T("Ui.Wizard.CheckTheAddressIfItFills"),13,"536F6B"));
        var label=Txt(L.T("Ui.Wizard.SixDigitWiFiPairingCode"),14,"214A47",true);label.Margin=new Thickness(0,18,0,5);body.Children.Add(label);
        secret=previous??new PasswordBox{MaxLength=6,Height=44,FontSize=18,Padding=new Thickness(10,7,10,7),BorderBrush=C("AFC5C2")};
        System.Windows.Automation.AutomationProperties.SetName(secret,L.T("Ui.Wizard.SixDigitWiFiPairingCode"));body.Children.Add(secret);
        var hint=Txt(L.T("Ui.Wizard.EnterTheCodeOnlyOnThis"),13,"536F6B");hint.Margin=new Thickness(0,11,0,0);body.Children.Add(hint);
        Bar(L.T("Ui.Wizard.ScanToPair"),PairQR,L.T("Ui.Wizard.PairAndConnect"),()=>{
            string ep=Bridge.Endpoint(pairBox.Text);
            if(ep==null){Note(L.T("Ui.Wizard.EnterTheIPv4AddressAndPort"));return;}
            if(!Regex.IsMatch(secret.Password,@"^[0-9]{6}$")){Note(L.T("Ui.Wizard.ThePairingCodeMustBeSix"));return;}
            string code=secret.Password;secret.Clear();Pair(ep,code,false);
        },L.T("Ui.Wizard.AlreadyPairedConnect"),()=>Manual(""));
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
        Layout(2,L.T("Ui.Wizard.ConnectAPairedPhone"),L.T("Ui.Wizard.UseTheConnectionPortOnThe"));
        var wireless=PairExample(Guide.Wireless,358);wireless.Margin=new Thickness(0,0,0,12);body.Children.Add(wireless);
        manualBox=Field(L.T("Ui.Wizard.IPAddressAndPortOnThe"));
        var found=snapshot.Services.Where(s=>s.Kind=="connect"&&(preferredIP==null||s.IP==preferredIP)).Select(s=>s.Address).Distinct().ToList();
        if(found.Count==1)manualBox.Text=found[0];
        Item("i",L.T("Ui.Wizard.ThePortMayChangeEachTime"),L.T("Ui.Wizard.ExampleAddress19216818"));
        Bar(L.T("Ui.Wizard.ScanToPair"),PairQR,L.T("Ui.Home.Connect"),ConnectEntered,L.T("Ui.Wizard.UsePairingCode"),PairDigits);
        Note(msg,false);manualBox.Focus();
    }
    async void ConnectEntered(){
            string ep=Bridge.Endpoint(manualBox.Text);
            if(ep==null){Note(L.T("Ui.Wizard.EnterTheFullIPv4AddressAnd"));return;}
            Lock(true);Note(L.T("Ui.Wizard.Connecting"),false);
            try{
                var phone=await Task.Run(()=>Bridge.Join(ep));
                if(phone==null){Note(L.T("Ui.Wizard.CouldntConnectCheckPairingTheCurrent"));return;}
                await Connected(phone);
            }catch(Exception e){Note(e.GetBaseException().Message);}finally{startingMirror=null;Lock(false);}

    }
    async Task Connected(Phone p){
        snapshot=await Task.Run(()=>Bridge.Scan());
        selected=p;if(!p.Info.Blocked)Remember(p);
        if(snapshot.Phones.Any(x=>x.Id==p.Id)){Ready();if(selected!=null&&selected.Info.Blocked)return;Note(L.T("Ui.Wizard.ConnectedNextTimeYouEnableWireless"),false);}
        else Manual(L.T("Ui.Wizard.PairedKeepWirelessDebuggingOnAnd"));
    }
    async void Pair(string ep,string pass,bool qr){
        if(busy)return;
        qrName=qrPass=null;Lock(true);Note(L.T("Ui.Wizard.PairingKeepYourPhoneAwake"),false);
        bool paired=false;
        try{
            paired=await Task.Run(()=>Bridge.Pair(ep,pass));
            pass=null;
            if(!paired){
                if(qr)PairQR();else{pairBox.Clear();secret.Focus();}
                Note(L.T("Ui.Wizard.PairingFailedReopenThePairingDialog"));return;
            }
            Note(L.T("Ui.Wizard.PairedLookingForTheConnectionPort"),false);
            var phone=await Task.Run(()=>Bridge.AfterPair(ep));
            if(phone==null){if(!hasRecord)Remember(null);waitManual=true;Manual(L.T("Ui.Wizard.PairedCheckTheAddressOnThe"),ep.Split(':')[0]);return;}
            await Connected(phone);
        }catch(Exception e){
            if(paired){if(!hasRecord)Remember(null);waitManual=true;Manual(L.T("Ui.Wizard.PairedCheckTheConnectionAddress"),ep.Split(':')[0]);}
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
            CheckAudioDevices();
            if(qrName!=null){
                if(DateTime.UtcNow>=qrExpiry){PairQR();Note(L.T("Ui.Wizard.QRCodeRefreshedScanTheNew"),false);return;}
                PairingState();
                var service=updated.Services.FirstOrDefault(x=>x.Kind=="pairing" && x.Name==qrName);
                if(service!=null){Pair(service.Address,qrPass,true);return;}
            }
            FillPair();
            if(page==3 && before!=Signature(updated))SyncHome();
            if(page!=3 && !adding && homeManual && before=="" && snapshot.Phones.Count>0)Ready();
            if(page!=3 && waitManual && manualBox!=null && before=="" && snapshot.Phones.Count==1)Ready();
        }catch(Exception){if(!busy&&rev==revision)Note(L.T("Ui.Wizard.DiscoveryUnavailableCheckThatWirelessDebugging"));}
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
        string title=control?L.T("Ui.Wizard.MirrorControl"):L.T("Ui.Wizard.PhoneMirrorViewOnly");
        if(app!=null&&!Find<Button>(app.Key).IsEnabled)return;
        Lock(true);Note(L.T("Ui.Wizard.CheckingPhoneStatus"),false);
        try{
            PruneSessions();
            var existing=SessionFor(device);
            if(app!=null&&existing!=null&&!existing.Control){
                Note(L.T("Ui.Wizard.YoureInViewOnlyModeClose"));return;
            }
            if(app!=null){
                var status=await Task.Run(()=>AppLink.Probe(device,new[]{app})[0]);
                if(status!=InstallState.Installed){
                    Note(status==InstallState.Missing?L.F("Ui.Wizard.IsntInstalledOnThisPhone",app.Title):L.T("Ui.Wizard.CantCheckAppsUnlockYourPhone"));
                    RefreshApps(true);return;
                }
            }
            if(existing!=null){
                if(app!=null){
                    EndGame(existing);
                    if(!await Task.Run(()=>app.Launch(device))){
                        Note(L.F("Ui.Wizard.CouldntOpenCheckThatItsAvailable",app.Title));return;
                    }
                    if(SessionFor(device)!=existing){Note(L.T("Ui.Wizard.TheMirrorWindowClosedStartMirroring"));return;}
                    existing.App=app;
                    UpdateWindowControls();UpdateCards();
                    Note(L.F("Ui.Wizard.OpenedInTheCurrentMirrorWindow",app.Title),false);
                }else if(existing.Control!=control||Changed())
                    Note(L.T("Ui.Wizard.ThisPhoneIsAlreadyMirroredClose"));
                else Note(L.T("Ui.Wizard.SwitchedToThisPhonesMirrorWindow"),false);
                TrackMirror(existing.Client);return;
            }
            if(app!=null&&app.Key=="Novel"&&!useVirtual)foreach(var proc in Process.GetProcessesByName("scrcpy")){
                if(proc.MainWindowTitle=="番茄阅读" && snapshot.Phones.Count==1 && IsPreviousReader(proc,device)){
                    otherReader=proc;TrackMirror(proc);Note(L.T("Ui.Wizard.SwitchedToTheExistingFanqieReader"),false);return;
                }
            }
            if(await Task.Run(()=>Bridge.Shell(device,"getprop sys.boot_completed"))!="1"){Note(L.T("Ui.Wizard.PhoneNotReadyUnlockItAnd"));return;}
            bool fallback=control&&useVirtual&&device.Info.AvoidHid;
            bool actualVirtual=useVirtual&&!fallback;
            if(control&&!actualVirtual){
                device.Info.DirectAccepted=await Task.Run(()=>Bridge.Control(device));
                if(!device.Info.DirectAccepted){
                    if(fallback)Note(L.T("Ui.Wizard.VirtualInputIsUnavailableAndDirect"));
                    else MouseSettings(true);
                    return;
                }
            }
            Note(L.F("Ui.Wizard.Opening",app==null?title:app.Title),false);
            string caption=ProjectionTitle(device,title);
            int delay=VideoFor(device);
            InputTunnel input=null;
            var client=await Task.Run(()=>Bridge.Mirror(device,app,control,caption,actualVirtual,Scale,MirrorStarting,localCursor,delay,t=>input=t));
            RegisterMirror(device,client,app,control,fallback,videoDelay:delay,input:input);
            TrackMirror(client);
            if(fallback){Note(L.T("Ui.Wizard.VirtualInputUnavailableUsingDirectTouch"),false);return;}
            if(control&&actualVirtual){
                Note(L.T("Ui.Wizard.MirroringStartedCheckingTheVirtualInput"),false);
                await VerifyInput(device,localCursor,client);
                if(!(localCursor?device.Info.TouchSeen:device.Info.MouseSeen)||SessionFor(device)==null)return;
            }
            if(snapshot.Phones.Count>1){CardHint();return;}
            Note(control&&actualVirtual?ModeHint():L.F("Ui.Wizard.StartedCloseTheMirrorWindowTo",title),false);
        }catch(Exception e){Note(e.GetBaseException().Message);}finally{startingMirror=null;Lock(false);}
    }
}
