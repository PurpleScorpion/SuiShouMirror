using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Interop;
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
    // Two independent instances of the very same adb.exe. Do not use a phone.
    static int AdbExitCheck(){
        Bridge.Bin=Path.Combine(dir,"adb-exit-test");
        memoryPath=Path.Combine(Bridge.Bin,"profile.txt");
        Directory.CreateDirectory(Bridge.Bin);
        File.WriteAllText(ShortcutFile,"off");
        Environment.SetEnvironmentVariable("ADB_MDNS_AUTO_CONNECT","0");
        ImportTestTools();Bridge.Prepare();
        string adb=Path.Combine(Bridge.Bin,"adb.exe");
        using(var other=new AdbSession()){
            other.Start();
            var check=other.Bind(new ProcessStartInfo(adb,"server-status"){
                WorkingDirectory=Bridge.Bin,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardOutput=true,RedirectStandardError=true});
            string foreign=check.EnvironmentVariables["ADB_SERVER_SOCKET"];
            Environment.SetEnvironmentVariable("ADB_SERVER_SOCKET",foreign);
            Environment.SetEnvironmentVariable("ANDROID_ADB_SERVER_PORT","5037");
            var phone=new Phone{Id="test-adb-isolation"};
            var mirror=Bridge.MirrorInfo(phone,null,true,"Test",true,1);
            string mine=mirror.EnvironmentVariables["ADB_SERVER_SOCKET"];
            Assert(mine!=foreign&&mine.StartsWith("tcp:127.0.0.1:")&&!mine.EndsWith(":5037"),"private ADB listener distinct from peer");
            Assert(mirror.EnvironmentVariables["ANDROID_ADB_SERVER_PORT"]==null&&
                Bridge.MirrorInfo(phone,null,false,"Test",false,1).EnvironmentVariables["ADB_SERVER_SOCKET"]==mine,"control and view-only modes use own server");
            Assert(Bridge.Run("server-status").Contains("executable_absolute_path")&&
                !Bridge.Run("mdns services").StartsWith("ERROR"),"real ADB client and wireless discovery");
            int peerId=other.ServerId;
            var wizard=new Wizard();
            wizard.win.WindowStartupLocation=WindowStartupLocation.Manual;
            wizard.win.Left=-12000;wizard.win.Top=-12000;wizard.win.ShowActivated=false;
            wizard.win.SourceInitialized+=delegate{wizard.TraySetup();};
            using(var owned=Process.GetProcessById(Bridge.Server.ServerId)){
                wizard.win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                    wizard.win.Close();
                    wizard.win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                        Assert(wizard.inTray&&!owned.HasExited&&!wizard.win.IsVisible,"close to tray keeps ADB");
                        wizard.trayMenu.Items[wizard.trayMenu.Items.Count-1].PerformClick();
                    });
                });
                wizard.RunWindow(Application.Current);
                Assert(wizard.quit&&wizard.closed&&owned.HasExited,"tray exit stops owned ADB");
            }
            using(var peer=Process.Start(check)){
                Assert(peer.WaitForExit(4000)&&peer.ExitCode==0&&other.ServerId==peerId&&
                    peer.StandardOutput.ReadToEnd().Contains("executable_absolute_path"),"same-binary peer ADB still responds after exit");
            }
            bool denied=false;
            try{Bridge.Run("devices");}catch(IOException){denied=true;}
            Assert(denied,"late requests cannot restart ADB after exit");
        }
        return 0;
    }
    static int TrayCheck(bool live){
        memoryPath=Path.Combine(dir,"tray-tests","profile.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(memoryPath));
        File.WriteAllText(ShortcutFile,"3,75");
        var test=new Wizard();
        Func<uint,uint,bool,bool> apply=(mods,vk,enabled)=>test.SaveShortcuts(new Shortcut(mods,vk,enabled),test.immersiveKey)==null;
        var app=Application.Current;app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try{
            test.win.SourceInitialized+=delegate{test.TraySetup();};test.win.Show();Spin(180);
            if(live){Bridge.Prepare();test.snapshot=Bridge.Scan();}
            test.Ready();test.Lock(false);
            Assert(test.tray.Visible&&test.hotId!=0,"tray + Ctrl Alt K registered");
            Assert(apply(1,68,true),"Alt D registration");
            Assert(apply(7,82,true),"Ctrl Shift Alt R changed");
            Assert(apply(0,0x76,true),"single F7 boss key");
            Assert(!apply(0,0x7A,true),"boss cannot reuse the immersive shortcut");
            Assert(apply(7,82,true),"restore combination before collision test");
            Assert(!apply(0,0x77,true)&&test.hideKey.Mods==7,"reserved F8 rejected");
            Assert(RegisterHotKey(test.ownerHandle,0x5800,0x4003,0x51),"temporary collision registered");
            Assert(!apply(3,0x51,true)&&test.hideKey.Mods==7,"conflict keeps existing key");
            UnregisterHotKey(test.ownerHandle,0x5800);
            Assert(apply(1,68,true),"Alt D re-enabled");
            var settings=new Wizard();settings.ReadKey();Assert(settings.hideKey.Text=="Alt+D","shortcut persisted");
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
                using(var p=Bridge.Mirror(test.snapshot.Phones[0],null,true,"随手投屏验证",true,0.5,null,true)){
                    test.RegisterMirror(test.selected,p,null,true,false);
                    var h=FrameHandle(test.SessionFor(test.selected));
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
                        test.sessions.Clear();test.watch.Stop();
                    }
                    Assert(p.HasExited&&IsWindowVisible(test.ownerHandle),"mirror closed independently");
                }
            }
            apply(1,68,false);Assert(test.hotId==0&&!test.hideKey.Enabled,"disabled hotkey");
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
    static void ClickCard(Wizard w,int index,string action="Choose"){
        var row=w.Find<System.Windows.Controls.Primitives.UniformGrid>("PhoneCards");
        var card=(FrameworkElement)row.Children[index];
        ((Button)card.FindName(action)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static void OpenTest(Wizard w,string name){
        w.Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for(int i=0;i<200&&w.busy;i++)Spin(50);
        Assert(!w.busy,"launch finished "+name);
    }
    // Isolated ADB and projection doubles, with real independent Windows processes.
    static void WaitApps(Wizard w){
        for(int i=0;i<160&&w.checkingApps;i++)Spin(50);
        Assert(!w.checkingApps,"background app check complete");
    }
    static void TileFocusTests(Wizard w){
        w.RenderApps(Enumerable.Repeat(InstallState.Installed,AppLink.All.Length).ToArray());
        var fruit=w.Find<Button>("Fruit");
        foreach(var key in new[]{"Fruit","Douyin","Novel","Bili","Genshin","Cast","Watch","DetachTask","SoundButton","VersionButton","GameButton","HomeHelp","AddPhone","HomeAction","PinButton","MouseOptions"}){
            var tile=w.Find<Button>(key);
            Assert(tile.Focusable&&tile.IsTabStop&&tile.FocusVisualStyle==null,"keyboard accessible without default dotted outline "+key);
        }
        var home=w.Find<Grid>("Home");
        var outline=(Border)fruit.Template.FindName("KeyboardRing",fruit);
        var face=(Border)fruit.Template.FindName("Tile",fruit);
        using(var source=new HwndSource(new HwndSourceParameters("TileFocusTests"){WindowStyle=0,Width=1,Height=1})){
            var tab=new KeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,Key.Tab){RoutedEvent=Keyboard.PreviewKeyDownEvent};
            home.RaiseEvent(tab);
            FocusManager.SetFocusedElement(w.win,fruit);
            w.Draw("keyboard-focus");
            Assert(fruit.IsFocused&&outline.BorderBrush!=null&&outline.BorderBrush!=Brushes.Transparent,"Tab displays keyboard outline");
            home.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});
            w.Draw("after-pointer");
            Assert(fruit.IsFocused&&(outline.BorderBrush==null||outline.BorderBrush==Brushes.Transparent),"blank click clears outline without moving focus");
            Assert(((SolidColorBrush)face.BorderBrush).Color==C("D9E6E3").Color,"idle border restored");
            var version=w.Find<Button>("VersionButton");
            var ring=(Border)version.Template.FindName("KeyboardRing",version);
            var size=version.RenderSize;
            FocusManager.SetFocusedElement(w.win,version);
            home.RaiseEvent(tab);
            w.win.UpdateLayout();
            Assert(version.IsFocused&&ring.BorderBrush==w.win.Resources["KeyboardOutline"]&&ring.BorderBrush!=Brushes.Transparent,"Tab marks version without reflow");
            home.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});
            w.Draw("version-pointer");
            Assert(version.IsFocused&&ring.BorderBrush==Brushes.Transparent&&version.RenderSize==size,"version focus cleared without changing layout");
            FocusManager.SetFocusedElement(w.win,null);
        }
    }
    static void AppTests(Wizard w){
        var list=AppLink.All;
        var state=AppLink.Parse("SSM_BEGIN\npackage:com.dragon.read\nSSM_OK\nSSM_BEGIN\npackage:com.ss.android.ugc.aweme.lite\nSSM_OK\nSSM_BEGIN\nSecurityException\nSSM_OK\nSSM_BEGIN\npackage:tv.danmaku.bili\n",list);
        Assert(state[0]==InstallState.Installed&&state[1]==InstallState.Missing&&state[2]==InstallState.Unknown&&state[3]==InstallState.Unknown,"exact matches only, do not mistake failed checks for missing");
        Assert(AppLink.Parse("ERROR offline",list).All(x=>x==InstallState.Unknown),"offline is unknown");
        Assert(w.Find<System.Windows.Controls.Primitives.UniformGrid>("Modes").Children.Count==2,"two primary modes");
        Assert(w.Find<System.Windows.Controls.Primitives.UniformGrid>("AppRow").Children.Count==5,"five shortcuts");
        Assert(!w.Find<Button>("Novel").IsEnabled&&!w.Find<Button>("RetryApps").IsEnabled,"unavailable offline");
        foreach(var link in list){
            var options=Bridge.MirrorInfo(new Phone{Id="192.0.2.2:12345"},link,true,"title",true,1,true);
            Assert(options.Arguments.Contains("--start-app="+link.Package)&&options.Arguments.Contains("--serial=192.0.2.2:12345"),"launch "+link.Title);
        }
    }
    // Check the same per-window key sequence and stdout feedback as the bundled client.
    static bool mockAlt,mockShift,dropScreenReply;
    static void MockScreen(ref MSG message,ref bool handled){
        int msg=message.message;
        var key=message.wParam;
        if(msg==0x8001){dropScreenReply=true;handled=true;return;}
        if(msg==0x100||msg==0x101){
            bool down=msg==0x100;
            if(key.ToInt32()==18)mockAlt=down;
            if(key.ToInt32()==16)mockShift=down;
            if(key.ToInt32()==79&&down&&mockAlt){
                if(dropScreenReply){dropScreenReply=false;return;}
                Console.WriteLine("[server] INFO: Device display turned "+(mockShift?"on":"off"));
                Console.Out.Flush();
            }
            handled=true;
        }
    }
    static void WaitScreen(Wizard w,bool off){
        var toggle=w.Find<System.Windows.Controls.Primitives.ToggleButton>("ScreenPower");
        for(int i=0;i<60&&(!toggle.IsEnabled||toggle.IsChecked!=off);i++)Spin(30);
        Assert(toggle.IsEnabled&&toggle.IsChecked==off,off?"screen off acknowledged":"screen on acknowledged");
    }
    static int MultiCheck(){
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        string sandbox=Path.Combine(dir,"devices-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sandbox);
        Bridge.Bin=sandbox;memoryPath=Path.Combine(sandbox,"last-phone.txt");
        foreach(string exe in new[]{"adb.exe","scrcpy.exe"})
            File.Copy(typeof(Wizard).Assembly.Location,Path.Combine(sandbox,exe));
        var w=new Wizard();w.Lock(false);
        var phones=w.snapshot.Phones;
        string[] names={"Xiaomi 14 Pro","Samsung Galaxy S24","vivo X200"};
        for(int i=0;i<3;i++)phones.Add(new Phone{Id="192.168.1."+(21+i)+":40123",Name=names[i],
            Info=new DeviceInfo{Brand=names[i].Split(' ')[0],Api=35,Release="15",Hid="rw"}});
        try{
            w.started=true;w.Ready();WaitApps(w);w.Draw("cards");
            Assert(w.Find<Button>("Novel").IsEnabled&&!w.Find<Button>("Fruit").IsEnabled,"app status for first phone");
            ClickCard(w,1);ClickCard(w,0);WaitApps(w);Spin(500);
            Assert(w.Find<Button>("Novel").IsEnabled&&!w.Find<Button>("Fruit").IsEnabled,"late result ignored");
            w.Find<Button>("RetryApps").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitApps(w);
            Assert(w.Find<Button>("Douyin").IsEnabled,"refresh shortcuts");
            ClickCard(w,1,"InfoButton");Assert(w.detailDevice==phones[1],"details for chosen phone");w.DismissDetails();
            WaitApps(w);
            var fruit=w.Find<Button>("Fruit");
            FocusManager.SetFocusedElement(w.win,fruit);
            fruit.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});
            var screen=w.Find<System.Windows.Controls.Primitives.ToggleButton>("ScreenPower");
            Assert(!screen.IsEnabled&&screen.IsChecked==false,"screen switch disabled before projection");
            var pin=w.Find<Button>("PinButton");
            Assert(w.win.FindName("WheelButton")==null,"no separate wheel mode");
            Assert(Bridge.MirrorInfo(phones[1],AppLink.All.First(link=>link.Key=="Fruit"),true,"test",true,1,true).FileName==Path.Combine(Bridge.ClientBin,"scrcpy.exe"),"quick launch uses official client");
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            OpenTest(w,"Fruit");w.Draw("fruit-launched");
            var fruitWindow=FrameHandle(w.SessionFor(phones[1]));
            Assert(IsPinned(fruitWindow),"preset pins projection");
            Assert(w.win.Topmost==false,"launcher not pinned");
            Assert(screen.IsEnabled&&screen.IsChecked==false,"active projection enables screen switch");
            screen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(!screen.IsEnabled,"ignore repeated clicks until confirmed");
            WaitScreen(w,true);w.Draw("screen-off");
            Assert(IsPinned(fruitWindow)&&FrameHandle(w.SessionFor(phones[1]))==fruitWindow,"switch preserves pin and projection");
            screen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScreen(w,false);
            PostMessage(ProjectionHandle(w.SessionFor(phones[1])),0x100,new IntPtr(18),new IntPtr(1));
            PostMessage(ProjectionHandle(w.SessionFor(phones[1])),0x100,new IntPtr(79),new IntPtr(1));
            PostMessage(ProjectionHandle(w.SessionFor(phones[1])),0x101,new IntPtr(18),new IntPtr(1));
            WaitScreen(w,true);
            ClickCard(w,0);Assert(!screen.IsEnabled&&!screen.IsChecked.Value,"other phone has independent screen state");
            ClickCard(w,1);WaitApps(w);WaitScreen(w,true);
            screen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScreen(w,false);
            PostMessage(ProjectionHandle(w.SessionFor(phones[1])),0x8001,IntPtr.Zero,IntPtr.Zero);
            screen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Spin(2750);
            Assert(screen.IsEnabled&&screen.IsChecked==null&&w.Find<TextBlock>("HomeMessage").Text.Contains("未确认"),"timeout leaves explicit recovery action");
            screen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScreen(w,false);
            OpenTest(w,"Douyin");
            Assert(IsPinned(fruitWindow)&&w.SessionFor(phones[1]).App.Key=="Douyin","switch to Douyin keeps pin");
            OpenTest(w,"Fruit");
            Assert(IsPinned(fruitWindow)&&FrameHandle(w.SessionFor(phones[1]))==fruitWindow,"switch back to Hongguo keeps pin");
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(!IsPinned(fruitWindow),"live unpin");
            var ring=(Border)fruit.Template.FindName("KeyboardRing",fruit);
            Assert(w.SessionFor(phones[1]).App.Key=="Fruit"&&(ring.BorderBrush==null||ring.BorderBrush==Brushes.Transparent),"launch Hongguo without persistent selection");
            var reader=w.SessionFor(phones[1]).Client;
            w.CloseProjection(reader);Assert(reader.WaitForExit(3500),"close Hongguo projection");
            w.PruneSessions();w.Draw("fruit-closed");
            Assert(!screen.IsEnabled&&!screen.IsChecked.Value,"reset after closing projection");
            Assert(ring.BorderBrush==null||ring.BorderBrush==Brushes.Transparent,"no outline on return");
            ClickCard(w,0);WaitApps(w);OpenTest(w,"Novel");
            Assert(w.sessions.Count==1&&phones[0].Info.TouchSeen,"first window and HID check");
            Assert(((AppLink)w.Find<Button>("Genshin").Tag).Package=="com.miHoYo.Yuanshen","domestic Genshin selected");
            var original=w.SessionFor(phones[0]).Client.Id;
            OpenTest(w,"Douyin");
            Assert(w.SessionFor(phones[0]).Client.Id==original&&w.Find<TextBlock>("HomeMessage").Text.Contains("抖音"),"reuse controllable window for second app");
            w.snapshot.Services.Add(new Service{Name="adb-ALIAS-x",Kind="connect",Address=phones[0].Id});
            Assert(w.SessionFor(new Phone{Id="adb-ALIAS-x._adb-tls-connect._tcp"})==w.SessionFor(phones[0]),"no duplicate window when mDNS appears");
            OpenTest(w,"Watch");Assert(w.sessions.Count==1,"one window per device");
            ClickCard(w,1);Assert(w.selected==phones[1],"switch by card");
            WaitApps(w);Assert(!w.Find<Button>("Novel").IsEnabled&&w.Find<Button>("Fruit").IsEnabled,"second phone changes shortcuts");
            Assert(((AppLink)w.Find<Button>("Genshin").Tag).Package=="com.miHoYo.GenshinImpact","international edition on another phone");
            Assert(((ImageBrush)w.Find<Border>("GenshinIcon").Background).ImageSource==w.View("genshin"),"international icon");
            OpenTest(w,"Watch");Assert(w.sessions.Count==2,"two independent windows");
            Assert(!screen.IsEnabled&&screen.ToolTip.ToString().Contains("仅看画面"),"read-only mode keeps screen control disabled");
            var a=w.SessionFor(phones[0]).Client;var b=w.SessionFor(phones[1]).Client;
            var firstFrame=w.SessionFor(phones[0]).Frame;var secondFrame=w.SessionFor(phones[1]).Frame;
            var h1=firstFrame.Handle;var h2=secondFrame.Handle;
            Assert(a.Id!=b.Id&&firstFrame.Title.Contains(names[0])&&secondFrame.Title.Contains(names[1]),"separate PIDs, titles and modes");
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(!IsPinned(h1)&&IsPinned(h2),"only selected window pinned in read-only mode");
            secondFrame.CheckPinnedCaption("zh-CN");
            w.ChangeLanguage("en");a.Refresh();b.Refresh();
            Assert(firstFrame.Title=="Mirror & control · "+names[0]&&secondFrame.Title=="Phone mirror (view only) · "+names[1],"translate two live mirror titles independently");
            Assert(firstFrame.Handle==h1&&secondFrame.Handle==h2&&IsPinned(h2),"language switch preserves active clients and pin");
            secondFrame.CheckPinnedCaption("en");
            w.ChangeLanguage("zh-CN");a.Refresh();b.Refresh();
            Assert(firstFrame.Title.StartsWith(L.T("Ui.Wizard.MirrorControl"))&&secondFrame.Title.StartsWith(L.T("Ui.Wizard.PhoneMirrorViewOnly")),"restore Chinese mirror titles");
            Assert(w.TileWindows(new System.Drawing.Rectangle(-12000,-12000,1400,840)),"arrange two windows");
            Spin(330);
            Assert(!IsPinned(h1)&&IsPinned(h2),"pin preserved after tiling");
            Bounds left,right;
            Assert(GetWindowRect(h1,out left)&&GetWindowRect(h2,out right)&&left.Right<=right.Left&&left.Bottom<=-11160&&left.Left>=-12000,"arranged windows do not overlap");
            OpenTest(w,"Fruit");
            Assert(w.sessions.Count==2&&w.Find<TextBlock>("HomeMessage").Text.Contains("仅看画面"),"no app launch in view-only mode");
            w.Draw("two-active");
            Assert(w.Find<ScrollViewer>("HomeScroll").ScrollableHeight==0,"multi-device home and apps fit");
            w.Find<ScrollViewer>("HomeScroll").ScrollToBottom();
            var small=(Grid)w.win.Content;
            small.Measure(new Size(730,466));small.Arrange(new Rect(0,0,730,466));small.UpdateLayout();
            w.Find<ScrollViewer>("HomeScroll").ScrollToBottom();small.UpdateLayout();Save(small,"compact-apps");
            Assert(w.Find<TextBlock>("TargetPhone").ActualWidth>90,"selected device remains readable in compact toolbar");
            w.Find<ScrollViewer>("HomeScroll").ScrollToTop();w.Draw("second-phone");
            ClickCard(w,0,"FocusButton");Assert(w.selected==phones[0]&&w.sessions.Count==2,"focus without relaunch");
            Assert(w.Find<Button>("TileWindowsButton").Visibility==Visibility.Visible,"arrange button visible");
            ClickCard(w,2);WaitApps(w);w.Draw("next-phone");w.started=false;
            phones[2].Info.Hid="missing";
            OpenTest(w,"Cast");
            Assert(w.sessions.Count==3&&w.SessionFor(phones[2]).Fallback&&!w.SessionFor(phones[0]).Fallback,"separate fallback for third projection");
            var c=w.SessionFor(phones[2]).Client;
            var h3=FrameHandle(w.SessionFor(phones[2]));
            screen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScreen(w,true);
            Assert(w.SessionFor(phones[0]).ScreenOff==false&&w.SessionFor(phones[1]).ScreenOff==false,"screen command affects only selected projection");
            screen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScreen(w,false);
            w.Draw("all-active");
            w.hotId=1;w.hideKey=Shortcut.HideDefault;
            w.ToggleAll();Spin(330);
            Assert(!IsWindowVisible(h3)&&!IsWindowVisible(h1)&&!IsWindowVisible(h2),"hide all projections");
            w.ChangeLanguage("en");
            Assert(!IsWindowVisible(h1)&&!IsWindowVisible(h2)&&!IsWindowVisible(h3),"relabel hidden windows without revealing them");
            w.ToggleAll();Spin(330);
            Assert(IsWindowVisible(h1)&&IsWindowVisible(h2)&&IsWindowVisible(h3),"restore all projections");
            a.Refresh();b.Refresh();
            Assert(firstFrame.Title.StartsWith("Mirror & control")&&secondFrame.Title.StartsWith("Phone mirror (view only)"),"hidden windows restore in the selected language");
            w.ChangeLanguage("zh-CN");
            Assert(!IsPinned(h1)&&IsPinned(h2)&&!IsPinned(h3),"pin preserved after boss key");
            w.CloseProjection(c);Assert(c.WaitForExit(3500),"close third");
            w.CloseProjection(a);Assert(a.WaitForExit(3500),"close first");
            w.PruneSessions();Assert(w.sessions.Count==1&&!b.HasExited,"second unaffected");
            Assert(w.Find<Button>("TileWindowsButton").Visibility==Visibility.Collapsed,"arrange button hidden with one projection");
            phones.Add(new Phone{Id="192.168.1.24:32234",Name=names[2]});w.SyncHome();w.Draw("four");
            w.Find<Button>("NextPhones").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));w.Draw("last-cards");
            ClickCard(w,2);Assert(w.selected==phones[3],"page to identical model");
            var el=(Grid)w.win.Content;el.Measure(new Size(730,466));el.Arrange(new Rect(0,0,730,466));el.UpdateLayout();Save(el,"compact-cards");
            phones.RemoveRange(2,2);w.SyncHome();w.Draw("pair-cards");
            phones.RemoveAt(0);w.SyncHome();w.Draw("single");
            Assert(w.selected==phones[0]&&w.Find<Grid>("MultiHome").Visibility==Visibility.Collapsed,"single device layout restored");
            w.ToggleAll();Spin(200);w.CloseAllProjections();
            Assert(b.WaitForExit(3500),"quit while hidden");w.PruneSessions();
            return 0;
        }finally{
            w.CloseAllProjections();w.watch.Stop();
            foreach(var child in w.sessions.Values)child.Client.WaitForExit(1800);
            foreach(string name in new[]{"adb.exe","scrcpy.exe","last-phone.txt"})
                try{File.Delete(Path.Combine(sandbox,name));}catch(IOException){}
            if(Directory.GetFiles(sandbox).Length==0)Directory.Delete(sandbox);
        }
    }
    static int Tests(string[] args){
        try{
            if(File.Exists(Path.Combine(dir,"native-fixture")))return MockScrcpyDevice(args);
            if(File.Exists(Path.Combine(dir,"tool-fixture"))&&!args.Contains("-s")&&!args.Contains("-t")&&!args.Any(a=>a.StartsWith("--serial="))){
                if(args.Contains("devices"))Console.WriteLine("List of devices attached\n192.0.2.16:40400 device model:Xiaomi_14_Pro transport_id:41");
                return 0;
            }
            if(args.Contains("-s")||args.Contains("-t")&&File.Exists(Path.Combine(dir,"tool-fixture"))){
                string cmd=string.Join(" ",args);
                if(args[1]=="fake-layout")return MockGameAdb(args,cmd);
                if(File.Exists(Path.Combine(dir,"tool-fixture"))&&MockToolAdb(args,cmd))return 0;
                if(cmd.Contains("sys.boot_completed"))Console.WriteLine("1");
                if(cmd.Contains("pm list packages")){
                    bool second=args[1].Contains(".22:");
                    if(second)Thread.Sleep(230);
                    foreach(var link in AppLink.All.Where(a=>cmd.Contains(" "+a.Package+" "))){
                        Console.WriteLine("SSM_BEGIN");
                        if(link.Key=="Genshin"?link.Edition==(second?"国际服":"国服"):second?link.Key!="Novel":link.Key!="Fruit")Console.WriteLine("package:"+link.Package);
                        Console.WriteLine("SSM_OK");
                    }
                }
                if(cmd.Contains("am start"))Console.WriteLine("Starting: Intent { pkg=com.ss.android.ugc.aweme }");
                if(cmd.Contains("getevent"))Console.WriteLine("add device 1:\nname: \"SSM Touch\"\nINPUT_PROP_DIRECT");
                return 0;
            }
            var app=Profile.CreateApp();
            if(args.Any(a=>a.StartsWith("--serial="))){
                if(File.Exists(Path.Combine(dir,"tool-fixture"))){
                    if(args.Contains("--no-window")){
                        if(File.Exists(Path.Combine(dir,"audio-fail")))return 2;
                        Console.WriteLine("DEBUG: Decoder 'audio': pcm_s16le");Console.Out.Flush();Thread.Sleep(90000);return 0;
                    }
                    if(args.Contains("--new-display")){
                        Console.WriteLine("[server] INFO: New display: 1080x2400/420 (id="+File.ReadAllText(Path.Combine(dir,"display"))+")");
                        Console.Out.Flush();
                    }
                }
                var dummy=new Window{Title=args.Single(a=>a.StartsWith("--window-title=")).Substring(15),
                    ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,Width=300,Height=550};
                if(args.Contains("--serial=fake-layout")){dummy.Width=850;dummy.Height=460;}
                ComponentDispatcher.ThreadFilterMessage+=MockScreen;
                var timeout=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(45)};
                if(File.Exists(Path.Combine(dir,"tool-fixture")))
                    timeout.Interval=TimeSpan.FromSeconds(90);
                timeout.Tick+=delegate{dummy.Close();};timeout.Start();
                return app.Run(dummy);
            }
            if(args.Contains("pointer"))return PointerTests();
            if(args.Contains("sound"))return SoundTests();
            if(args.Contains("native-sound"))return NativeSoundTests();
            if(args.Contains("projection"))return ProjectionTests();
            if(args.Contains("native-tools"))return NativeToolTests();
            if(args.Contains("native-window"))return NativeWindowTests(args.Contains("measure"));
            if(args.Contains("adb-management"))return AdbManagementTests();
            if(args.Contains("distribution"))return DistributionTests(args.Contains("live"));
            if(args.Contains("languages"))return LanguageTests();
            if(args.Contains("files"))return FileTests();
            if(args.Contains("large-seed")||args.Contains("large-restore"))return LargeResume(args.Contains("large-seed"));
            if(args.Contains("storage"))return StorageTests();
            if(args.Contains("cnb-live"))return TestCnbLive();
            if(args.Contains("source-live"))return TestSourceLive();
            if(args.Contains("dual-live"))return TestMirrorLive();
            if(args.Contains("updates")||args.Contains("update-live"))return UpdateTests(args.Contains("update-live"));
            if(args.Contains("adb-exit"))return AdbExitCheck();
            if(args.Contains("layouts"))return LayoutTests();
            if(args.Contains("multi"))return MultiCheck();
            if(args.Contains("shortcuts"))return ShortcutCheck();
            if(args.Contains("tray"))return TrayCheck(args.Contains("live"));Logo();
            memoryPath=Path.Combine(dir,"test-"+Guid.NewGuid().ToString("N")+".txt");
            var w=new Wizard();w.Lock(false);w.InitialPage();w.Draw("noPhones");AppTests(w);Assert(w.page==3&&w.selected==null&&!w.hasRecord,"unpaired welcome");
            Assert(w.useVirtual&&w.localCursor,"fresh install uses local virtual mouse");
            string savedProfile=memoryPath;
            memoryPath=Path.Combine(dir,"hotkey-"+Guid.NewGuid().ToString("N"),"profile.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(memoryPath));
            try{
                var initial=new Wizard();initial.ReadKey();
                Assert(initial.hideKey.Enabled&&initial.hideKey.Text=="Alt+Q","Alt Q by default");
                File.WriteAllText(ShortcutFile,"1,68");
                var custom=new Wizard();custom.ReadKey();
                Assert(custom.hideKey.Text=="Alt+D","explicit old binding retained");
                File.WriteAllText(ShortcutFile,"off");
                var off=new Wizard();off.ReadKey();Assert(!off.hideKey.Enabled,"disabled hotkey stays off");
            }finally{
                File.Delete(ShortcutFile);Directory.Delete(Path.GetDirectoryName(memoryPath));memoryPath=savedProfile;
            }
            w.StartAdding();Assert(w.page==0,"explicit onboarding");
            Assert(Bridge.Endpoint(" 192.168.12.20：30501 ")=="192.168.12.20:30501","valid address");
            foreach(string s in new[]{"100.1.2.3:0","1.2.3.4:66322","abc","1.2.3.401:2","192.168.1.1:35 & x",""})Assert(Bridge.Endpoint(s)==null,"invalid address");
            string svc="adb-EXAMPLE-a\t_adb-tls-connect._tcp\t192.168.1.2:43022\nadb-EXAMPLE-a\t_adb-tls-pairing._tcp\t192.168.1.2:32777\n";
            var sample=Bridge.Parse("adb-EXAMPLE-a._adb-tls-connect._tcp device model:Xiaomi_14_Pro transport_id:2\nadb-test._adb-tls-connect._tcp offline\n",svc);
            var aliases=Bridge.Parse("192.168.1.2:43022 device model:Xiaomi_14_Pro\nadb-EXAMPLE-a._adb-tls-connect._tcp device model:Xiaomi_14_Pro\n192.168.1.3:43022 device model:Xiaomi_14_Pro\n",svc);
            Assert(aliases.Phones.Count==2&&aliases.Phones[0].Id.StartsWith("adb-"),"merge aliases but keep same model on another phone");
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
            w.Ready();w.RenderApps(new[]{InstallState.Installed,InstallState.Installed,InstallState.Missing,InstallState.Installed,InstallState.Installed,InstallState.Installed});w.Draw("ready");
            w.Draw("ready");
            string oldMemory=memoryPath;
            try{
                memoryPath=@"D:\备份\随手投屏\last-phone.txt";
                w.MouseSettings();w.Draw("preferences");w.CloseAdvanced();
            }finally{memoryPath=oldMemory;}
            Assert(w.Find<ScrollViewer>("HomeScroll").ScrollableHeight==0,"single phone and apps fit");
            w.Lock(true);
            w.RenderApps(new[]{InstallState.Installed,InstallState.Installed,InstallState.Missing,InstallState.Installed,InstallState.Installed,InstallState.Installed});
            w.Lock(false);
            Assert(w.Find<Button>("Douyin").Tag!=null&&w.Find<Button>("Douyin").IsEnabled,"app check during busy state");

            Assert(((AppLink)w.Find<Button>("Genshin").Tag).Edition=="国服","domestic edition preferred when both installed");
            Assert(((ImageBrush)w.Find<Border>("GenshinIcon").Background).ImageSource==w.View("genshin-cn"),"domestic icon");
            Assert(!w.Find<Button>("Fruit").IsEnabled&&w.Find<TextBlock>("FruitState").Text=="未安装","disable missing app");
            Assert(w.win.Title=="随手投屏 "+DisplayVersion&&w.Find<TextBlock>("VersionLabel").Text==DisplayVersion,"version in title and header");
            var hits=new System.Collections.Generic.List<string>();
            w.openRepository=hits.Add;
            foreach(string link in new[]{"GitHubLink","CNBLink","GiteeLink"}){
                var button=w.Find<Button>(link);
                FocusManager.SetFocusedElement(w.win,button);
                button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                w.win.UpdateLayout();
                var marker=(Border)button.Template.FindName("KeyboardRing",button);
                Assert(button.Focusable&&button.IsTabStop&&button.FocusVisualStyle==null&&marker.BorderBrush==Brushes.Transparent,"no residual outline "+link);
                Assert(button.ActualHeight>=28&&button.IsEnabled&&button.Cursor==Cursors.Hand,"clickable repository tag "+link);
            }
            Assert(hits.SequenceEqual(new[]{"https://github.com/PurpleScorpion/SuiShouMirror","https://cnb.cool/purplescorpion-2026/SuiShouMirror","https://gitee.com/fishsweet/SuiShouMirror"}),"one correct browser request per repo tag");
            Assert(w.Find<TextBlock>("Capability").Text=="虚拟输入接口可用","separate runtime verification");
            TileFocusTests(w);
            var minView=(Grid)w.win.Content;
            minView.Measure(new Size(730,466));minView.Arrange(new Rect(0,0,730,466));minView.UpdateLayout();Save(minView,"smallHeader");
            var footer=w.Find<Grid>("HomeFooter");
            var gitee=w.Find<Button>("GiteeLink");
            Assert(w.Find<TextBlock>("TrayHint").ActualHeight<25&&gitee.TranslatePoint(new Point(gitee.ActualWidth,0),footer).X<=footer.ActualWidth+1,"compact footer fits on one line");
            Assert(w.page==3 && w.hasRecord && w.selected!=null,"remember authorized phone");
            w.Find<Button>("HomeAction").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(w.detailDevice==w.selected&&!w.Find<Grid>("Home").IsEnabled,"details open on device");
            Assert((string)w.Find<Button>("CopyPhone").Tag=="192.168.1.2:43022","copy connection address not pairing address");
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
            w.RenderApps(new InstallState[6]);
            Assert(w.Find<TextBlock>("NovelState").Text=="检测失败"&&w.Find<Button>("RetryApps").IsEnabled&&w.Find<Button>("Cast").IsEnabled,"failed detection leaves projection available");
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
            revisit.SyncHome();Assert(revisit.selected.Name=="Xiaomi 14 Pro"&&revisit.Find<Grid>("MultiHome").Visibility==Visibility.Visible,"selection retained");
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
            var localInfo=Bridge.MirrorInfo(revisit.selected,null,true,"test",true,0.5,true);
            Assert(localInfo.Arguments.Contains("--mouse=sdk --no-mouse-hover")&&Path.GetFileName(localInfo.FileName)=="scrcpy.exe"&&localInfo.EnvironmentVariables["SDL_MOUSE_RELATIVE_SPEED_SCALE"]==null,"local pointer native speed");
            revisit.localCursor=false;revisit.ChooseMode(true);Assert(!new Wizard().localCursor,"compat mode persisted");
            File.WriteAllLines(MouseFile,new[]{"virtual","1600","400"});
            var migrated=new Wizard();Assert(migrated.localCursor&&migrated.useVirtual&&migrated.Scale==0.25,"upgrade preserves DPI");
            var info=Bridge.MirrorInfo(revisit.selected,AppLink.All[0],true,"test",true,0.5);
            Assert(info.Arguments.Contains("--mouse=uhid")&&info.Arguments.Contains("--keyboard=uhid")&&info.EnvironmentVariables["SDL_MOUSE_RELATIVE_SPEED_SCALE"]=="0.5"&&info.EnvironmentVariables["SDL_MOUSE_INTEGER_MODE"]=="1","relative input half speed and residual");
            Assert(Bridge.MirrorInfo(revisit.selected,null,true,"test",true,0.25).EnvironmentVariables["SDL_MOUSE_RELATIVE_SPEED_SCALE"]=="0.25","custom ratio");
            Assert(Bridge.MirrorInfo(revisit.selected,null,true,"test",false,0.3).Arguments.Contains("--mouse=sdk"),"direct mode unchanged");
            Assert(Bridge.MirrorInfo(revisit.selected,null,false,"test",true,0.3).Arguments.Contains("--no-control"),"read-only unchanged");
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
              Assert(AppLink.Probe(p,AppLink.All).All(x=>x!=InstallState.Unknown),"live app status check");
              if(args.Contains("live")){
                var fresh=new Wizard();
                Assert(fresh.useVirtual&&fresh.localCursor,"live default settings");
                using(var proc=Bridge.Mirror(p,null,true,"随手投屏验证",fresh.useVirtual,fresh.Scale,null,fresh.localCursor)){
                    try{Assert(!proc.HasExited&&proc.MainWindowHandle!=IntPtr.Zero,"real virtual mouse mirror window");Thread.Sleep(500);Assert(DeviceInfo.Verify(p,true),"virtual input detected in phone");}
                    finally{if(!proc.HasExited){proc.CloseMainWindow();proc.WaitForExit(5000);}}
                }
              }
            }
            return 0;
        }catch(Exception e){Console.WriteLine(e.ToString());return 1;}
    }
}
