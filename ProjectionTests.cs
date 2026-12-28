using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

internal partial class Wizard {
    static readonly string[] BlockedApps={"com.tencent.mm","com.eg.android.AlipayGphone"};
    static string SampleDisplay(int display,string package,int id,int user=0){
        return "  Display: mDisplayId="+display+" (init=1080x2400)\n    mFocusedApp=ActivityRecord{260ff u"+user+" "+package+"/.MainActivity t"+id+"}\n";
    }
    static void TestAppCatalog(PhoneTask jd,string root){
        int total=0,banks=0;
        var ids=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        using(var file=new StreamReader(Bridge.Resource("app-names.tsv"),new UTF8Encoding(false,true))){
            string line;
            while((line=file.ReadLine())!=null){
                if(line.StartsWith("#"))continue;
                var fields=line.Split('\t');
                Assert(fields.Length==5&&ids.Add(fields[0])&&fields[1].Length>0&&fields[2].Length>0&&
                    (fields[3]=="allow"||fields[3]=="bank"||fields[3]=="block")&&fields[4].StartsWith("https://")&&fields[4].EndsWith(fields[0]),"well-formed, unique and sourced app ID");
                var task=new PhoneTask(fields[0],42,0){Label="京东"};
                Assert(task.Caption==fields[1],"exact Chinese app name: "+task.Package);
                bool bank=fields[3]=="bank";
                bool blocked=fields[3]=="block";
                Assert(bank==(task.Policy==DetachPolicy.Bank)&&blocked==(task.Policy==DetachPolicy.Blocked)&&
                    (bank||blocked)==(task.Restriction!=null),"package policy: "+task.Package);
                Assert(bank||(!fields[1].Contains("银行")&&!fields[0].ToLowerInvariant().Contains("bank")),"no bank can be marked allowed");
                if(bank){
                    banks++;
                    Assert(task.Root(root.Replace("com.dragon.read",task.Package))==0,"bank root denied");
                    bool refused=false;
                    try{int display;Bridge.Detach(null,task,"",null,out display);}
                    catch(IOException error){refused=error.Message==L.T("Ui.Dock.BankBlocked");}
                    Assert(refused,"bank blocked before touching ADB: "+task.Package);
                }
                total++;
            }
        }
        Console.WriteLine("Embedded app list: "+total+" IDs, "+banks+" explicit bank refusals");
        Assert(jd.Policy==DetachPolicy.Allowed&&jd.Restriction==null&&total>=180&&banks>=20,"verified app list loaded");
        foreach(var app in AppLink.All){
            var task=new PhoneTask(app.Package,42,0);
            Assert(task.Caption==app.Title&&task.Policy==DetachPolicy.Allowed,"keep existing shortcut captions and permissions: "+app.Package);
        }
        foreach(string pkg in new[]{"com.icbc","cmb.pb","com.cmbchina.ccd.pluto.cmbActivity","com.citiccard.mobilebank","com.bankcomm.maidanba","com.webank.wemoney"})
            Assert(new PhoneTask(pkg,42,0).Policy==DetachPolicy.Bank,"bank or card app without bank in name: "+pkg);
        foreach(string pkg in new[]{"com.generic.local","com.foreign.bank","com.jingdong.app.mall.other","com.jingdong.app.Mall","com.tencent.mm.clone","com.eg.android.alipaygphone","com.icbc.test"}){
            var unlisted=new PhoneTask(pkg,42,0){Label="京东"};
            Assert(unlisted.Caption=="京东"&&unlisted.Policy==DetachPolicy.Unlisted&&unlisted.Restriction==L.T("Ui.Dock.Unlisted")&&
                unlisted.Root(root.Replace("com.dragon.read",pkg))==0,"unknown package cannot gain access via device label or prefix: "+pkg);
        }
        var origin=root.Replace("com.dragon.read","com.jingdong.app.mall").Replace("42","45");
        Assert(jd.Root(origin)==45&&jd.Root(origin.Replace("taskId=45: com.jingdong.app.mall/","taskId=45: com.icbc/"))==0,"reject bank task beneath an allowed top activity");
        string bare=origin.Replace("taskId=45: com.jingdong.app.mall/.MainActivity","taskId=45: com.jingdong.app.mall");
        Assert(bare!=origin&&jd.Root(bare)==45&&jd.Root(bare.Replace("taskId=45: com.jingdong.app.mall","taskId=45: com.icbc"))==0&&
            jd.Root(bare.Replace("taskId=45: com.jingdong.app.mall","taskId=45: unknown"))==0,"validate package-only and unknown task owners");
        Foreground.RequireCurrent(jd,Foreground.Parse(SampleDisplay(0,jd.Package,jd.Task)));
        bool changed=false;
        try{Foreground.RequireCurrent(jd,Foreground.Parse(SampleDisplay(0,"com.icbc",45)));}
        catch(IOException error){changed=error.Message==L.T("Ui.Dock.BankBlocked");}
        Assert(changed,"reject changed foreground with a reused task ID");
    }
    static int ProjectionTests(){
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var phone=new Phone{Id="192.0.2.16:40400",Transport="41",Info=new DeviceInfo{Api=35,Brand="Xiaomi",Release="15",Hid="rw"}};
        var page=Foreground.Parse(SampleDisplay(9,"com.tencent.mm",2)+SampleDisplay(0,"com.dragon.read",42));
        var book=page.At(0);
        // Xiaomi Android 17 joins one display header to the preceding IME window line.
        var xiaomi="  Display: mDisplayId=120\n  mFocusedApp=null\n  mImeWindow=null  Display: mDisplayId=0 (organized)\n"+
            "  mFocusedApp=ActivityRecord{aaaa u0 com.dragon.read/.reader.ui.ReaderActivity t42}\n";
        var joined=Foreground.Parse(xiaomi);
        Assert(book.Same(joined.At(0))&&joined.Empty(120)&&joined.At(120)==null,"Xiaomi 14 Pro: embedded physical display header");
        joined=Foreground.Parse(xiaomi.Replace("mDisplayId=0","mDisplayId=121").Replace("mImeWindow=null","mImeWindow=Window{bb u0 InputMethod}")+
            "  mImeWindow=null  Display: mDisplayId=0\n  mFocusedApp=null\n");
        Assert(book.Same(joined.At(121))&&joined.Empty(0)&&!joined.Empty(121)&&joined.Empty(120),"Xiaomi: retain task on new display with empty phone and auxiliary screens");
        Assert(book!=null&&book.Package=="com.dragon.read"&&book.Task==42&&page.At(9).Package=="com.tencent.mm","parse by physical and independent displays");
        Assert(book.Caption==AppLink.All[0].Title,"known app caption");
        var jd=Foreground.Parse(SampleDisplay(0,"com.jingdong.app.mall",45)).Current(null);
        Assert(jd!=null&&jd.Caption=="京东"&&jd.Package=="com.jingdong.app.mall","show JD by name and keep its package for targeting");
        Assert(new PhoneTask("com.jingdong.app.mall.other",46,0).Caption!="京东","a similar package must not inherit the JD label");
        Assert(new PhoneTask("com.example.unknown",48,0){Label="Other app"}.Caption=="Other app","retain the device label for unknown apps");
        Assert(!book.Same(page.At(9))&&!book.Same(Foreground.Parse(SampleDisplay(0,"com.dragon.read",43)).At(0)),"stale task cannot be detached");
        Assert(Foreground.Parse("Display #0 (activities from top to bottom):\n mResumedActivity: ActivityRecord{fff u0 com.test.one/.Page t31}").At(0).Task==31,"activity dump fallback");
        Assert(Foreground.Parse("Display: mDisplayId=6\n mFocusedApp=null").Empty(6)&&!Foreground.Parse("Display: mDisplayId=6\n mFocusedApp=unknown").Empty(6),"do not conflate unrecognized and closed apps");
        Assert(Foreground.Parse("  mFocusedApp=ActivityRecord{fab u0 a.b/.Main t3}").At(0)==null,"unscoped focus never targets phone");
        Assert(Foreground.Parse(SampleDisplay(0,"com.miui.home",2)).Current(null)==null&&Foreground.Parse(SampleDisplay(0,"org.home.test",1)).Current("org.home.test")==null,"exclude launchers");
        Assert(Foreground.Parse(SampleDisplay(0,"com.dragon.read",42)+"  showing=true\n").Current(null)==null,"locked phone not eligible");
        Assert(Foreground.Parse(SampleDisplay(0,"com.test.foo;cmd",2)).At(0)==null,"unsafe package rejected");
        Assert(Foreground.NewDisplay("[server] INFO: New display: 1080x2400/420 (id=12)")==12&&Foreground.NewDisplay("id=1")==0&&Foreground.NewDisplay("[server] INFO: New display: 1080x2400/420 (id=0)")==0,"validate display from exact scrcpy 5.1 output");
        string root="RootTask id=42 bounds=[0,0][1080,2400] displayId=0 userId=0\n  taskId=42: com.dragon.read/.MainActivity bounds=[0,0][1080,2400] userId=0 visible=true topActivity=ComponentInfo{com.dragon.read/.MainActivity}\n";
        TestAppCatalog(jd,root);
        foreach(string pkg in BlockedApps){
            Assert(book.Root(root.Replace("taskId=42: com.dragon.read/","taskId=42: "+pkg+"/"))==0,
                "reject an allowed activity in a blocked task: "+pkg);
            foreach(int user in new[]{0,999})
            foreach(string marker in new[]{"","SSM_CLEAR=0\n","SSM_SECURE=0\n"}){
                var state=Foreground.Parse(SampleDisplay(0,pkg,42,user)+marker);
                var task=state.Current(null);
                string reason=L.F("Ui.Dock.AppBlocked",pkg=="com.tencent.mm"?"微信":"支付宝");
                Assert(task!=null&&task.User==user&&task.Policy==DetachPolicy.Blocked&&task.Restriction==reason,
                    "blocked across profiles and screen flags: "+pkg+" "+user+" "+marker.Trim());
                Assert(task.Root(root.Replace("com.dragon.read",pkg).Replace("userId=0","userId="+user))==0,"never accept a blocked stack");
                bool refused=false;
                try{int display;Bridge.Detach(null,task,"",null,out display);}
                catch(IOException error){refused=error.Message==reason;}
                Assert(refused,"reject "+pkg+" before ADB, control probes or virtual display startup");
                refused=false;
                try{Foreground.RequireCurrent(book,state);}
                catch(IOException error){refused=error.Message==reason;}
                Assert(refused,"reject a stale allowed task that changed to "+pkg);
            }
        }
        foreach(string pkg in new[]{"com.tencent.wework","com.tencent.weread","com.tencent.mobileqq","com.taobao.taobao","com.alibaba.android.rimet"})
            Assert(new PhoneTask(pkg,42,0).Policy==DetachPolicy.Allowed,"do not block related apps: "+pkg);
        Assert(book.Root(root)==42&&book.Root(root.Replace("RootTask id=42","Stack id=11"))==11,"Android 11 stack and current root task");
        Assert(book.Root(root.Replace("displayId=0","displayId=1"))==0&&book.Root(root+" taskId=43: com.test/.Test visible=true\n")==0&&book.Root(root.Replace("visible=true","visible=false"))==0,"never move other displays, groups or background tasks");
        Assert(!Foreground.Absent("D=7\nPRESENT\nD=0",7)&&!Foreground.Absent("ERROR unavailable",7)&&
            !Foreground.Absent("",7)&&!Foreground.Absent("D=3",7),"keep unfocused app on its display and tolerate incomplete task snapshots");
        Assert(Foreground.Absent("D=8\nD=0\nPRESENT",7),"empty secondary display with task returned to phone");
        var wechat=SampleDisplay(124,"com.tencent.mm",44);
        var phoneAndApps=SampleDisplay(125,"com.tencent.mobileqq",58)+wechat+SampleDisplay(0,"com.miui.home",2)+SampleDisplay(123,"com.dragon.read",42);
        var protectedApps=Foreground.Parse(phoneAndApps+"SSM_CLEAR=123\nSSM_CLEAR=0\nSSM_SECURE=124\nSSM_CLEAR=125\n");
        Assert(protectedApps.Protected(124)&&protectedApps.At(124).Task==44,"keep protected WeChat task tracked");
        Assert(protectedApps.Clear(123)&&protectedApps.Clear(125)&&protectedApps.Clear(0)&&protectedApps.At(123).Same(book),"no spillover to other apps or the phone");
        Assert(!Foreground.Parse(wechat+"SSM_CLEAR=124\nSSM_SECURE=124").Clear(124)&&
            !Foreground.Parse(wechat+"SSM_SECURE=124\nSSM_CLEAR=124").Clear(124),"visible secure window wins either order");
        Assert(!Foreground.Parse(wechat).Clear(124)&&!Foreground.Parse("SSM_CLEAR=124").Clear(124)&&
            !Foreground.Parse(wechat+"showing=true\nSSM_CLEAR=124").Clear(124),"missing, incomplete and locked samples never dismiss the protection notice");
        Assert(!Foreground.Parse(wechat+"SSM_SECURE=124bad\nSSM_SECURE=2147483648").Protected(124)&&
            Foreground.Parse(wechat+"SSM_CLEAR=124").Clear(124),"valid visible unprotected app allows recovery");
        var app=Bridge.IndependentInfo(phone,"test");
        Assert(app.Arguments.Contains("--new-display")&&app.Arguments.Contains("--display-ime-policy=local")&&!app.Arguments.Contains("--start-app")&&app.Arguments.Contains("--no-vd-destroy-content")&&app.Arguments.Contains("--no-audio")&&!app.Arguments.Contains("uhid"),"separation moves the current task only; no cold launch, global input or sound");
        Assert(Bridge.MirrorInfo(phone,null,true,"test",true,0.5,true).Arguments.Contains("--keyboard=sdk"),"default virtual mouse does not install a persistent physical keyboard");
        var sound=Bridge.AudioInfo(phone,SoundRoute.PC);
        Assert(sound.Arguments.Contains("--no-window")&&sound.Arguments.Contains("--no-control")&&sound.Arguments.Contains("--require-audio")&&sound.Arguments.Contains("--audio-source=output")&&!sound.Arguments.Contains("mic")&&!sound.Arguments.Contains("--record"),"audio without video or control");
        Assert(Bridge.AudioInfo(phone,SoundRoute.Both).Arguments.Contains("--audio-dup"),"dual audio uses playback duplication");
        phone.Info.Api=32;
        Assert(!Bridge.CanListen(phone,SoundRoute.Both)&&Bridge.CanListen(phone,SoundRoute.PC),"never silently downgrade duplication");
        Assert(Bridge.SelectPhone(new Phone{Id=phone.Id,Transport="41"})=="-t 41 ","bind task actions to live ADB transport");
        phone.Info.Api=35;
        Assert(Navigation.Keys(false).SequenceEqual(new[]{187,3,4})&&Navigation.Keys(true).SequenceEqual(new[]{4}),"recents/home/back vs back only");
        var outer=new System.Drawing.Rectangle(-1270,1,430,1010);
        var area=new System.Drawing.Rectangle(-1800,0,1800,1030);
        var docked=MirrorWindow.Fit(outer,414,970,16,100,area);
        Assert(docked.Bottom<=area.Bottom&&docked.Top>=0&&Math.Abs((double)(docked.Width-16)/(docked.Height-100)-414.0/970)<0.002,"reserve bar at 150 percent DPI on negative monitor preserving aspect");
        return TestProjectionWindows(phone);
    }
    // The fake ADB process and the UI poll concurrently. Share append-only
    // traces, and publish each complete display snapshot with one replacement.
    static string ReadToolFixture(string file){
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var reader=new StreamReader(stream))return reader.ReadToEnd();
    }
    static void SetToolFixture(string file,string content){
        var fresh=file+"."+Guid.NewGuid().ToString("N");
        File.WriteAllText(fresh,content);
        if(File.Exists(file))File.Replace(fresh,file,null);
        else File.Move(fresh,file);
    }
    static bool MockToolAdb(string[] args,string cmd){
        // Keep the same device details when a poll refreshes the translated screenshot.
        if(cmd.Contains("getprop ro.product.brand")){
            Console.WriteLine("SSM_BEGIN\nXiaomi\nXiaomi\n15\n35\nXiaomi 14 Pro\nrw\nSSM_END");return true;
        }
        if(cmd.Contains("dumpsys window displays")){
            Console.Write(ReadToolFixture(Path.Combine(dir,"focus")));return true;
        }
        if(cmd.Contains("resolve-activity")){
            Console.WriteLine("com.miui.home/.Launcher");return true;
        }
        if(cmd.Contains("am stack list")){
            if(cmd.Contains("PRESENT"))Console.WriteLine("D=7\nPRESENT\nD=0");
            else Console.Write(ReadToolFixture(Path.Combine(dir,"stacks")));
            return true;
        }
        if(cmd.Contains("am display move-stack")){
            File.AppendAllText(Path.Combine(dir,"move"),cmd+"\n");
            if(File.Exists(Path.Combine(dir,"fail-move")))Console.WriteLine("SecurityException");
            else SetToolFixture(Path.Combine(dir,"focus"),ReadToolFixture(Path.Combine(dir,"next")));
            return true;
        }
        if((cmd.Contains("input keyevent 0")||cmd.Contains(" keyevent 0"))&&File.Exists(Path.Combine(dir,"block-input"))){
            Console.WriteLine("Permission Denial");return true;
        }
        if(cmd.Contains("shell input -d")&&cmd.EndsWith(" keyevent 0"))return true;
        if(cmd.Contains("shell input -d")){
            File.AppendAllText(Path.Combine(dir,"keys"),cmd+"\n");return true;
        }
        return false;
    }
    static void AwaitTool(Func<bool> done,string why,int timeout=12000){
        var sw=Stopwatch.StartNew();while(!done()&&sw.ElapsedMilliseconds<timeout)Spin(55);
        Assert(done(),why);
    }
    static void SheetShot(Window dialog,string name){
        var surface=(FrameworkElement)dialog.Content;
        surface.Measure(new Size(dialog.Width,700));
        surface.Arrange(new Rect(0,0,dialog.Width,surface.DesiredSize.Height));surface.UpdateLayout();
        var size=surface.DesiredSize;
        var background=new System.Windows.Media.DrawingVisual();
        using(var context=background.RenderOpen())
            context.DrawRectangle(C("F1F7F5"),null,new Rect(0,0,dialog.Width,size.Height));
        // Render at 1:1. Stretching a VisualBrush also scales the dialog shadow and blurs text.
        var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)dialog.Width,(int)size.Height,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        image.Render(background);image.Render(surface);
        var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using(var outFile=File.Create(Path.Combine(dir,name+".png")))png.Save(outFile);
    }
    static void TestNavigation(Wizard w,Projection s,string folder){
        var nav=s.Frame;
        Assert(nav!=null&&nav.Buttons.Children.Count==(s.Independent?1:3),"navigation for "+s.DisplayId);
        var strip=Window.GetWindow(nav.Buttons);
        var frameHandle=new System.Windows.Interop.WindowInteropHelper(strip).Handle;
        Assert((GetWindowLong(ProjectionHandle(s),-16)&0x40000000)!=0&&
            MirrorWindow.Inside(frameHandle,ProjectionHandle(s))&&GetWindow(frameHandle,4)==IntPtr.Zero,
            "one top-level window owns the video and controls, with no floating strip");
        Assert(nav.HasDock!=s.Independent&&nav.BackInTitle==s.Independent,"only detached Back is in the title");
        if(!s.Independent){
            var icon=(System.Windows.Shapes.Path)((Button)nav.Buttons.Children[0]).Content;
            var strokes=icon.Data.GetFlattenedPathGeometry().Figures;
            Assert(strokes.Count==3&&strokes.All(line=>new System.Windows.Media.PathGeometry(new[]{line}).Bounds.Height==0),"three horizontal lines on Recents");
        }
        string keys=Path.Combine(folder,"keys");
        foreach(Button b in nav.Buttons.Children){
            int key=(int)b.Tag;
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            string suffix=" -d "+s.DisplayId+" keyevent "+key+"\n";
            AwaitTool(()=>File.Exists(keys)&&ReadToolFixture(keys).EndsWith(suffix),"display-directed "+suffix.Trim());
            Spin(150);
        }
        var h=FrameHandle(s);var video=ProjectionHandle(s);
        SetWindowPos(h,IntPtr.Zero,-11600,-12300,384,682,0x0014);Spin(180);
        Bounds host,child;GetClientRect(h,out host);GetClientRect(video,out child);
        var origin=new System.Drawing.Point();ClientToScreen(video,ref origin);
        var corner=new System.Drawing.Point();ClientToScreen(h,ref corner);
        Assert(child.Right>=host.Right-12&&origin.Y>corner.Y+20&&
            (origin.Y+child.Bottom<corner.Y+host.Bottom-20)!=s.Independent,"child follows host resize with correct insets");
        nav.CheckFrame();
        ShowWindow(h,6);Spin(220);
        Assert(IsIconic(h)&&!nav.MenuOpen,"minimize entire host");
        ShowWindow(h,9);Spin(220);
        Assert(IsWindowVisible(h)&&IsWindowVisible(video)&&!IsIconic(h),"restore entire frame");
    }
    static void TestProtection(Wizard w,string folder,string snapshot,Projection book,Projection main){
        var other=w.sessions.Values.Single(s=>s.DisplayId==8);
        var focus=Path.Combine(folder,"focus");
        var keys=Path.Combine(folder,"keys");
        string before=ReadToolFixture(keys);
        var owner=FrameHandle(other);
        SetWindowPos(owner,IntPtr.Zero,-11200,-11500,438,800,0x0014);
        w.activityTick.Stop();AwaitTool(()=>w.readingFocus.Count==0,"pre-notice sample settled");
        Func<string> title=()=>other.Frame.Title;
        string normal=title();
        var nav=other.Frame;
        var overlayCount=Application.Current.Windows.Count;
        string protectedApp=snapshot+"SSM_CLEAR=0\nSSM_CLEAR=7\nSSM_SECURE=8\n";
        SetToolFixture(focus,protectedApp);w.CheckForeground();
        AwaitTool(()=>other.Protected&&title().StartsWith("QQ · 画面可能受限 · "),"only the detached display can trigger a QQ title notice");
        Assert(!main.Protected&&!book.Protected&&before==ReadToolFixture(keys),"notice is per window and sends no keys");
        Assert(overlayCount==Application.Current.Windows.Count&&other.Frame==nav&&nav.Buttons.Children.Count==1,
            "notice adds no overlay and retains the normal Back button");
        w.ChangeLanguage("en");Spin(120);
        Assert(title().StartsWith("QQ · Screen may be limited · "),"live language change on restricted display");
        w.ChangeLanguage("zh-CN");
        w.ShowNavigation(false);
        Assert(other.Frame==nav&&nav.BackInTitle&&title().Contains("画面可能受限"),"notice remains when navigation hidden");
        w.ToggleAll();Spin(230);Assert(!IsWindowVisible(owner),"boss shortcut hides the protected window");
        w.ToggleAll();Spin(390);Assert(IsWindowVisible(owner)&&title().Contains("画面可能受限"),"restore restricted display without added surfaces");
        ShowWindow(owner,6);Spin(220);
        ShowWindow(owner,9);SetWindowPos(owner,IntPtr.Zero,-10300,-11300,550,318,0x0014);Spin(300);
        Assert(title().Contains("画面可能受限"),"notice retained after restore and resize");
        w.Observe(other,Foreground.Parse(snapshot));w.Observe(other,Foreground.Parse(snapshot+"showing=true\nSSM_CLEAR=8\n"));
        Assert(other.Protected,"unknown samples do not cause status flicker");
        w.ShowNavigation(true);
        var button=(Button)other.Frame.Buttons.Children[0];
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        AwaitTool(()=>!other.Navigating&&ReadToolFixture(keys).EndsWith(" -d 8 keyevent 4\n"),"Back remains available on a protected app");
        Assert(ReadToolFixture(keys).Substring(before.Length).Trim().Split('\n').Length==1,"rapid clicks cannot queue two Back events");
        w.activityTick.Stop();AwaitTool(()=>w.readingFocus.Count==0,"let last protected observation settle");
        string recovered=snapshot+"SSM_CLEAR=8\nSSM_CLEAR=7\nSSM_SECURE=0\n";
        before=ReadToolFixture(keys);SetToolFixture(focus,recovered);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        AwaitTool(()=>!other.Navigating&&!other.Protected&&title()==normal,"recover title when app is clear even if phone remains protected");
        Assert(ReadToolFixture(keys)==before,"stale Back cannot affect the restored page");
        var stale=Foreground.Parse(protectedApp);stale.Started=other.ProtectedAt-1;
        w.Observe(other,stale);
        Assert(!other.Protected&&title()==normal,"ignore delayed protected sample");
    }
    static void TestBlockedApp(Wizard w,Phone phone,string folder,string pkg){
        string focus=Path.Combine(folder,"focus");
        string moves=Path.Combine(folder,"move");
        bool wx=pkg=="com.tencent.mm";
        string name=wx?"微信":"支付宝",english=wx?"WeChat":"Alipay";
        string reason=name+"禁止分离";
        SetToolFixture(focus,SampleDisplay(0,"com.dragon.read",42));
        w.CheckForeground();
        var button=w.Find<Button>("DetachTask");
        var current=w.Find<TextBlock>("CurrentApp");
        var why=w.Find<TextBlock>("DetachReason");
        AwaitTool(()=>w.activeTask!=null&&w.activeTask.Task==42&&button.IsEnabled,"reader enabled before switch to "+english);
        w.activityTick.Stop();AwaitTool(()=>w.readingFocus.Count==0,"settle before stale click");
        SetToolFixture(focus,SampleDisplay(0,pkg,42)+(wx?"SSM_SECURE=0\n":"SSM_CLEAR=0\n"));
        OpenTest(w,"DetachTask");
        Assert(!File.Exists(moves)&&w.sessions.Count==0&&w.Find<TextBlock>("HomeMessage").Text==reason,
            "stale reader button cannot detach "+english);
        AwaitTool(()=>current.Text==name&&!button.IsEnabled,"show disabled "+english+" action");
        Assert(why.Text==reason&&button.ToolTip.ToString()==L.F("Ui.Dock.AppBlockedHint",name)&&
            w.Find<Button>("Cast").IsEnabled&&w.Find<Button>("Watch").IsEnabled,"blocked reason and ordinary mirroring: "+english);
        w.Note("",false);w.Draw(english.ToLowerInvariant()+"-blocked");
        bool refused=false;
        try{Foreground.CheckMove(phone,new PhoneTask("com.dragon.read",42,0));}
        catch(IOException e){refused=e.Message==reason;}
        Assert(refused,"second check rejects "+english+" while display opens");
        SetToolFixture(focus,SampleDisplay(0,pkg,43,999));w.CheckForeground();
        AwaitTool(()=>w.activeTask!=null&&w.activeTask.User==999,"system clone of "+english);
        w.ChangeLanguage("en");Spin(120);
        Assert(!button.IsEnabled&&current.Text==english&&why.Text==english+" cannot be detached"&&
            button.ToolTip.ToString()==L.F("Ui.Dock.AppBlockedHint",english),"clone remains blocked after changing language: "+english);
        w.Draw(english.ToLowerInvariant()+"-blocked-en");OpenTest(w,"DetachTask");
        Assert(!File.Exists(moves)&&w.sessions.Count==0,"disabled button cannot move "+english);
        w.ChangeLanguage("zh-CN");
    }
    static int TestProjectionWindows(Phone phone){
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        string folder=Path.Combine(dir,"projection-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Bridge.Bin=folder;memoryPath=Path.Combine(folder,"last-phone.txt");
        foreach(string file in new[]{"adb.exe","scrcpy.exe"})File.Copy(typeof(Wizard).Assembly.Location,Path.Combine(folder,file));
        Action<string,string> write=(file,content)=>SetToolFixture(Path.Combine(folder,file),content);
        write("tool-fixture","");write("keys","");
        string first=SampleDisplay(0,"com.dragon.read",42);
        string second=SampleDisplay(0,"com.tencent.mobileqq",44);
        string desktop=SampleDisplay(0,"com.miui.home",77);
        string firstPC=SampleDisplay(7,"com.dragon.read",42);
        string secondPC=SampleDisplay(8,"com.tencent.mobileqq",44);
        write("focus",first);write("display","7");
        string root="RootTask id=42 displayId=0 userId=0\n taskId=42: com.dragon.read/.Main bounds=X userId=0 visible=true topActivity=ComponentInfo{com.dragon.read/.Main}\n";
        write("stacks",root);write("next",desktop+firstPC);
        phone.Name="Xiaomi 14 Pro";
        var w=new Wizard();w.snapshot.Phones.Add(phone);
        w.win.WindowStartupLocation=WindowStartupLocation.Manual;w.win.Left=w.win.Top=-14000;w.win.ShowActivated=false;
        w.win.Show();w.ownerHandle=new System.Windows.Interop.WindowInteropHelper(w.win).Handle;w.Lock(false);w.started=true;w.Ready();
        try{
            WaitApps(w);
            AwaitTool(()=>w.activeTask!=null,"detect visible current app");
            w.ToggleAll();w.CheckForeground();
            Assert(w.activeTask==null&&!w.activityTick.IsEnabled,"no stale visible label or idle foreground polling when hidden");
            w.ToggleAll();
            AwaitTool(()=>w.activeTask!=null&&w.activityTick.IsEnabled,"boss shortcut brings back active app discovery");
            w.Draw("current-app");
            Assert(w.Find<Button>("DetachTask").IsEnabled&&w.win.FindName("ComputerInput")==null,"separate entry only while app is active");
            SoundSheetTest(w,phone,"");
            w.ChangeLanguage("en");w.Draw("current-app-en");
            Assert(w.selected.Info.Api==35&&w.selected.Info.Hid=="rw","same simulated phone after language change");
            SoundSheetTest(w,phone,"-en");
            w.ChangeLanguage("zh-CN");
            w.SetSound(phone,SoundRoute.PC);
            AwaitTool(()=>w.audio.Count==1&&w.audio[0].Ready,"audio-only startup");
            Assert(w.Projecting&&w.sessions.Count==0,"audio prevents update and does not project");
            var firstSound=w.audio[0];w.SetSound(phone,SoundRoute.PC);
            Assert(w.audio.Single()==firstSound,"one audio connection per phone");
            w.SetSound(phone,SoundRoute.Both);
            AwaitTool(()=>w.audio.Count==1&&w.audio[0].Ready,"switch live audio route");
            Assert(firstSound.Client==null&&w.audio[0].Route==SoundRoute.Both,"previous sound ended");
            w.activityTick.Stop();AwaitTool(()=>w.readingFocus.Count==0,"foreground settled");
            string shop=SampleDisplay(0,"com.jingdong.app.mall",45);
            string bank=SampleDisplay(0,"com.cmbchina.ccd.pluto.cmbActivity",46);
            string shopRoot=root.Replace("42","45").Replace("com.dragon.read","com.jingdong.app.mall");
            write("focus",shop);w.CheckForeground();
            AwaitTool(()=>w.activeTask!=null&&w.activeTask.Task==45&&w.Find<Button>("DetachTask").IsEnabled,"JD detected and eligible");
            Assert(w.Find<TextBlock>("CurrentApp").Text=="京东"&&w.Find<TextBlock>("DetachReason").Text=="","JD label on home");
            w.Note("",false);w.Draw("jd-home");
            w.ChangeLanguage("en");Spin(120);
            Assert(w.Find<TextBlock>("CurrentApp").Text=="JD.com","JD follows current language");
            using(var file=new StreamReader(Bridge.Resource("app-names.tsv"))){
                string line;
                while((line=file.ReadLine())!=null){
                    if(line.StartsWith("#"))continue;
                    var entry=line.Split('\t');
                    var translated=new PhoneTask(entry[0],45,0);
                    Assert(translated.Caption==entry[2]&&(translated.Policy==DetachPolicy.Allowed)==(entry[3]=="allow"),"English name and unchanged policy: "+entry[0]);
                }
            }
            foreach(var shortcut in AppLink.All)
                Assert(new PhoneTask(shortcut.Package,1,0).Caption==shortcut.Title,"English shortcut name "+shortcut.Package);
            w.Draw("jd-home-en");w.ChangeLanguage("zh-CN");
            w.activityTick.Stop();AwaitTool(()=>w.readingFocus.Count==0,"let JD foreground settle");
            write("focus",bank+"SSM_SECURE=0\n");
            OpenTest(w,"DetachTask");
            Assert(!File.Exists(Path.Combine(folder,"move"))&&w.sessions.Count==0&&w.Find<TextBlock>("HomeMessage").Text==L.T("Ui.Dock.BankBlocked"),"stale JD button cannot move a bank app");
            AwaitTool(()=>w.activeTask!=null&&w.activeTask.Task==46,"bank recognized on next sample");
            Assert(!w.Find<Button>("DetachTask").IsEnabled&&w.Find<TextBlock>("CurrentApp").Text=="掌上生活"&&
                w.Find<TextBlock>("DetachReason").Text==L.T("Ui.Dock.BankBlocked"),"bank-specific reason has priority over generic page protection");
            w.Note("",false);w.Draw("bank-blocked");
            w.ChangeLanguage("en");Spin(120);
            Assert(w.Find<TextBlock>("CurrentApp").Text=="CMB Life"&&w.Find<TextBlock>("DetachReason").Text==L.T("Ui.Dock.BankBlocked"),"translate bank message without changing policy");
            w.Draw("bank-blocked-en");w.ChangeLanguage("zh-CN");
            write("stacks",shopRoot);
            bool rejected=false;
            try{Foreground.CheckMove(phone,new PhoneTask("com.jingdong.app.mall",45,0));}
            catch(IOException e){rejected=e.Message==L.T("Ui.Dock.BankBlocked");}
            Assert(rejected,"second check blocks bank replacing foreground during window startup");
            OpenTest(w,"DetachTask");
            write("focus",SampleDisplay(0,"org.unlisted.reader",47));w.CheckForeground();
            AwaitTool(()=>w.activeTask!=null&&w.activeTask.Task==47,"unlisted package on foreground");
            Assert(!w.Find<Button>("DetachTask").IsEnabled&&w.Find<TextBlock>("DetachReason").Text==L.T("Ui.Dock.Unlisted"),"unknown package is blocked without being identified as a bank");
            OpenTest(w,"DetachTask");
            Assert(!File.Exists(Path.Combine(folder,"move"))&&w.sessions.Count==0,"disabled button never moves a blocked package");
            w.Draw("unlisted");
            write("stacks",root);
            foreach(string pkg in BlockedApps)TestBlockedApp(w,phone,folder,pkg);
            write("focus",first);w.CheckForeground();
            AwaitTool(()=>w.activeTask!=null&&w.activeTask.Task==42&&w.Find<Button>("DetachTask").IsEnabled,"known reader can still be detached");
            w.activityTick.Stop();AwaitTool(()=>w.readingFocus.Count==0,"foreground ready for changed task test");
            write("focus",second);
            OpenTest(w,"DetachTask");
            Assert(!File.Exists(Path.Combine(folder,"move"))&&w.sessions.Count==0,"late foreground switch does not move either app");
            write("focus",first);
            AwaitTool(()=>w.activeTask!=null&&w.activeTask.Task==42,"first task detected again");
            write("block-input","1");
            OpenTest(w,"DetachTask");
            Assert(w.sessions.Count==0&&!File.Exists(Path.Combine(folder,"move"))&&w.Find<TextBlock>("HomeMessage").Text==L.T("Ui.Dock.Permission"),"input restriction does not detach");
            File.Delete(Path.Combine(folder,"block-input"));
            AwaitTool(()=>w.activeTask!=null&&w.activeTask.Task==42,"reacquire after input restriction");
            write("fail-move","1");OpenTest(w,"DetachTask");
            Assert(w.sessions.Count==0&&w.Find<TextBlock>("HomeMessage").Text==L.T("Ui.Dock.MoveBlocked"),"system denial releases blank window");
            File.Delete(Path.Combine(folder,"fail-move"));
            AwaitTool(()=>w.activeTask!=null&&w.activeTask.Task==42,"reacquire after move restriction");
            OpenTest(w,"DetachTask");
            Assert(w.sessions.Count==1&&w.SessionFor(phone)==null&&w.sessions.Values.First().DisplayId==7,"independent task without mirroring phone");
            var book=w.sessions.Values.Single();
            Assert(ReadToolFixture(Path.Combine(folder,"move")).Contains("move-stack 42 7"),"move exact root without start-app");
            TestNavigation(w,book,folder);
            Assert(!w.Find<Button>("DetachTask").IsEnabled,"launcher has no separation action");
            write("focus",second+firstPC+"SSM_SECURE=0\nSSM_CLEAR=7\n");write("display","8");
            write("stacks",root.Replace("42","44").Replace("com.dragon.read","com.tencent.mobileqq"));
            write("next",desktop+firstPC+secondPC+"SSM_SECURE=0\nSSM_CLEAR=7\nSSM_CLEAR=8\n");
            AwaitTool(()=>w.activeTask!=null&&w.activeTask.Task==44&&w.Find<Button>("DetachTask").IsEnabled&&!w.busy,"second task on phone");
            Assert(w.Find<TextBlock>("CurrentApp").Text=="QQ"&&w.Find<TextBlock>("DetachReason").Text=="","a secure page alone does not change QQ eligibility");
            OpenTest(w,"DetachTask");
            if(w.sessions.Count!=2)Console.WriteLine("Second attach count="+w.sessions.Count+", notice="+w.Find<TextBlock>("HomeMessage").Text+
                ", displays="+string.Join(",",w.sessions.Values.Select(m=>m.DisplayId)));
            Assert(w.sessions.Count==2&&w.sessions.Values.Any(s=>s.DisplayId==8),"two independent tasks on one phone");
            Assert(ReadToolFixture(Path.Combine(folder,"move")).Contains("move-stack 44 8"),"move the verified QQ task to the new display");
            AwaitTool(()=>w.readingFocus.Count==0,"settle new app observation");
            Assert(!w.sessions.Values.Any(s=>s.Protected),"a protected physical screen cannot mask the detached app");
            OpenTest(w,"Cast");
            var main=w.SessionFor(phone);
            Assert(main!=null&&main.DisplayId==0&&w.sessions.Count==3&&!main.Independent&&w.audio.Count==1,"main projection plus two apps plus a single audio source");
            TestNavigation(w,main,folder);
            Assert(w.CanPower(main)&&!w.CanPower(book)&&!w.CanPower(null),"only a live main control session may change screen power");
            w.SwitchScreen(book);Spin(80);
            Assert(!book.SwitchingScreen&&main.ScreenOff==false&&main.ScreenRequest==0,"a detached power attempt never falls back to the active phone");
            write("mouse.txt","virtual\n1600\n600\nrelative\nno-nav\nauto");
            var legacy=new Wizard();
            Assert(!legacy.navigationEnabled&&legacy.useVirtual&&!legacy.localCursor&&legacy.baseDpi==1600&&legacy.targetDpi==600,"legacy settings retain DPI and navigation");
            w.ShowNavigation(false);w.ChooseMode(true);
            Assert(File.ReadAllLines(MouseFile).Length==5,"saving preferences omits removed input option");
            Assert(!new Wizard().navigationEnabled,"hidden navigation setting persists");
            w.ShowNavigation(true);w.ChooseMode(true);
            Assert(new Wizard().navigationEnabled,"navigation setting can be restored");
            w.ShowNavigation(false);Assert(w.sessions.Values.All(s=>s.Frame!=null&&!s.Frame.HasDock&&s.Frame.BackInTitle==s.Independent),"hide dock without dropping frames or detached Back");
            w.ShowNavigation(true);Assert(w.sessions.Values.All(s=>s.Frame.HasDock!=s.Independent),"restore existing bars");
            w.ChangeLanguage("en");Spin(150);w.Draw("projection-live-en"); w.ChangeLanguage("zh-CN");
            TestProtection(w,folder,desktop+firstPC+secondPC,book,main);
            foreach(string restricted in BlockedApps.Concat(new[]{"com.icbc"})){
                write("focus",shop+firstPC+secondPC);write("stacks",shopRoot);
                write("display","9");
                string shopPC=SampleDisplay(9,"com.jingdong.app.mall",45);
                write("next",desktop+firstPC+secondPC+shopPC);w.CheckForeground();
                AwaitTool(()=>w.activeTask!=null&&w.activeTask.Task==45&&w.Find<Button>("DetachTask").IsEnabled,"third app eligible");
                OpenTest(w,"DetachTask");
                AwaitTool(()=>w.sessions.Count==4&&!w.busy,"normal mirror plus 3 independent apps");
                var shopping=w.sessions.Values.Single(s=>s.DisplayId==9);
                shopping.Client.Refresh();
                Assert(shopping.Frame.Title.StartsWith("京东 · "),"JD window title uses caption");
                w.ChangeLanguage("en");Spin(150);shopping.Client.Refresh();
                Assert(shopping.Frame.Title.StartsWith("JD.com · "),"live English JD title");w.ChangeLanguage("zh-CN");
                write("focus",SampleDisplay(0,restricted,46)+firstPC+secondPC+shopPC);w.CheckForeground();
                AwaitTool(()=>w.activeTask!=null&&w.activeTask.Task==46&&!w.Find<Button>("DetachTask").IsEnabled,restricted+" on main display");
                Assert(!shopping.Returning&&w.sessions.Count==4,restricted+" on phone does not close other apps");
                var beforeRedirect=ReadToolFixture(Path.Combine(folder,"keys"));
                w.activityTick.Stop();AwaitTool(()=>w.readingFocus.Count==0,"settle before redirected Back");
                write("focus",desktop+firstPC+secondPC+SampleDisplay(9,restricted,45)+"SSM_SECURE=9\n");
                var back=w.NavigateDisplay(shopping,ProjectionHandle(shopping),4,()=>false,false);
                AwaitTool(()=>back.IsCompleted,"stale Back after redirect");
                Assert(!back.Result,"no Back to "+restricted);
                w.inTray=true;w.win.Hide();w.Lock(true);w.CheckForeground();
                AwaitTool(()=>shopping.Returning,restricted+" redirect blocked while in tray and home busy");
                w.Lock(false);w.inTray=false;w.win.Show();
                AwaitTool(()=>w.sessions.Count==3&&!w.sessions.Values.Contains(shopping),restricted+" redirect closes only affected detached window");
                Assert(w.sessions.Values.Contains(book)&&w.sessions.Values.Any(s=>s.DisplayId==8)&&w.SessionFor(phone)==main&&w.audio.Count==1&&
                    beforeRedirect==ReadToolFixture(Path.Combine(folder,"keys")),"no synthetic input to "+restricted+" or interference with other sessions");
            }
            write("focus",desktop+firstPC+secondPC);
            var unfocused=Foreground.Parse(desktop+secondPC+"Display: mDisplayId=7\nmFocusedApp=null\n");
            w.Observe(book,unfocused);w.Observe(book,unfocused);
            AwaitTool(()=>!book.CheckingEmpty,"cross-check task after two empty samples");
            Assert(!book.Returning&&w.CurrentSession(book),"loss of focus alone cannot close the app window");
            var wrong=Foreground.Parse(SampleDisplay(0,"com.other.app",99)+firstPC+secondPC);
            w.Observe(book,wrong);w.Observe(book,Foreground.Parse(first+firstPC+" showing=true\n"));
            Assert(!book.Returning,"unrelated foreground or lock screen never closes the detached task");
            w.ToggleAll();Spin(270);
            Assert(!IsWindowVisible(FrameHandle(book)),"boss shortcut hides navigation");
            w.ToggleAll();Spin(400);
            Assert(IsWindowVisible(FrameHandle(book)),"restore navigation");
            write("focus",first+secondPC);
            AwaitTool(()=>w.sessions.Count==2,"returning to phone closes one app");
            Assert(w.sessions.Values.Any(s=>s.DisplayId==8)&&w.SessionFor(phone)==main&&w.audio.Count==1,"return leaves other app, screen and audio intact");
            w.CloseProjection(main.Client);AwaitTool(()=>w.sessions.Count==1,"main closed independently");
            Assert(w.audio.Count==1,"audio-only playback survives video close");
            OpenTest(w,"Watch");Assert(w.SessionFor(phone)!=null&&w.SessionFor(phone).Frame.Buttons.Children.Count==0,"view only has no buttons");
            w.SessionFor(phone).Frame.CheckFrame();
            Assert(w.sessions.Values.All(s=>s.VideoDelay==55),"balanced video compensation on normal, detached and view-only sessions");
            var prior=w.audio.Single();
            w.SetSound(phone,SoundRoute.Both,new SoundProfile(PlaybackMode.Music,200,135));
            AwaitTool(()=>w.audio.Count==1&&w.audio[0].Ready,"apply new timing without changing route");
            Assert(prior.Client==null&&w.audio.Single().Profile.Audio==500&&w.VideoFor(phone)==0&&w.sessions.Count==2,"same-route tuning restarts audio only");
            var standardMusic=w.audio.Single();
            w.SetSound(phone,SoundRoute.Both,new SoundProfile(PlaybackMode.Music,1000,980,1000,1500));
            AwaitTool(()=>w.audio.Count==1&&w.audio[0].Ready,"change just the music level while playing");
            var higher=w.audio.Single();
            Assert(standardMusic.Client==null&&higher.Profile.Audio==1500&&w.VideoFor(phone)==0,"new music level changes only the audio stream");
            w.SetSound(phone,SoundRoute.Both,new SoundProfile(PlaybackMode.Video,1000,980,1500,1500));
            Assert(w.audio.Single()==higher&&w.VideoFor(phone)==1480&&w.sessions.Values.All(s=>s.VideoDelay==55),
                "equal audio targets keep the same stream and leave existing windows unchanged");
            w.SetSound(phone,SoundRoute.Both,new SoundProfile(PlaybackMode.Music,1000,980,1500,1500));
            CheckSoundReopen(w,phone);
            CheckDropout(w,phone);
            w.SetSound(phone,SoundRoute.Phone);Assert(w.audio.Count==0,"stop without affecting projection");
            write("audio-fail","1");w.SetSound(phone,SoundRoute.PC);
            AwaitTool(()=>w.audio.Count==0,"audio process failure resets UI");
            File.Delete(Path.Combine(folder,"audio-fail"));
            w.SetSound(phone,SoundRoute.PC);
            var other=new Phone{Id="192.0.2.17:40400",Info=new DeviceInfo{Api=33}};
            w.SetSound(other,SoundRoute.Both);
            Assert(w.audio.Count==2,"audio routes isolated by phone");
            w.CheckAudioDevices();Assert(w.audio.Count==1&&w.AudioFor(other)==null,"remove only disconnected device");
            var messaging=w.sessions.Values.Single(s=>s.DisplayId==8);
            write("focus",first+secondPC+"SSM_SECURE=8\n");w.CheckForeground();
            AwaitTool(()=>messaging.Protected,"the last detached app has its own notice");
            w.CloseProjection(messaging.Client);
            AwaitTool(()=>w.sessions.Count==1,"closing the protected window ends separation");
            Assert(w.SessionFor(phone)!=null&&w.audio.Count==1,"close leaves other projections and audio alone");
            w.CloseAllProjections();
            AwaitTool(()=>w.sessions.Count==0,"projection processes reaped");
            Assert(!w.Projecting&&w.audio.Count==0,"tray exit releases all audio");
            return 0;
        }finally{
            w.quit=true;w.CloseAllProjections();w.activityTick.Stop();w.watch.Stop();
            foreach(var session in w.sessions.Values)Bridge.StopClient(session.Client);
            w.win.Close();
        }
    }
    static System.Net.Sockets.TcpClient MockStream(System.Net.Sockets.TcpListener listener,int n,bool first){
        if(listener==null)return new System.Net.Sockets.TcpClient("127.0.0.1",n);
        if(!listener.Server.Poll(10000000,System.Net.Sockets.SelectMode.SelectRead))throw new IOException("forward timeout");
        var socket=listener.AcceptTcpClient();
        if(first)socket.GetStream().WriteByte(0);
        else listener.Stop();
        return socket;
    }
    // Run the real, hash-checked 5.1 client against a local ADB stand-in.
    // Protocol headers and optional synthetic frames. No user media or physical device.
    static int MockScrcpyDevice(string[] args){
        string cmd=string.Join(" ",args);
        string port=Path.Combine(dir,"local-port");
        if(args.Contains("devices"))Console.WriteLine("List of devices attached\n192.0.2.16:40400 device product:test model:Fixture device:test transport_id:1\n");
        if(args.Contains("reverse")&&args.Last().StartsWith("tcp:"))File.WriteAllText(port,args.Last().Substring(4));
        if(args.Contains("forward")&&!args.Contains("--remove"))File.WriteAllText(port,args.Single(a=>a.StartsWith("tcp:")).Substring(4));
        if(args.Contains("app_process")){
            File.WriteAllText(Path.Combine(dir,"options"),cmd);
            int n=int.Parse(File.ReadAllText(port));
            bool audioOnly=cmd.Contains("video=false");
            System.Net.Sockets.TcpListener listener=null;
            if(cmd.Contains("tunnel_forward=true")){
                listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,n);
                listener.Start();
            }
            using(var s=MockStream(listener,n,true))
            using(var c=audioOnly?null:MockStream(listener,n,false)){
                var wire=s.GetStream();var meta=new byte[64];meta[0]=65;
                wire.Write(meta,0,64);
                if(audioOnly){
                    wire.Write(new byte[]{0,114,97,119},0,4);
                    if(File.ReadAllText(Path.Combine(dir,"native-fixture"))=="sound"){
                        s.NoDelay=true;SendSilentAudio(wire);return 0;
                    }
                }
                else{
                    if(cmd.Contains("new_display="))Console.WriteLine("[server] INFO: New display: 1080x2400/420 (id=17)");
                    wire.Write(Encoding.ASCII.GetBytes("h264"),0,4);
                    if(File.ReadAllText(Path.Combine(dir,"native-fixture"))=="render"){
                        try{RenderFixture(wire,c);}catch(IOException){}
                        return 0;
                    }
                }
                Console.Out.Flush();wire.Flush();Thread.Sleep(1400);
            }
        }
        return 0;
    }
    static int NativeToolTests(){
        var phone=new Phone{Id="192.0.2.16:40400",Info=new DeviceInfo{Api=33}};
        Bridge.Bin=Path.Combine(dir,"native-"+Guid.NewGuid().ToString("N"));Bridge.PrepareFiles();
        File.Copy(typeof(Wizard).Assembly.Location,Path.Combine(Bridge.Bin,"adb.exe"));
        File.WriteAllText(Path.Combine(Bridge.Bin,"native-fixture"),"1");
        foreach(var info in new[]{Bridge.IndependentInfo(phone,"Independent"),Bridge.AudioInfo(phone,SoundRoute.PC),
            Bridge.AudioInfo(phone,SoundRoute.Both),Bridge.MirrorInfo(phone,null,true,"Main",true,0.5,true)}){
            var file=Path.Combine(Bridge.Bin,"options");if(File.Exists(file))File.Delete(file);
            info.RedirectStandardError=info.RedirectStandardOutput=true;
            info.EnvironmentVariables["SDL_AUDIODRIVER"]="dummy";
            info.EnvironmentVariables["SDL_AUDIO_DRIVER"]="dummy";
            info.EnvironmentVariables["ADB_SERVER_SOCKET"]="tcp:127.0.0.1:1";
            Assert(info.EnvironmentVariables["ADB"]==Path.Combine(Bridge.Bin,"adb.exe"),"native CLI bound to local stand-in");
            using(var p=Process.Start(info)){
                var output=new StringBuilder();
                bool gotDisplay=false,gotAudio=false;
                DataReceivedEventHandler logLine=delegate(object sender,DataReceivedEventArgs e){
                    if(e.Data==null)return;
                    lock(output){
                        output.AppendLine(e.Data);
                        if(!p.HasExited&&e.Data.Contains("Decoder 'audio':"))gotAudio=true;
                    }
                };
                p.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e){
                    if(!p.HasExited&&Foreground.NewDisplay(e.Data)==17)gotDisplay=true;
                    logLine(sender,e);
                };
                p.ErrorDataReceived+=logLine;
                p.BeginOutputReadLine();p.BeginErrorReadLine();
                if(!p.WaitForExit(11000))Bridge.StopClient(p);
                p.WaitForExit();
                string log=output.ToString();
                if(!File.Exists(file))Console.WriteLine(log);
                Assert(File.Exists(file),"shipped client accepts "+info.Arguments);
                string flags=File.ReadAllText(file);
                if(info.Arguments.Contains("--no-window")){
                    if(!log.Contains("Decoder 'audio':"))Console.WriteLine(log);
                    Assert(flags.Contains("video=false")&&flags.Contains("control=false")&&flags.Contains("audio_codec=raw")&&
                        flags.Contains("audio_dup=true")==info.Arguments.Contains("--audio-dup")&&gotAudio,"real audio-only decoder handshake before client exits");
                }else if(info.Arguments.Contains("--new-display")){
                    Assert(flags.Contains("display_ime_policy=local")&&flags.Contains("vd_destroy_content=false")&&
                        flags.Contains("new_display=")&&!flags.Contains("start_app")&&gotDisplay,"standalone display ID on stdout while client is alive, plus return-on-close");
                }else Assert(flags.Contains("audio=false")&&flags.Contains("clipboard_autosync=false"),"official client accepts SDK keyboard");
            }
        }
        return 0;
    }
}
