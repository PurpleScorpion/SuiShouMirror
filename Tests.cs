using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
internal partial class Wizard {
    static void Assert(bool check,string msg){if(!check)throw new Exception(msg);Console.WriteLine("PASS "+msg);}
    static string dir=AppDomain.CurrentDomain.BaseDirectory;
    static void Save(FrameworkElement el,string name){
        int w=(int)el.ActualWidth,h=(int)el.ActualHeight;
        var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bmp.Render(el);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var fs=File.Create(Path.Combine(dir,name+".png")))enc.Save(fs);
    }
    static void Logo(){
        var v=new DrawingVisual();
        using(var dc=v.RenderOpen()){
            dc.DrawRoundedRectangle(C("086E64"),null,new Rect(4,4,248,248),56,56);
            var white=new Pen(Brushes.White,13);white.StartLineCap=white.EndLineCap=PenLineCap.Round;
            dc.DrawRoundedRectangle(null,white,new Rect(43,56,163,115),13,13);
            dc.DrawLine(white,new Point(120,171),new Point(120,201));
            dc.DrawLine(white,new Point(85,201),new Point(147,201));
            dc.DrawRoundedRectangle(C("086E64"),new Pen(C("A6F9DA"),12),new Rect(154,102,63,113),10,10);
            dc.DrawLine(new Pen(C("A6F9DA"),7),new Point(176,199),new Point(194,199));
        }
        var bitmap=new RenderTargetBitmap(256,256,96,96,PixelFormats.Pbgra32);bitmap.Render(v);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bitmap));
        using(var mem=new MemoryStream()){enc.Save(mem);using(var bw=new BinaryWriter(File.Create(Path.Combine(dir,"Mirror.ico")))){
            bw.Write(new byte[]{0,0,1,0,1,0,0,0,0,0,1,0,32,0});bw.Write((int)mem.Length);bw.Write(22);bw.Write(mem.ToArray());
        }}
    }
    void Draw(string name) {
        var el=(Grid)win.Content;el.Measure(new Size(906,644));el.Arrange(new Rect(0,0,906,644));el.UpdateLayout();Save(el,name);
        var sc=Find<ScrollViewer>("Scroll");
        Console.WriteLine(name+" body="+body.ActualHeight+" visible="+sc.ViewportHeight+" scroll="+sc.ScrollableHeight);
        Assert((left.ActualWidth+right.ActualWidth)<=(el.ActualWidth-218-64),"footer "+name);
    }
    static void Spin(int ms){
        var frame=new System.Windows.Threading.DispatcherFrame();
        var t=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        t.Tick+=delegate{t.Stop();frame.Continue=false;};
        t.Start();System.Windows.Threading.Dispatcher.PushFrame(frame);
    }
    static int TrayCheck(){
        memoryPath=Path.Combine(dir,"tray-tests","profile.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(memoryPath));
        File.WriteAllText(ShortcutFile,"3,75");
        var test=new Wizard();
        var app=Application.Current;app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try{
            test.win.SourceInitialized+=delegate{test.TraySetup();};test.win.Show();Spin(180);
            Bridge.Prepare();test.snapshot=Bridge.Scan();test.Ready();test.Lock(false);
            Assert(test.tray.Visible&&test.hotId!=0,"tray + Ctrl Alt K registered");
            Assert(test.ApplyKey(1,68,true,true),"Alt D registration");
            Assert(test.ApplyKey(7,82,true,true),"Ctrl Shift Alt R changed");
            Assert(!test.ApplyKey(0,65,true,true)&&test.hotMods==7,"invalid key rejected");
            Assert(RegisterHotKey(test.ownerHandle,0x5800,0x4003,0x51),"temporary collision registered");
            Assert(!test.ApplyKey(3,0x51,true,true)&&test.hotMods==7,"conflict keeps existing key");
            UnregisterHotKey(test.ownerHandle,0x5800);
            Assert(test.ApplyKey(1,68,true,true),"Alt D re-enabled");
            var settings=new Wizard();settings.ReadKey();Assert(settings.hotMods==1&&settings.hotVk==68,"shortcut persisted");
            test.win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                var dlg=test.win.OwnedWindows.Cast<Window>().Single();
                var dh=new System.Windows.Interop.WindowInteropHelper(dlg).Handle;
                try{
                    Save((FrameworkElement)dlg.Content,"key-preview");
                    test.ToggleAll();Spin(120);
                    Assert(!IsWindowVisible(dh)&&!IsWindowVisible(test.ownerHandle),"hide settings and main");
                    test.ToggleAll();Spin(120);
                    Assert(IsWindowVisible(dh)&&IsWindowVisible(test.ownerHandle),"restore settings and main");
                }finally{dlg.Close();}
            });
            test.KeySettings();
            test.win.Close();Spin(180);
            Assert(test.inTray&&test.tray.Visible&&!test.closed&&!IsWindowVisible(test.ownerHandle),"close to tray");
            Assert(WakeOther(),"second launch wake sent");Spin(450);
            Assert(!test.inTray&&IsWindowVisible(test.ownerHandle),"second launch reopens");
            bool handled=false;
            test.ReceiveHotKey(test.ownerHandle,HotMessage,new IntPtr(test.hotId),IntPtr.Zero,ref handled);Spin(100);
            Assert(handled&&!IsWindowVisible(test.ownerHandle),"hotkey hides window");
            test.ToggleAll();Spin(100);Assert(IsWindowVisible(test.ownerHandle),"hotkey restores window");
            if(test.snapshot.Phones.Count==1){
                using(var p=Bridge.Mirror(test.snapshot.Phones[0],false,true,"随手投屏验证",true,0.5,null,true)){
                    test.mirror=p;
                    var h=p.MainWindowHandle;
                    try{
                        Spin(350);
                        test.ToggleAll();Spin(330);
                        Assert(!IsWindowVisible(h)&&!IsWindowVisible(test.ownerHandle)&&!p.HasExited,"hide both, preserve mirror process");
                        test.ToggleAll();Spin(330);
                        Assert(IsWindowVisible(h)&&IsWindowVisible(test.ownerHandle),"restore both");
                        test.win.Close();Spin(210);
                        Assert(!IsWindowVisible(test.ownerHandle)&&IsWindowVisible(h),"close launcher keeps live mirror");
                        test.ToggleAll();Spin(330);Assert(!IsWindowVisible(h),"toggle while in tray");
                        test.ToggleAll();Spin(330);Assert(!IsWindowVisible(test.ownerHandle)&&IsWindowVisible(h),"restore projection only");
                        test.ShowMain();Spin(160);
                        test.ToggleAll();Spin(240);test.CloseProjection(p);
                        Assert(p.WaitForExit(3200),"close hidden projection on exit");
                        test.ToggleAll();Spin(140);
                    }finally{
                        if(!p.HasExited){ShowWindowAsync(h,8);Spin(160);p.Refresh();p.CloseMainWindow();p.WaitForExit(3500);}
                        test.mirror=null;
                    }
                    Assert(p.HasExited&&IsWindowVisible(test.ownerHandle),"mirror closed independently");
                }
            }
            test.ApplyKey(1,68,false,true);Assert(test.hotId==0&&!test.configured,"disabled hotkey");
            return 0;
        } finally {
            test.quit=true;test.win.Close();Spin(180);
            Assert(test.closed&&test.hotId==0,"tray disposed");
        }
    }

    static Button PanelButton(DependencyObject root,string title){
        var b=root as Button;
        if(b!=null && b.Content as string==title)return b;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var result=PanelButton(VisualTreeHelper.GetChild(root,i),title);
            if(result!=null)return result;
        }
        return null;
    }
    void Press(string label){
        var b=PanelButton(Find<Border>("AdvancedBody"),label);
        Assert(b!=null&&b.IsEnabled,"advanced "+label);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));win.UpdateLayout();
    }
    static void BrandTests(Wizard w){
        Assert(BrandGuide.All.Length==9,"brand entries");
        var grid=(System.Windows.Controls.Primitives.UniformGrid)w.body.Children[0];
        var blocked=grid.Children.Cast<Button>().Single(b=>(string)b.Tag=="huawei");
        Assert(!blocked.IsEnabled && (string)blocked.ToolTip=="暂不支持" && ToolTipService.GetShowOnDisabled(blocked),"Huawei disabled with hover tooltip");
        w.SelectBrand(BrandGuide.ById("huawei"));Assert(w.brand.Id=="android","unsupported guide cannot open");
        foreach(var g in BrandGuide.All.Where(i=>i.Id!="huawei")){
            var options=(System.Windows.Controls.Primitives.UniformGrid)w.body.Children[0];
            var target=options.Children.Cast<Button>().First(b=>(string)b.Tag==g.Id);
            target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(w.brand==g&&w.body.Children.Count==3&&g.Menu!=""&&g.Number!="","guide "+g.Id);
            w.WirelessSetup();Assert(w.page==1&&w.Find<TextBlock>("Kicker").Text.StartsWith(g.Name),"path "+g.Id);
            if(g.Id=="xiaomi"||g.Id=="samsung")w.Draw("wireless-"+g.Id);
            w.Navigate(0);
        }
        var h=DeviceInfo.Parse("SSM_BEGIN\nHUAWEI\nHUAWEI\n13\n33\nPhone\nrw\nSSM_END");
        Assert(h.Blocked&&h.BlockReason.Contains("华为"),"block detected Huawei");
        Assert(new DeviceInfo{Brand="HONOR",Maker="HUAWEI",Api=31}.GuideId=="honor","Honor remains independent");
        Assert(new DeviceInfo{Api=29}.Blocked&&!new DeviceInfo{Api=30}.Blocked,"Android 11 boundary");
        Assert(new DeviceInfo{Hid="restricted"}.AvoidHid&&new DeviceInfo{Hid="missing"}.AvoidHid,"unavailable UHID fallback");
        Assert(!DeviceInfo.Parse("permission denied").AvoidHid&&DeviceInfo.Parse("SSM_BEGIN\npartial").Api==0,"unknown is not incompatible");
        Assert(BrandGuide.Match("OnePlus","OPPO")=="oppo"&&BrandGuide.Match("iQOO","vivo")=="vivo"&&BrandGuide.Match("Redmi","Xiaomi")=="xiaomi","brand aliases");
        Assert(!DeviceInfo.MatchesInput("add device 1:\nname: \"SSM Touch\"\nadd device 2:\nname: \"screen\"\nINPUT_PROP_DIRECT",true),"ignore other touchscreens");
        Assert(DeviceInfo.MatchesInput("name: \"SSM Touch\"\nINPUT_PROP_DIRECT",true)&&DeviceInfo.MatchesInput("name: \"scrcpy\"\nREL_X REL_Y",false),"registered inputs");
        var other=new Wizard();other.snapshot.Phones.Add(new Phone{Id="192.0.2.7:31110",Name="Example",Info=h});other.Ready();
        Assert(!other.Find<FrameworkElement>("Modes").IsEnabled&&!other.hasRecord,"no controls on unsupported brand");
    }
    static int Tests(string[] args){
        try{
            var app=new Application();if(args.Contains("tray"))return TrayCheck();Logo();
            memoryPath=Path.Combine(dir,"test-"+Guid.NewGuid().ToString("N")+".txt");
            var w=new Wizard();w.Lock(false);w.InitialPage();w.Draw("noPhones");Assert(w.page==3&&w.selected==null&&!w.hasRecord,"unpaired welcome");
            Assert(w.useVirtual&&w.localCursor,"fresh install uses local virtual mouse");
            w.StartAdding();Assert(w.page==0,"explicit onboarding");
            Assert(Bridge.Endpoint(" 192.168.12.20：30501 ")=="192.168.12.20:30501","valid address");
            foreach(string s in new[]{"100.1.2.3:0","1.2.3.4:66322","abc","1.2.3.401:2","192.168.1.1:35 & x",""})Assert(Bridge.Endpoint(s)==null,"invalid address");
            string svc="adb-EXAMPLE-a\t_adb-tls-connect._tcp\t192.168.1.2:43022\nadb-EXAMPLE-a\t_adb-tls-pairing._tcp\t192.168.1.2:32777\n";
            var sample=Bridge.Parse("adb-EXAMPLE-a._adb-tls-connect._tcp device model:Xiaomi_14_Pro transport_id:2\nadb-test._adb-tls-connect._tcp offline\n",svc);
            Assert(sample.Phones.Count==1 && Bridge.Address(sample.Phones[0],sample)=="192.168.1.2:43022","mdns online device mapping");
            BrandTests(w);
            sample.Phones[0].Info=DeviceInfo.Parse("SSM_BEGIN\nXiaomi\nXiaomi\n17\n37\nXiaomi 14 Pro\nrw\nSSM_END");
            Assert(sample.Phones[0].Transport=="2"&&sample.Phones[0].Info.Hid=="rw","transport and capabilities");
            w.PreparePhone();w.Draw("phone");
            ((Button)w.right.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(w.page==1&&w.Find<TextBlock>("Headline").Text=="打开无线调试","wireless step");
            w.Draw("boot");((Button)w.right.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(w.page==2&&w.qrName!=null,"pairing step");w.Draw("qr");
            var prev=w.qrName;w.PairQR();Assert(w.qrName!=prev,"per-session QR name");
            w.snapshot=sample;w.PairDigits();w.Draw("pair");
            Assert(w.pairBox.Text=="192.168.1.2:32777","separate pairing port");
            w.secret.Password="123";((Button)w.right.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(w.Find<TextBlock>("Message").Text.Contains("6"),"bad PIN rejected");
            w.Manual("");w.Draw("manual");Assert(w.manualBox.Text=="192.168.1.2:43022","manual connection port");
            w.Ready();w.Draw("ready");
            Assert(w.win.Title=="随手投屏 "+DisplayVersion&&w.Find<TextBlock>("VersionLabel").Text==DisplayVersion,"version in title and header");
            Assert(w.Find<TextBlock>("RepositoryAddress").Text==ProjectAddress&&ProjectAddress=="github.com/PurpleScorpion/SuiShouMirror","public repository link");
            Assert(w.Find<TextBlock>("Capability").Text=="虚拟输入接口可用","separate runtime verification");
            var minView=(Grid)w.win.Content;
            w.Find<Button>("Boss").Content="老板键   Ctrl+Alt+Shift+F11";
            minView.Measure(new Size(730,466));minView.Arrange(new Rect(0,0,730,466));minView.UpdateLayout();Save(minView,"smallHeader");
            Assert(w.page==3 && w.hasRecord && w.selected!=null,"remember authorized phone");
            w.Find<Button>("HomeAction").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(w.detailDevice==w.selected&&!w.Find<Grid>("Home").IsEnabled,"details open on device");
            Assert((string)w.Find<Button>("CopyPhone").Tag=="192.168.1.2:43022","copy connection address not pairing address");
            w.Find<Button>("Boss").Content="老板键设置";
            w.selected.Info.TouchSeen=true;w.selected.Info.ScreenSeen=true;w.UpdateDetails();w.UpdateCapabilityLabel();
            Assert(w.Find<TextBlock>("CheckInput").Text=="已识别虚拟触屏","detail input registered");
            w.DetailAddress("Pc","192.0.2.42","");w.Draw("connection16");
            w.snapshot=Bridge.Parse("adb-OTHER-x._adb-tls-connect._tcp device model:Other\n",svc);
            w.SyncHome();w.UpdateDetails();
            Assert(!w.Find<Button>("CopyPhone").IsEnabled && w.Find<TextBlock>("DetailModel").Text=="Xiaomi 14 Pro","offline detail stays on original phone");
            w.snapshot=sample;w.SyncHome();w.UpdateDetails();
            Assert(w.Find<Button>("CopyPhone").IsEnabled,"restored connection updates details");
            w.DetailAddress("Pc","192.0.2.42\n198.51.100.7","");
            w.DetailAddress("Phone","192.0.2.125:43210","");
            w.Find<TextBlock>("DetailModel").Text="Xiaomi 14 Pro Performance Edition";
            var small=(Grid)w.win.Content;small.Measure(new Size(730,466));small.Arrange(new Rect(0,0,730,466));small.UpdateLayout();Save(small,"connection-small16");
            w.Find<Button>("DetailClose").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(w.detailDevice==null&&w.Find<Grid>("Home").IsEnabled,"dismiss restores home");
            w.snapshot=sample;w.SyncHome();
            var offline=new Wizard();offline.Lock(false);offline.InitialPage();offline.Draw("offline");
            Assert(offline.page==3 && offline.hasRecord && offline.lastModel=="Xiaomi 14 Pro" && !offline.Find<FrameworkElement>("Modes").IsEnabled,"offline reopen");
            Assert(!File.ReadAllText(memoryPath).Contains("192.168.")&&!File.ReadAllText(memoryPath).Contains("EXAMPLE"),"no plaintext IP or identifier");
            Assert(offline.ReconnectCandidate(Bridge.Parse("",svc))=="192.168.1.2:43022","known service reconnect");
            Assert(offline.ReconnectCandidate(Bridge.Parse("",svc.Replace("EXAMPLE","UNKNOWN")))==null,"ignore unknown targets");
            offline.snapshot=sample;offline.SyncHome();Assert(offline.selected!=null && offline.Find<FrameworkElement>("Modes").IsEnabled,"back online");
            offline.StartAdding();offline.WirelessSetup();((Button)offline.right.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(offline.page==2 && offline.qrName!=null,"pair new while old phone online");
            offline.Ready();offline.snapshot=new Snapshot();offline.SyncHome();Assert(offline.page==3&&offline.selected==null,"disconnect stays on home");
            offline.ManualHome();offline.Draw("manualHome");offline.Ready();
            var revisit=new Wizard();revisit.snapshot=sample;revisit.Lock(false);revisit.InitialPage();
            Assert(revisit.page==3&&revisit.selected!=null&&revisit.Find<Grid>("Setup").Visibility==Visibility.Collapsed,"direct connected startup");
            revisit.snapshot=Bridge.Parse("adb-OTHER-x._adb-tls-connect._tcp device model:Other\nadb-EXAMPLE-a._adb-tls-connect._tcp device model:Xiaomi_14_Pro\n",svc);
            revisit.SyncHome();Assert(revisit.selected.Name=="Xiaomi 14 Pro"&&revisit.Find<Button>("Pick").Visibility==Visibility.Visible,"selection retained");
            revisit.Draw("multi");
            revisit.ChooseMode(true);revisit.Draw("virtual");
            revisit.Find<Button>("MouseOptions").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            revisit.Draw("advancedLocal");
            Assert(revisit.AdvancedOpen&&!revisit.Find<Grid>("Home").IsEnabled,"advanced layer active");
            revisit.Press("普通点击");revisit.Draw("advancedDirect");
            var compact=(Grid)revisit.win.Content;compact.Measure(new Size(730,466));compact.Arrange(new Rect(0,0,730,466));compact.UpdateLayout();Save(compact,"compact17");
            revisit.Press("取消");
            Assert(!revisit.AdvancedOpen&&revisit.useVirtual,"cancel leaves local mode");
            revisit.MouseSettings();revisit.Draw("advancedLocal");revisit.Press("普通点击");revisit.Press("保存设置");
            Assert(!new Wizard().useVirtual,"explicit direct mode persisted");
            revisit.MouseSettings(true);revisit.Draw("deniedDirect");
            revisit.Press("兼容模式 · DPI");revisit.Draw("advancedDpi");
            revisit.Press("保存设置");Assert(revisit.useVirtual&&!revisit.localCursor,"compat mode saves");
            revisit.MouseSettings();revisit.Draw("advancedDpi");revisit.Press("虚拟鼠标 · 推荐");revisit.Press("保存设置");
            Assert(new Wizard().useVirtual && new Wizard().localCursor, "local mode persisted");
            var localInfo=Bridge.MirrorInfo(revisit.selected,false,true,"test",true,0.5,true);
            Assert(localInfo.EnvironmentVariables["SSM_LOCAL_TOUCH"]=="0"&&localInfo.EnvironmentVariables["SDL_MOUSE_RELATIVE_SPEED_SCALE"]==null,"local pointer native speed");
            revisit.localCursor=false;revisit.ChooseMode(true);Assert(!new Wizard().localCursor,"compat mode persisted");
            File.WriteAllLines(MouseFile,new[]{"virtual","1600","400"});
            var migrated=new Wizard();Assert(migrated.localCursor&&migrated.useVirtual&&migrated.Scale==0.25,"upgrade preserves DPI");
            var info=Bridge.MirrorInfo(revisit.selected,true,true,"test",true,0.5);
            Assert(info.Arguments.Contains("--mouse=uhid")&&info.Arguments.Contains("--keyboard=uhid")&&info.EnvironmentVariables["SDL_MOUSE_RELATIVE_SPEED_SCALE"]=="0.5"&&info.EnvironmentVariables["SDL_MOUSE_INTEGER_MODE"]=="1","relative input half speed and residual");
            Assert(Bridge.MirrorInfo(revisit.selected,false,true,"test",true,0.25).EnvironmentVariables["SDL_MOUSE_RELATIVE_SPEED_SCALE"]=="0.25","custom ratio");
            Assert(Bridge.MirrorInfo(revisit.selected,false,true,"test",false,0.3).Arguments.Contains("--mouse=sdk"),"direct mode unchanged");
            Assert(Bridge.MirrorInfo(revisit.selected,false,false,"test",true,0.3).Arguments.Contains("--no-control"),"read-only unchanged");
            Assert(ValidDpi(1600,400)&&!ValidDpi(0,500)&&!ValidDpi(800,5000),"DPI validation");
            File.Delete(MouseFile);File.Delete(memoryPath);
            foreach(Guide g in Enum.GetValues(typeof(Guide))){
                var d=new Border{Background=Wizard.C("FCFDFC"),Child=w.Detail(g)};
                d.Measure(new Size(560,900));d.Arrange(new Rect(0,0,560,d.DesiredSize.Height));d.UpdateLayout();
                Save(d,"detail"+g);Assert(d.ActualHeight<730,"detail "+g);
            }
            if(!args.Contains("live"))return 0;
            Bridge.Prepare();Console.WriteLine("PASS component extraction and ADB");
            var snap=Bridge.Scan();
            Console.WriteLine("Wi-Fi online "+snap.Phones.Count);
            if(snap.Phones.Count==1){
              var p=snap.Phones.First();Console.WriteLine("Model "+p.Name);
              Assert(Bridge.Run("-s "+p.Id+" get-state")=="device","live ADB connection");
              Assert(p.Info.Api>0&&p.Info.Brand!=""&&p.Info.Hid!="unknown","live brand, version and UHID");
              Console.WriteLine(p.Info.SystemLabel+" "+p.Info.Status);
              if(p.Info.Blocked){Console.WriteLine(p.Info.BlockReason);return 0;}
              Assert(Bridge.Scan().Phones.Any(other=>other.Id==p.Id&&other.Info==p.Info),"cache per transport");
              var liveAddress=Bridge.Address(p,snap);
              if(liveAddress!=null)Assert(Bridge.Endpoint(liveAddress)==liveAddress,"service address");
              else{
                  var noAddress=new Wizard();noAddress.snapshot=snap;noAddress.Ready();noAddress.ShowDetails(p);
                  Assert(!noAddress.Find<Button>("CopyPhone").IsEnabled&&noAddress.Find<FrameworkElement>("Modes").IsEnabled,"online without discovery keeps mirroring available");
                  noAddress.DismissDetails();
              }
              Assert(Bridge.Shell(p,"pm path com.dragon.read").Contains("package:"),"reader installed");
              if(args.Contains("live")){
                var fresh=new Wizard();
                Assert(fresh.useVirtual&&fresh.localCursor,"live default settings");
                using(var proc=Bridge.Mirror(p,false,true,"随手投屏验证",fresh.useVirtual,fresh.Scale,null,fresh.localCursor)){
                    try{Assert(!proc.HasExited&&proc.MainWindowHandle!=IntPtr.Zero,"real virtual mouse mirror window");Thread.Sleep(500);Assert(DeviceInfo.Verify(p,true),"virtual input detected in phone");}
                    finally{if(!proc.HasExited){proc.CloseMainWindow();proc.WaitForExit(5000);}}
                }
              }
            }
            return 0;
        }catch(Exception e){Console.WriteLine(e.ToString());return 1;}
    }
}
