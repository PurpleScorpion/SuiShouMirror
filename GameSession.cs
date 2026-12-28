using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;
using Forms=System.Windows.Forms;

// DispatcherTimer can turn each short delay into a full Windows timer tick.
// Wait off the input thread, without changing the system timer resolution.
static class StickTimer {
    const uint HighResolution=2,ModifyAndWait=0x00100002;
    [DllImport("kernel32.dll",EntryPoint="CreateWaitableTimerExW")]
    static extern SafeWaitHandle CreateWaitableTimerEx(IntPtr attributes,IntPtr name,uint flags,uint access);
    [DllImport("kernel32.dll")]
    static extern bool SetWaitableTimer(SafeWaitHandle timer,ref long due,int period,IntPtr callback,IntPtr state,bool resume);
    [DllImport("kernel32.dll")]
    static extern uint WaitForSingleObject(SafeWaitHandle timer,uint timeout);

    internal static SafeWaitHandle NewTimer(){
        return CreateWaitableTimerEx(IntPtr.Zero,IntPtr.Zero,HighResolution,ModifyAndWait);
    }
    internal static bool Arm(SafeWaitHandle timer,long ticks){
        long due=-Math.Max(1,ticks);
        return !timer.IsInvalid&&SetWaitableTimer(timer,ref due,0,IntPtr.Zero,IntPtr.Zero,false);
    }
    public static void After(Dispatcher ui,int milliseconds,Action step){
        var clock=System.Diagnostics.Stopwatch.StartNew();
        Task.Run(delegate{
            using(var timer=NewTimer()){
                long due=clock.Elapsed.Ticks-milliseconds*TimeSpan.TicksPerMillisecond;
                if(due<0){
                    if(Arm(timer,-due))
                        WaitForSingleObject(timer,(uint)milliseconds+10);
                    else // Older Windows builds lack high-resolution waitable timers.
                        System.Threading.Thread.Sleep((int)Math.Ceiling(-due/(double)TimeSpan.TicksPerMillisecond));
                }
            }
            // Process queued key releases first. Only the dispatcher may access GamePad or send input.
            if(!ui.HasShutdownStarted)ui.BeginInvoke(DispatcherPriority.Background,step);
        });
    }
}

internal partial class Wizard {
    [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr hwnd,ref System.Drawing.Point p);
    static string GameFile {get{return Path.Combine(Path.GetDirectoryName(memoryPath),Profile.LayoutFile);}}
    GameBook gameDraft;
    static GameBook SavedGames(){
        if(File.Exists(GameFile))return GameBook.Load(GameFile);
        string folder=Path.GetDirectoryName(memoryPath);
        string previous=Path.Combine(folder,"game-layouts.v2");
        if(File.Exists(previous))return GameBook.Load(previous);
        string legacy=Path.Combine(folder,"game-layouts.v1");
        var initial=GameBook.Load(legacy);initial.AddReading();return initial;
    }
    async void EditGames(){
        if(busy)return;
        var phone=selected;
        var session=SessionFor(phone);
        bool ready=session!=null&&session.Control&&!session.WaitingForWindow;
        string target=ready?L.T("Ui.GameSession.Mirroring")+Model(phone):null;
        try{
            var library=gameDraft??SavedGames();
            if(session!=null&&session.Game==null&&session.App!=null&&gameDraft==null){
                string appName=session.App.Key=="Novel"?"番茄小说":session.App.Key=="Genshin"?"原神":null;
                var match=library.Items.Find(l=>l.Name==appName);
                if(match!=null)library.Current=match;
            }
            var editor=new LayoutEditor(library,GameFile,target,
                phone==null||phone.Info.Blocked?null:(Func<BitmapSource>)(()=>GameChannel.Capture(phone)),gameDraft!=null);
            editor.Dialog.Owner=win;
            if(session!=null&&session.Game!=null)editor.Running(session.Game.Layout.Name);
            editor.Dialog.ShowDialog();
            gameDraft=editor.HasDraft?library:null;
            if(!ready||!CurrentSession(session))return;
            if(editor.Stop){EndGame(session);return;}
            var layout=editor.Apply;
            if(layout==null)return;
            var conflict=(hotId!=0?MappedShortcut(hideKey,layout):null)??MappedShortcut(immersiveKey,layout);
            if(conflict!=null){Note(conflict);return;}
            if(session.Virtual&&!session.Local&&!session.Fallback){
                Note(L.T("Ui.GameSession.CompatibilityModeLocksTheCursorIn"));return;
            }
            Lock(true);
            try{
                Note(L.T("Ui.GameSession.OpeningASeparateTouchChannel"),false);
                var window=ProjectionHandle(session);Bounds client;
                bool portrait=window!=IntPtr.Zero&&!IsZoomed(FrameHandle(session))&&GetClientRect(window,out client)&&client.Bottom>0?
                    client.Right<client.Bottom:layout.Portrait;
                var channel=await Task.Run(()=>GameChannel.Connect(phone,portrait));
                if(!CurrentSession(session)||concealed||session!=SessionFor(phone)){channel.Dispose();return;}
                var h=ProjectionHandle(session);
                if(h==IntPtr.Zero){channel.Dispose();Note(L.T("Ui.GameSession.MirrorWindowClosed"));return;}
                EndGame(session);
                TrackMirror(session.Client);
                try{
                    session.ReleasePointer();
                    session.Game=new GameInput(this,session,h,layout,channel);
                    session.Game.Start();
                    if(session.Frame!=null)session.Frame.Sync();
                }catch{EndGame(session);channel.Dispose();throw;}
                ModeBar();Note(ModeHint(),false);
            }finally{Lock(false);}
        }catch(Exception e){Note(e.Message);}
    }
    void EndGame(Projection s,string error=null){
        if(s==null||s.Game==null)return;
        var input=s.Game;s.Game=null;input.Dispose();
        if(s.Frame!=null&&!s.Returning)s.Frame.Sync();
        if(!closed&&!quit&&page==3){
            ModeBar();Note(error??L.T("Ui.GameSession.MappingStoppedNormalMirrorControlsRestored"),error!=null);
        }
    }
    // An owned transparent client surface receives input only while this projection has focus.
    // Never register global controls, change scrcpy's executable or intercept unrelated windows.
    sealed class GameInput:IDisposable {
        public readonly GameLayout Layout;
        readonly Wizard app;
        readonly Projection session;
        readonly GameChannel channel;
        readonly IntPtr owner;
        readonly GamePad pad;
        readonly Window layer;
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(24)};
        IntPtr handle;
        readonly Canvas labels=new Canvas{IsHitTestVisible=false};
        readonly TextBlock tip=Txt("",13,"DEFFF0BC",true);
        readonly Border banner=new Border{Background=C("78251F15"),IsHitTestVisible=false,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,
            Margin=new Thickness(5,5,5,0),Padding=new Thickness(9,2,9,2),CornerRadius=new CornerRadius(7)};
        bool closed,look,drag,releasing;
        int altMask;
        bool Captured {get{return look&&altMask==0;}}
        int left,top,width,height,clipTop;
        internal bool CanReveal(IntPtr hit){return hit==handle&&!Captured&&!closed;}
        // The transparent touch surface uses full-video coordinates. Clip its
        // top hit area when the transient title bar is above the picture.
        internal void ClipTitle(){
            if(closed||handle==IntPtr.Zero||width<1||height<1)return;
            int trim=session.Frame==null?0:session.Frame.CoveredTop(top,height);
            if(clipTop==trim&&trim==0)return;
            clipTop=trim;
            if(trim==0){layer.Clip=null;return;}
            double dpi=HwndSource.FromHwnd(handle).CompositionTarget.TransformToDevice.M11;
            var area=new Rect(0,trim/dpi,width/dpi,(height-trim)/dpi);
            if(layer.Clip==null||layer.Clip.Bounds!=area)layer.Clip=new System.Windows.Media.RectangleGeometry(area);
        }
        DateTime lastLook;
        public GameInput(Wizard w,Projection s,IntPtr h,GameLayout map,GameChannel wire){
            app=w;session=s;owner=h;Layout=map;channel=wire;
            pad=new GamePad(map,wire.Width,wire.Height,wire.Send,ScheduleStick);
            layer=new Window{WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
                ShowInTaskbar=false,Background=C("01000000"),ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,
                Title=L.T("Ui.GameSession.KeyMapping")+map.DisplayName,Width=1,Height=1,Left=-12000,Top=-12000,Focusable=true};
            tip.TextWrapping=TextWrapping.Wrap;
            tip.TextAlignment=TextAlignment.Center;
            tip.Effect=new System.Windows.Media.Effects.DropShadowEffect{ShadowDepth=1,BlurRadius=2,Opacity=.55,Direction=270};
            banner.Child=tip;
            var surface=new Grid();
            surface.Children.Add(labels);surface.Children.Add(banner);layer.Content=surface;layer.FontFamily=L.Font;
            labels.Visibility=Visibility.Collapsed;layer.SizeChanged+=delegate{Hints();};
            InputMethod.SetIsInputMethodEnabled(layer,false);
            UpdateStrip();
            layer.PreviewKeyDown+=(sender,e)=>KeyEvent(e,true);
            layer.PreviewKeyUp+=(sender,e)=>KeyEvent(e,false);
            layer.MouseDown+=(sender,e)=>MouseButtonEvent(e,true);
            layer.MouseUp+=(sender,e)=>MouseButtonEvent(e,false);
            layer.MouseMove+=(sender,e)=>Safe(()=>Move(e.GetPosition(layer)));
            layer.LostMouseCapture+=delegate{if(!releasing&&(drag||Mouse.LeftButton==MouseButtonState.Pressed||Mouse.RightButton==MouseButtonState.Pressed))Safe(Release);};
            layer.Deactivated+=delegate{Safe(Release);};
            layer.Closed+=delegate{if(!closed){closed=true;app.EndGame(session);}};
            timer.Tick+=delegate{Safe(Follow);};
        }
        void ScheduleStick(int delay,Action step){
            StickTimer.After(layer.Dispatcher,delay,()=>Safe(step));
        }
#if TEST
        public bool OwnedBy(IntPtr h){return layer.IsVisible&&GetWindow(handle,4)==h&&width>100;}
        public bool Hidden {get{return !layer.IsVisible;}}
        public bool MatchesVideo(){
            Bounds bounds;
            return GetWindowRect(handle,out bounds)&&bounds.Left==left&&bounds.Top==top&&bounds.Right==left+width&&bounds.Bottom==top+height&&Math.Abs(width-2.22222*height)<2;
        }
        public void CheckReading(){
            HandleKey(Key.Escape,true);HandleKey(Key.Escape,false);HandleKey(Key.LeftAlt,true);HandleKey(Key.LeftAlt,false);
            Assert(session.Game==this&&!Captured&&tip.Text.Contains("F9 停用")&&!tip.Text.Contains("Alt")&&tip.Text.Contains("Esc 安卓返回"),"reading layout offers Back and one-step stop");
            Assert(height>width&&width>100,"portrait input surface aligns with video");
            pad.Key("Left",true);pad.Key("Left",false);pad.Key("Space",true);pad.Key("Space",false);
        }
        public void CheckStrip(){
            Assert(tip.Text.Contains("F8")&&tip.Text.Contains("F9 控制视角")&&tip.Text.Contains("Alt")&&tip.Text.Contains("Esc 安卓返回"),"normal shortcuts are available");
            Assert(!banner.IsHitTestVisible&&banner.Child==tip&&((Grid)layer.Content).Children.Count==2,"one passive strip with no fold control");
            var bg=((System.Windows.Media.SolidColorBrush)banner.Background).Color;
            var fg=((System.Windows.Media.SolidColorBrush)tip.Foreground).Color;
            Assert(bg.A<140&&fg.A<240&&fg.R>=fg.G&&fg.G>fg.B,"lightweight translucent yellow guide");
            var surface=(Grid)layer.Content;
            surface.Background=new System.Windows.Media.LinearGradientBrush(
                System.Windows.Media.Color.FromRgb(45,70,93),System.Windows.Media.Color.FromRgb(161,183,202),0);
            layer.UpdateLayout();Save(surface,"strip");
            var originalWidth=banner.ActualWidth;
            HandleKey(Key.F9,true);layer.UpdateLayout();Save(surface,"release");
            Assert(Captured&&tip.Text.Contains("F9 停用映射")&&tip.Text.Contains("Alt"),"first F9 captures and explains temporary release");
            Assert(banner.ActualWidth==originalWidth&&((System.Windows.Media.SolidColorBrush)banner.Background).Color==bg&&
                ((System.Windows.Media.SolidColorBrush)tip.Foreground).Color==fg,"F9 changes only the wording");
            HandleKey(Key.F9,false);
            HandleKey(Key.Escape,true);HandleKey(Key.Escape,false);
            Assert(Captured&&session.Game==this,"Esc preserves mapping and camera");
            pad.Key("W",true);pad.Look(.02,.01);pad.Key("MouseLeft",true);
            HandleKey(Key.LeftAlt,true);
            Assert(!Captured&&pad.Count==1&&tip.Text.Contains("松开 Alt"),"Alt lifts camera and attack, keeps movement");
            MouseAction("MouseLeft",true,new Point(layer.ActualWidth*.25,layer.ActualHeight*.4));
            Assert(drag&&pad.Count==2,"Alt allows direct menu click");
            HandleKey(Key.RightAlt,true);HandleKey(Key.LeftAlt,false);
            Assert(!Captured&&drag,"both Alt keys must be released");
            HandleKey(Key.RightAlt,false);
            Assert(Captured&&!drag&&pad.Count==1,"Alt up ends direct touch and resumes camera");
            HandleKey(Key.LeftAlt,true);Release();HandleKey(Key.LeftAlt,false);
            Assert(!Captured&&pad.Count==0&&session.Game==this,"focus loss cancels capture even on late Alt up");
            surface.Background=null;
        }
        public void CheckImmersive(){
            var old=app.immersiveKey;
            app.immersiveKey=new Shortcut(3,0x49);
            Assert(!TryImmersive(Key.F11,ModifierKeys.None,false)&&!TryImmersive(Key.I,ModifierKeys.Control,false),"mapping releases old shortcut and matches exact modifiers");
            Assert(TryImmersive(Key.I,ModifierKeys.Control|ModifierKeys.Alt,false)&&TryImmersive(Key.I,ModifierKeys.Control|ModifierKeys.Alt,true),"mapping uses custom immersive shortcut without auto-repeat");Spin(160);
            Assert(clipTop>0&&CanReveal(handle)&&layer.Clip!=null,"transient title remains clickable under game mapping");
            app.immersiveKey=old;
            TryImmersive(Key.F11,ModifierKeys.None,false);Spin(120);
            Assert(clipTop==0&&layer.Clip==null&&session.Game==this,"F11 restores full touch layer without changing mapping");
        }
        public void PressF9(){HandleKey(Key.F9,true);HandleKey(Key.F9,false);}
        public void CheckDynamicStick(){
            HandleKey(Key.W,true);Spin(200);
            HandleKey(Key.D,true);HandleKey(Key.W,false);
            HandleKey(Key.J,true);HandleKey(Key.D,false);HandleKey(Key.J,false);
            HandleKey(Key.A,true);HandleKey(Key.A,false);
            HandleKey(Key.S,true);Release();Spin(90);
            Assert(pad.Count==0,"dynamic stick stays released after focus loss");
            HandleKey(Key.W,true);PressF9();Spin(60);
        }
        public void Simulate(){
            labels.Visibility=Visibility.Visible;Hints();
            Assert(labels.Children.Count==Layout.Keys.Count,"in-game hints use every active binding");
            Assert(tip.Text.Contains("F8 隐藏键位")&&((Border)labels.Children[Layout.Keys.IndexOf(Layout.Get("MouseLeft"))]).Width>
                ((Border)labels.Children[Layout.Keys.IndexOf(Layout.Get("Q"))]).Width,"F8 reflects saved marker sizes and current visibility");
            pad.Key("W",true);pad.Key("E",true);pad.Key("MouseLeft",true);
        }
#endif
        public void Start(){
            var helper=new WindowInteropHelper(layer){Owner=FrameHandle(session)};
            handle=helper.EnsureHandle();Follow();
            if(closed)throw new IOException(L.T("Ui.GameSession.MirrorWindowClosed"));
            if(layer.IsVisible){layer.Activate();layer.Focus();}
            timer.Start();
        }
        public void LanguageChanged(){
            layer.Title=L.T("Ui.GameSession.KeyMapping")+Layout.DisplayName;
            layer.FontFamily=L.Font;
            Hints();
        }
        void UpdateStrip(){
            tip.Text=(labels.Visibility==Visibility.Visible?L.T("Ui.GameSession.F8HideKeys"):L.T("Ui.GameSession.F8ShowKeys"))+
                (Layout.Get("Look")==null?L.T("Ui.GameSession.F9Stop"):(look?L.T("Ui.GameSession.F9Stop"):L.T("Ui.GameSession.F9Look"))+
                    (altMask==0?L.T("Ui.GameSession.HoldAltToRelease"):L.T("Ui.GameSession.ReleaseAltToLook")))+L.T("Ui.GameSession.EscBack");
        }
        void Hints(){
            UpdateStrip();labels.Children.Clear();
            if(labels.Visibility!=Visibility.Visible)return;
            foreach(var k in Layout.Keys){
                double d=Math.Max(13,k.Diameter*Math.Max(layer.ActualWidth,layer.ActualHeight)/800);
                var badge=new Border{Width=d,Height=d,Background=C("C1093C3A"),BorderBrush=C("D881FFE2"),BorderThickness=new Thickness(1),
                    CornerRadius=new CornerRadius(d/2),Child=new Viewbox{StretchDirection=StretchDirection.DownOnly,Margin=new Thickness(2),
                        Child=Txt(k.Label,Math.Max(11,Math.Min(21,d*.42)),"FFFFFF",true)}};
                Canvas.SetLeft(badge,layer.ActualWidth*k.X-d/2);
                Canvas.SetTop(badge,layer.ActualHeight*k.Y-d/2);
                labels.Children.Add(badge);
            }
        }
        void Safe(Action action){
            if(closed)return;
            try{action();}
            catch(Exception e){app.EndGame(session,channel.Error??L.T("Ui.GameSession.KeyMappingStopped")+e.Message);}
        }
        void ResetPointer(){
            drag=false;
            if(!closed){
                releasing=true;
                try{if(layer.IsMouseCaptured)layer.ReleaseMouseCapture();}
                finally{releasing=false;}
                layer.Cursor=Captured?Cursors.None:Cursors.Arrow;UpdateStrip();
            }
            pad.ReleasePointer();
        }
        void Release(){
            look=false;altMask=0;
            ResetPointer();pad.Release();
        }
        void SetAlt(Key key,bool down){
            if(!look)return;
            int bit=key==Key.LeftAlt?1:2;
            int previous=altMask;
            altMask=down?altMask|bit:altMask&~bit;
            if((previous==0)==(altMask==0))return;
            ResetPointer();
            if(Captured)Center();
        }
        public void Hide(){
            if(closed)return;
            Safe(Release);if(!closed&&layer.IsVisible)layer.Hide();
        }
        void Follow(){
            if(!app.CurrentSession(session)||!Belongs(owner,session.Client.Id)){app.EndGame(session);return;}
            if(!channel.Alive)throw new IOException(channel.Error??L.T("Ui.GameSession.TouchChannelDisconnected"));
            Bounds box;var point=new System.Drawing.Point();
            if(app.concealed||!IsWindowVisible(owner)||IsIconic(FrameHandle(session))||!GetClientRect(owner,out box)||
                !ClientToScreen(owner,ref point)||box.Right<2||box.Bottom<2){
                if(layer.IsVisible)Hide();return;
            }
            if(!IsZoomed(FrameHandle(session))&&((channel.Width>channel.Height&&box.Right<box.Bottom*.86)||
                (channel.Width<channel.Height&&box.Bottom<box.Right*.86)))
                throw new IOException(L.T("Ui.GameSession.OrientationChangedRestartTheCurrentLayout"));
            double scale=Math.Min((double)box.Right/channel.Width,(double)box.Bottom/channel.Height);
            int w=(int)Math.Round(channel.Width*scale),h=(int)Math.Round(channel.Height*scale);
            int x=point.X+(box.Right-w)/2,y=point.Y+(box.Bottom-h)/2;
            bool show=!layer.IsVisible;
            if(show)layer.Show();
            if(show||x!=left||y!=top||w!=width||h!=height){
                left=x;top=y;width=w;height=h;
                if(!SetWindowPos(handle,IntPtr.Zero,x,y,w,h,0x0014))throw new IOException(L.T("Ui.GameSession.CantLocateTheMirrorContent"));
                if(look)Release();
            }
            ClipTitle();
            if(Captured&&(DateTime.UtcNow-lastLook).TotalMilliseconds>100)pad.Lift("Look");
        }
        bool TryImmersive(Key key,ModifierKeys mods,bool repeat){
            if(!app.immersiveKey.Matches(key,mods)||session.Frame==null)return false;
            if(!repeat)session.Frame.ToggleImmersive();
            return true;
        }
        void KeyEvent(KeyEventArgs e,bool down){
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(key==Key.F4&&Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)){
                if(down&&!e.IsRepeat)PostMessage(owner,0x10,IntPtr.Zero,IntPtr.Zero);
                e.Handled=true;return;
            }
            if(down&&layer.IsActive&&TryImmersive(key,Keyboard.Modifiers,e.IsRepeat)){e.Handled=true;return;}
            bool alt=key==Key.LeftAlt||key==Key.RightAlt;
            if(!alt&&key==Key.O&&Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)){
                e.Handled=true;
                if(down&&!e.IsRepeat)app.SwitchScreen(session,Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                if(!down)Safe(()=>pad.Key("O",false));
                return;
            }
            if(!alt&&(e.Key==Key.System||Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))){
                // Leave Windows shortcuts alone, but finish keys held before Alt.
                if(!down)Safe(()=>pad.Key(key.ToString(),false));
                return;
            }
            e.Handled=true;
            if(e.IsRepeat||!layer.IsActive)return;
            Safe(()=>HandleKey(key,down));
        }
        void HandleKey(Key key,bool down){
            if(key==Key.LeftAlt||key==Key.RightAlt){SetAlt(key,down);return;}
            if(key==Key.F8){
                if(down){labels.Visibility=labels.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;Hints();}
                return;
            }
            if(key==Key.Escape){
                if(down)pad.Back();
                return;
            }
            if(key==Key.F9){
                if(!down)return;
                if(look||Layout.Get("Look")==null){
                    app.EndGame(session);
                    if(Belongs(owner,session.Client.Id))SetForegroundWindow(FrameHandle(session));
                    return;
                }
                Release();look=true;
                UpdateStrip();layer.Cursor=Cursors.None;Center();
                return;
            }
            pad.Key(key.ToString(),down);
        }
        void MouseButtonEvent(MouseButtonEventArgs e,bool down){
            e.Handled=true;
            Safe(delegate{
                if(down){layer.Activate();layer.Focus();}
                if(!layer.IsActive)return;
                string key=e.ChangedButton==MouseButton.Left?"MouseLeft":e.ChangedButton==MouseButton.Right?"MouseRight":null;
                if(key==null)return;
                MouseAction(key,down,e.GetPosition(layer));
                if(down)layer.CaptureMouse();
                else if(Mouse.LeftButton==MouseButtonState.Released&&Mouse.RightButton==MouseButtonState.Released)layer.ReleaseMouseCapture();
            });
        }
        void MouseAction(string key,bool down,Point p){
            if(altMask==0&&Layout.Get(key)!=null){
                pad.Key(key,down);
            }else if(key=="MouseLeft"&&!Captured){
                drag=down;
                if(down)Direct(p);else pad.Lift("Direct");
            }
        }
        void Center(){
#if !TEST
            if(layer.IsActive&&GetForegroundWindow()==handle&&!app.concealed)
                Forms.Cursor.Position=new System.Drawing.Point(left+width/2,top+height/2);
#endif
        }
        void Direct(Point p){
            if(layer.ActualWidth>0&&layer.ActualHeight>0)pad.Touch("Direct",p.X/layer.ActualWidth,p.Y/layer.ActualHeight);
        }
        void Move(Point p){
            if(!layer.IsActive||width<2||height<2)return;
            if(Captured){
                var pos=Forms.Cursor.Position;
                int dx=pos.X-left-width/2,dy=pos.Y-top-height/2;
                if(dx!=0||dy!=0){
                    Center();lastLook=DateTime.UtcNow;
                    pad.Look((double)dx/width,(double)dy/height);
                }
            }else if(drag)Direct(p);
        }
        public void Dispose(){
            timer.Stop();
            try{Release();}catch(IOException){}catch(ObjectDisposedException){}
            channel.Dispose();
            if(!closed){closed=true;layer.Close();}
        }
    }
}
