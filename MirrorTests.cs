using System.Linq;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Interop;

internal partial class Wizard {
    sealed partial class MirrorWindow {
        internal void CheckFrame(){
            string id=session.Independent?"app":session.Control?"mirror":"view";
            Assert(Connected&&Handle!=video&&Window.GetWindow(Buttons)==window,id+" video embedded");
            Assert(session.Independent==BackInTitle&&HasDock==(!session.Independent&&session.Control),id+" correct controls");
            Assert((power!=null)==app.CanPower(session)&&app.CanPower(session)==(session.Control&&!session.Independent),id+" power permission");
            Assert(IsWindowVisible(Handle)&&GetWindow(Handle,4)==IntPtr.Zero,id+" independent top-level frame");
            if(!app.CanPower(session)){
                Assert(!app.ScreenShortcut(session,false)&&!app.ScreenShortcut(session,true),id+" no power shortcut");
                app.SwitchScreen(session);Assert(session.ScreenRequest==0,id+" cannot dispatch power");
            }
            for(int i=1;i<=2;i++){
                theme=i;ApplyTheme();OpenMenu();Spin(110);
                Assert(MenuOpen&&AutomationProperties.GetName(immersion)==L.T("Ui.Frame.Enter")&&
                    ((SolidColorBrush)window.Background).Color.ToString()==(i==1?"#FFF2F6F7":"#FF232A30"),id+" themed menu");
                Save((FrameworkElement)window.Content,"frame-"+id+"-"+i);
                Save(Part<Grid>("MenuCanvas"),"frame-"+id+"-menu-"+i);
                Save(head,"title-"+id+"-"+i);
                DismissMenu();
            }
            Assert(pin==Part<Button>("Pin")&&pin.IsVisible&&Part<StackPanel>("Actions").Children.IndexOf(pin)+1==
                Part<StackPanel>("Actions").Children.IndexOf(Part<Button>("More")),id+" pin lives beside More in the title bar");
            bool pinned=IsPinned(Handle);
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Spin(40);
            Assert(IsPinned(Handle)!=pinned&&IsPinned(Handle)!=IsPinned(video),id+" pins frame only");
            Assert(pin.ToolTip.ToString()==L.T(pinned?"Ui.Frame.Pin":"Ui.Frame.Unpin")&&pin.Background==(pinned?Brushes.Transparent:Paint("FrameSelected")),id+" pinned state in the title");
            Save(head,"title-"+id+"-pinned");
            if(id=="mirror"&&!pinned){
                var original=L.Choice;var caption=heading;var device=model;
                try{
                    L.Select("en");SetTitle(L.T("Ui.Wizard.MirrorControl"),device);Relabel();
                    head.UpdateLayout();
                    Save(head,"title-mirror-pinned-en");
                }finally{L.Select(original);SetTitle(caption,device);Relabel();}
            }
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Spin(40);
            Assert(IsPinned(Handle)==pinned,id+" unpin");
            var client=session.Client.Id;
            OpenMenu();Spin(60);immersion.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Spin(70);
            Assert(immersive&&!MenuOpen&&TitleVisible&&!DockVisible&&hintText!=null,id+" enters immersion with escape hint");
            hover.Stop();ClearHint();Spin(70);
            Assert(!TitleVisible&&!DockVisible&&frameX==0&&frameY==0,id+" immersion has no reserved bars or border");
            Bounds before,after;GetWindowRect(video,out before);
            RevealEdges(300,300,-1);GetWindowRect(video,out after);
            Assert(SameArea(before,after),id+" resize edge has no effect on pointer coordinates");
            RevealEdges(2,540);Spin(70);GetWindowRect(video,out after);
            Assert(TitleVisible&&!DockVisible&&SameArea(before,after),id+" reveal title without shifting video");
            OpenMenu();Spin(60);
            Assert(MenuOpen&&AutomationProperties.GetName(immersion)==L.T("Ui.Frame.Leave"),id+" immersion has menu exit");
            DismissMenu();keepTop=DateTime.MinValue;
            RevealEdges(540,3);Spin(70);GetWindowRect(video,out after);
            Assert(!TitleVisible&&DockVisible==HasDock&&SameArea(before,after),id+" only phone navigates at bottom, no scale change");
            keepBottom=DateTime.MinValue;RevealEdges(300,300);
            Assert(!TitleVisible&&!DockVisible,id+" hides bars away from edges");
            var f11=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,source,Environment.TickCount,System.Windows.Input.Key.F11){
                RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent
            };
            window.RaiseEvent(f11);Spin(100);
            Assert(f11.Handled,id+" handles F11 locally");
            Assert(!immersive&&TitleVisible&&Connected&&client==session.Client.Id&&!hover.IsEnabled,id+" exit preserves renderer");
            CheckCustomKeys(id);
            theme=0;ApplyTheme();
        }
        void CheckCustomKeys(string id){
            var old=app.immersiveKey;
            var disabled=app.hideKey.Switch(false);
            Func<System.Windows.Input.Key,bool> press=k=>{
                var e=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,source,Environment.TickCount,k){
                    RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
                window.RaiseEvent(e);return e.Handled;
            };
            Assert(app.SaveShortcuts(disabled,new Shortcut(0,0x76))==null,id+" save shortcut while open");
            Assert(!press(System.Windows.Input.Key.F11)&&!immersive&&press(System.Windows.Input.Key.F7)&&immersive,id+" remap F11 to F7 immediately");
            Assert(hintText.Contains("F7")&&app.sessions.Values.Where(s=>s.Frame!=null).All(s=>s.Frame.Part<Button>("More").ToolTip.ToString().Contains("F7")),id+" current shortcut on every frame");
            hover.Stop();ClearHint();RevealEdges(2,540);Spin(50);
            bool pinned=IsPinned(Handle);
            LocaleClick(pin);
            Assert(immersion!=null&&pin.IsVisible&&IsPinned(Handle)!=pinned&&immersive,id+" pin from immersive title");
            LocaleClick(pin);
            OpenMenu();Spin(80);
            Assert(AutomationProperties.GetAcceleratorKey(immersion)=="F7",id+" new accelerator in open menu");
            Assert(app.SaveShortcuts(disabled,new Shortcut(7,0x22))==null,id+" change to three modifiers");
            Spin(60);
            Assert(AutomationProperties.GetAcceleratorKey(immersion)=="Ctrl+Alt+Shift+PgDn"&&
                Part<Border>("MenuSurface").ActualWidth>275,id+" long shortcut fits the menu");
            Save(Part<Grid>("MenuCanvas"),"keys-"+id+"-long");
            Assert(app.SaveShortcuts(disabled,old.Switch(false))==null,id+" turn off window shortcut");
            Assert(AutomationProperties.GetAcceleratorKey(immersion)==""&&!press(System.Windows.Input.Key.F11)&&immersive,id+" no stale disabled accelerator");
            LocaleClick(immersion);Spin(60);
            Assert(!immersive&&Connected,id+" menu still works without shortcut");
            Assert(app.SaveShortcuts(disabled,old)==null,id+" restore F11");
        }
        internal void CheckPinnedCaption(string locale){
            Assert(pin.ToolTip.ToString()==L.T("Ui.Frame.Unpin")&&IsPinned(Handle),locale+" pin state follows the home button");
            head.UpdateLayout();Save(head,"title-compact-"+locale);
        }
        static bool SameArea(Bounds a,Bounds b){
            return a.Left==b.Left&&a.Top==b.Top&&a.Right==b.Right&&a.Bottom==b.Bottom;
        }
    }

    // Two single-colour H.264 IDRs, 288x512 and 512x288 (no user data).
    // Exercise the actual SDL renderers with a loopback mock, never a phone.
    static void RenderFixture(System.IO.Stream video,System.Net.Sockets.TcpClient client){
        var initial=Convert.FromBase64String("AAAAAWdkABWstAkCDYCIAAADAAgAAAMBlHixdQAAAAFo7wOcsAAAAWWIhAS/fIGwUJ/gaXZcdrpgy6K5V2/Yj1WauyKP8T39CfrgKKR1RWyGFoujgKEUadgAAGIDCEe9XkdQFb79AAADAAADAAADAAADAAADAAAEtQ==");
        var rotated=Convert.FromBase64String("AAAAAWdkABWstAQBLYCIAAADAAgAAAMBlHixdQAAAAFo7wOcsAAAAWWIhAS/fIGwUJ/gaXZcdrpgy6K5V2/Yj1WauyKP8T39CfrgAAADAAADAH6CVyt8UUHrBITuAAAEjMAJMOcjRpGMbRupS1EwhDlAAAAJqQ==");
        var controls=client.GetStream();
        string capture=System.IO.Path.Combine(dir,"wire");
        var read=new byte[4096];
        bool landscape=false;
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        for(int i=0;i<280;i++){
            if(client.Client.Poll(0,System.Net.Sockets.SelectMode.SelectRead)&&client.Available==0)break;
            long sent=System.Diagnostics.Stopwatch.GetTimestamp();
            bool rotate=System.IO.File.Exists(System.IO.Path.Combine(dir,"landscape"));
            if(i==0||landscape!=rotate){
                landscape=rotate;
                if(landscape)System.IO.File.WriteAllText(System.IO.Path.Combine(dir,"first-rotated-pts"),sent.ToString());
                var session=new byte[]{128,0,0,0,0,0,1,32,0,0,2,0};
                if(landscape){session[6]=2;session[7]=0;session[10]=1;session[11]=32;}
                video.Write(session,0,session.Length);
            }
            var frame=landscape?rotated:initial;
            var packet=new byte[]{32,0,0,0,0,0,0,0,0,0,0,(byte)frame.Length};
            int pts=(int)(elapsed.ElapsedTicks*1000000L/System.Diagnostics.Stopwatch.Frequency);
            for(int b=0;b<4;b++)packet[7-b]=(byte)(pts>>(8*b));
            video.Write(packet,0,packet.Length);video.Write(frame,0,frame.Length);
            if(client.Available!=0){
                int n=controls.Read(read,0,read.Length);
                using(var trace=new System.IO.FileStream(capture,System.IO.FileMode.Append,System.IO.FileAccess.Write,System.IO.FileShare.ReadWrite))trace.Write(read,0,n);
                if(n==2&&read[0]==10){
                    Console.WriteLine("[server] INFO: Device display turned "+(read[1]==0?"off":"on"));
                    Console.Out.Flush();
                }
            }
            System.Threading.Thread.Sleep(55);
        }
    }
    static int NativeWindowTests(bool measure){
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var phone=new Phone{Id="192.0.2.16:40400",Name="Android",Info=new DeviceInfo{Api=33}};
        var w=new Wizard();w.snapshot.Phones.Add(phone);w.selected=phone;
        string folder=Bridge.Bin=System.IO.Path.Combine(dir,"render-"+Guid.NewGuid().ToString("N"));
        Bridge.PrepareFiles();
        Func<string,string> file=name=>System.IO.Path.Combine(folder,name);
        System.IO.File.Copy(typeof(Wizard).Assembly.Location,file("adb.exe"));
        System.IO.File.WriteAllText(file("native-fixture"),"render");
        foreach(int delay in measure?new[]{0,55,135,300,480,980,1480,1980,2980,5000}:new[]{55,135,0}){
            bool isolated=delay==135||delay==980||delay==2980;
            bool relative=!measure&&delay==0;
            System.IO.File.WriteAllBytes(file("wire"),new byte[0]);
            if(System.IO.File.Exists(file("landscape")))System.IO.File.Delete(file("landscape"));
            var info=isolated?Bridge.IndependentInfo(phone,"Reading",delay):Bridge.MirrorInfo(phone,null,true,"Screen",true,.5,!relative,delay);
            Assert(delay==0?!info.Arguments.Contains("--video-buffer="):info.Arguments.Contains("--video-buffer="+delay+" "),"native video delay "+delay);
            Assert(info.EnvironmentVariables["ADB"]==file("adb.exe"),"render test uses private stand-in");
            Assert(info.Arguments.Contains("--window-borderless")&&info.Arguments.Contains("--shortcut-mod=lalt "),"SDL starts with host-managed chrome and shortcut modifier");
            info.EnvironmentVariables["ADB_SERVER_SOCKET"]="tcp:127.0.0.1:1";
            info.EnvironmentVariables["SDL_WINDOW_ACTIVATE_WHEN_SHOWN"]="0";
            info.RedirectStandardError=info.RedirectStandardOutput=true;
            var tunnel=isolated?null:new InputTunnel(info,!relative,0);
            Assert(System.IO.Path.GetFileName(info.FileName)=="scrcpy.exe"&&info.Arguments.Contains("--tunnel-port=")!=isolated,
                "stock client, dedicated input only on main display");
            var process=new System.Diagnostics.Process{StartInfo=info};
            process.ErrorDataReceived+=delegate(object sender,System.Diagnostics.DataReceivedEventArgs e){if(e.Data!=null)Console.WriteLine(e.Data);};
            process.Start();if(tunnel!=null)tunnel.Attach(process);process.BeginErrorReadLine();
            try{
                if(isolated)process.BeginOutputReadLine();
                AwaitTool(()=>{process.Refresh();return process.HasExited||process.MainWindowHandle!=IntPtr.Zero;},"ready to host SDL",8000);
                Assert(!process.HasExited,"render fixture decodes on shipped binary");
                var task=isolated?new PhoneTask("com.dragon.read",42,0):null;
                w.RegisterMirror(phone,process,null,true,false,task,isolated?17:0,delay,tunnel);
                w.activityTick.Stop();w.watch.Stop();
                var session=w.sessions.Values.Single();
                var host=session.Frame;
                Spin(250);
                Assert(host!=null&&host.Connected,"embedded native renderer "+isolated);
                if(measure)Spin(500);
                else if(relative){
                    var frames=System.IO.File.ReadAllBytes(file("wire"));
                    var devices=new System.Collections.Generic.List<int>();
                    for(int p=0;p<frames.Length;){
                        int n=ScrcpyControl.Length(frames,p,frames.Length-p);
                        if(n==0)throw new Exception("incomplete HID setup");
                        if(frames[p]==12)devices.Add(ScrcpyControl.U16(frames,p+1));
                        p+=n;
                    }
                    Assert(devices.Contains(1)&&devices.Contains(2)&&info.EnvironmentVariables["SDL_MOUSE_RELATIVE_SPEED_SCALE"]=="0.5",
                        "official relative mouse and keyboard registered with requested DPI scale");
                }else host.CheckNative(file("wire"));
                System.IO.File.WriteAllText(file("landscape"),"");
                var wait=System.Diagnostics.Stopwatch.StartNew();
                Bounds r;
                while(wait.ElapsedMilliseconds<3600+delay&&(!GetClientRect(session.Video,out r)||r.Right<=r.Bottom))Spin(4);
                long shown=System.Diagnostics.Stopwatch.GetTimestamp();
                Assert(GetClientRect(session.Video,out r)&&r.Right>r.Bottom,"native rotate to landscape");
                long sent=long.Parse(System.IO.File.ReadAllText(file("first-rotated-pts")));
                double ms=(shown-sent)*1000.0/System.Diagnostics.Stopwatch.Frequency;
                Console.WriteLine("Video delay {0} ms, observed orientation change after {1:F1} ms",delay,ms);
                if(measure&&delay>=480)Assert(ms>=delay-150&&ms<delay+600,"native video tracks requested delay "+delay);
                var screen=FrameHandle(session);
                // SDL resizes on a separate process before Windows queues the event on the UI thread.
                AwaitTool(()=>{Bounds box;return GetClientRect(screen,out box)&&box.Right>box.Bottom;},"host follows renderer rotation",2000);
                PostMessage(screen,0x10,IntPtr.Zero,IntPtr.Zero);
                AwaitTool(()=>process.HasExited,"host closes only its SDL client",4500);
                w.PruneSessions();
                Assert(w.sessions.Count==0&&!IsWindowVisible(screen),"no orphan host after native shutdown");
            }finally{
                w.CloseAllProjections();
                Bridge.StopClient(process);
                if(tunnel!=null)tunnel.Dispose();
                w.PruneSessions();
            }
        }
        return 0;
    }

    sealed partial class MirrorWindow {
        public void CheckNative(string wire){
            Func<byte[]> log=()=>System.IO.File.ReadAllBytes(wire);
            Bounds r;GetClientRect(video,out r);
            Assert(Math.Abs((double)r.Right/r.Bottom-.5625)<.015,"portrait SDL viewport");
            int start=log().Length;
            if(!session.Independent)Assert(start>10&&log()[0]==12&&System.Text.Encoding.ASCII.GetString(log(),8,9)=="SSM Touch","digitizer delivered to test device");
            if(session.Independent){
                app.SwitchScreen(session);Spin(100);
                Assert(log().Length==start&&!app.ScreenShortcut(session,false)&&power==null,"independent native window has no power path");
            }else{
                power.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Spin(320);
                Assert(log().Skip(start).SequenceEqual(new byte[]{10,0}),"one real display-off command routed to main");
                WaitScreen(app,true);
                power.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Spin(320);
                Assert(log().Skip(start).SequenceEqual(new byte[]{10,0,10,1}),"one real wake command routed to main");
                WaitScreen(app,false);
            }
            ToggleImmersive();ClearHint();hover.Stop();Spin(120);
            var pos=new IntPtr((r.Right/2)|((r.Bottom/2)<<16));
            start=log().Length;
            PostMessage(video,0x200,IntPtr.Zero,pos);
            PostMessage(video,0x201,new IntPtr(1),pos);
            PostMessage(video,0x202,IntPtr.Zero,pos);
            Spin(360);
            var sent=log().Skip(start).ToArray();
            Assert(sent.Length>=16&&sent[0]==(session.Independent?2:13),"mouse input reaches renderer in immersion");
            if(session.Independent)Assert(sent.Length==64&&sent[13]==144&&sent[16]==1&&sent[17]==0,"SDK click is at the centre of the video");
            else Assert(Math.Abs(BitConverter.ToUInt16(sent,7)-16384)<190&&Math.Abs(BitConverter.ToUInt16(sent,9)-16384)<190,
                "virtual touch stays at the centre of the video");
            if(!session.Independent){
                start=log().Length;
                PostMessage(video,0x200,IntPtr.Zero,pos);
                PostMessage(video,0x201,new IntPtr(1),pos);
                for(int i=1;i<=40;i++){
                    var drag=new IntPtr(r.Right/2|((r.Bottom/2-i*2)<<16));
                    PostMessage(video,0x200,new IntPtr(1),drag);
                    if(i%5==0)Spin(6);
                }
                var end=new IntPtr(r.Right/2|((r.Bottom/2-80)<<16));
                PostMessage(video,0x202,IntPtr.Zero,end);
                Spin(280);
                var swipe=log().Skip(start).ToArray();
                Assert(swipe.Length>=36&&swipe.Length%12==0&&swipe[5]==1&&swipe[swipe.Length-7]==0&&
                    BitConverter.ToUInt16(swipe,9)>BitConverter.ToUInt16(swipe,swipe.Length-3),
                    "stock SDL drag ends at last position and releases");
                start=log().Length;
                PostMessage(video,0x200,IntPtr.Zero,pos);
                PostMessage(video,0x020A,new IntPtr(-120<<16),pos);
                Spin(420);
                var wheel=log().Skip(start).ToArray();
                Assert(wheel.Length==144&&wheel[5]==1&&wheel[137]==0&&
                    BitConverter.ToUInt16(wheel,9)-BitConverter.ToUInt16(wheel,129)==4400,
                    "stock SDL wheel advances a complete swipe then releases");
                start=log().Length;
                PostMessage(video,0x200,IntPtr.Zero,pos);
                PostMessage(video,0x201,new IntPtr(1),pos);
                Spin(160);
                session.ReleasePointer();Spin(180);
                PostMessage(video,0x202,IntPtr.Zero,pos);
                Spin(140);
                var lost=log().Skip(start).ToArray();
                Assert(lost.Length==24&&lost[5]==1&&lost[17]==0,"cancel releases once, ignoring later SDL mouse-up");
            }
            ToggleImmersive();
        }
    }
}
