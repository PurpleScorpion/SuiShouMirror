using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;
using Screen=System.Windows.Forms.Screen;
using Area=System.Drawing.Rectangle;
using Pixel=System.Drawing.Point;

internal partial class Wizard {
    // Keep scrcpy's actual SDL renderer and its native mouse input. The host
    // only lays out HWNDs, never copies video frames or polls window positions
    // to keep separate toolbars aligned.
    sealed partial class MirrorWindow:IDisposable {
        readonly Wizard app;
        readonly Projection session;
        readonly IntPtr video;
        readonly Window window;
        readonly WindowChrome chrome;
        readonly Border head,foot;
        readonly Popup options;
        readonly DispatcherTimer hover=new DispatcherTimer(DispatcherPriority.Input);
        readonly DispatcherTimer hint=new DispatcherTimer();
        IntPtr hwnd,viewport;
        HwndSource source;
        int videoStyle,videoExStyle;
        int frameX,frameY,topInset,footInset;
        int lastWidth,lastHeight;
        double ratio=1,dpi=1;
        bool attached,disposed,layingOut,showNav,immersive,peekTop,peekBottom;
        int resizeSide;
        string hintText;
        DateTime keepTop,keepBottom;
        const int Style=-16,ExStyle=-20;
        const int Child=0x40000000,ClipChildren=0x02000000,ClipSiblings=0x04000000;
        const int Overlapped=0x00CF0000,PopupStyle=unchecked((int)0x80000000);
        const uint KeepZ=0x14,FrameChanged=0x20,Show=0x40;
        const int WM_CLOSE=0x10,WM_ACTIVATE=6,WM_SIZE=5,WM_SIZING=0x214;
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr CreateWindowEx(int ex,string cls,string name,int style,
            int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr arg);
        [DllImport("user32.dll")]static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll",EntryPoint="SetWindowLongW")]static extern int SetWindowLong(IntPtr h,int field,int style);
        [DllImport("user32.dll")]static extern IntPtr SetParent(IntPtr child,IntPtr parent);
        [DllImport("user32.dll")]static extern bool IsChild(IntPtr parent,IntPtr child);
        [DllImport("user32.dll")]static extern IntPtr SetFocus(IntPtr target);
        [DllImport("user32.dll")]static extern IntPtr GetFocus();
        [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Pixel screen);
        [DllImport("user32.dll")]static extern short GetKeyState(int key);
        [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr h,int attribute,ref int value,int length);
        internal static bool Inside(IntPtr parent,IntPtr child){return IsChild(parent,child);}
        internal IntPtr Handle {get{return hwnd;}}
        internal string Title {get{return window.Title;}}
        internal bool Connected {get{return !disposed&&attached&&Belongs(video,session.Client.Id)&&IsChild(viewport,video);}}
        T Part<T>(string id)where T:class{return (T)window.FindName(id);}
        int Px(double dp){return (int)Math.Round(dp*dpi);}
        internal MirrorWindow(Wizard app,Projection session,IntPtr video){
            this.app=app;this.session=session;this.video=video;
            using(var stream=Bridge.Resource("mirror-window.xaml"))window=L.Load(stream);
            chrome=new WindowChrome{GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),
                ResizeBorderThickness=new Thickness(4),CaptionHeight=32,UseAeroCaptionButtons=false};
            WindowChrome.SetWindowChrome(window,chrome);
            head=Part<Border>("Head");foot=Part<Border>("Foot");
            options=Part<Popup>("Options");
            Buttons=Part<UniformGrid>(session.Independent?"TitleBack":"DockButtons");
            WindowChrome.SetIsHitTestVisibleInChrome(Part<StackPanel>("Actions"),true);
            WindowChrome.SetIsHitTestVisibleInChrome(Part<UniformGrid>("TitleBack"),true);
            showNav=app.navigationEnabled;
            CreateNavigation();BuildTools();
            hover.Interval=TimeSpan.FromMilliseconds(42);
            hover.Tick+=delegate{CheckEdge();};
            hint.Interval=TimeSpan.FromSeconds(2.2);
            hint.Tick+=delegate{ClearHint();};
            window.StateChanged+=delegate{DismissMenu();Sync();};
            window.LocationChanged+=delegate{DismissMenu();};
            window.PreviewKeyDown+=OnKey;
            window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
                if(disposed)return;
                // Do not let destroying the parent tear down another process's
                // renderer. Unparent before asking the client to shut down.
                if(!app.quit&&!app.closed){
                    e.Cancel=true;
                    window.Dispatcher.BeginInvoke((Action)RequestClose);
                }else Disconnect();
            };
        }
        internal void Open(){
            Bounds initial,client;
            if(!Belongs(video,session.Client.Id)||!GetWindowRect(video,out initial)||
               !GetClientRect(video,out client)||client.Right<=0||client.Bottom<=0)throw new InvalidOperationException();
            ratio=(double)client.Right/client.Bottom;

            var work=Screen.FromHandle(app.ownerHandle).WorkingArea;
            int offset=(app.sessions.Count-1)%6*26;
            var center=new Area(work.Left+(work.Width-client.Right)/2+offset,
                work.Top+(work.Height-client.Bottom)/2+offset,client.Right,client.Bottom);
            hwnd=new WindowInteropHelper(window).EnsureHandle();
            source=HwndSource.FromHwnd(hwnd);
            source.AddHook(Filter);
            ReadScale();
            UpdateInsets();
            ApplyTheme();Relabel();
            int corner=2;
            DwmSetWindowAttribute(hwnd,33,ref corner,4);
            SetWindowLong(hwnd,Style,GetWindowLong(hwnd,Style)|ClipChildren);
            viewport=CreateWindowEx(0,"STATIC","",Child|ClipChildren|ClipSiblings,0,0,1,1,hwnd,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            if(viewport==IntPtr.Zero)throw new InvalidOperationException();
            videoStyle=GetWindowLong(video,Style);
            videoExStyle=GetWindowLong(video,ExStyle);
            // SetParent does not update WS_POPUP or WS_CHILD automatically.
            ShowWindow(video,0);
            SetWindowLong(video,Style,(videoStyle&~(PopupStyle|Overlapped|0x10000000))|Child|ClipSiblings);
            SetWindowLong(video,ExStyle,videoExStyle&~(0x40000|0x100|0x200|0x20000));
            SetParent(video,viewport);
            attached=IsChild(viewport,video);
            if(!attached)throw new InvalidOperationException();
            SetWindowPos(video,IntPtr.Zero,0,0,client.Right,client.Bottom,KeepZ|FrameChanged|Show);
            var outer=Fit(center,client.Right,client.Bottom,frameX,frameY,work);
#if TEST
            if(initial.Left<-9000)outer.Location=new Pixel(-12000,-12000);
#endif
            window.Left=outer.Left/dpi;window.Top=outer.Top/dpi;
            window.Width=outer.Width/dpi;window.Height=outer.Height/dpi;
            window.Show();
            if(app.concealed)app.Stash(hwnd,LocalPid);
            Layout();
            WatchRotation();
        }
        internal static Area Fit(Area old,int width,int height,int trimX,int trimY,Area work){
            double factor=Math.Min(1,Math.Min((work.Width-trimX-8.0)/width,(work.Height-trimY-8.0)/height));
            int w=Math.Max(1,(int)Math.Round(width*factor))+trimX;
            int h=Math.Max(1,(int)Math.Round(height*factor))+trimY;
            int x=old.Left+(old.Width-w)/2,y=old.Top+(old.Height-h)/2;
            return new Area(Math.Max(work.Left+4,Math.Min(work.Right-w-4,x)),
                Math.Max(work.Top+4,Math.Min(work.Bottom-h-4,y)),w,h);
        }
        void ReadScale(){
            if(source!=null&&source.CompositionTarget!=null)dpi=source.CompositionTarget.TransformToDevice.M11;
        }
        int rim;
        void UpdateInsets(){
            bool max=IsZoomed(hwnd);
            rim=max||immersive?0:Math.Max(1,Px(2));
            frameX=2*rim;
            topInset=immersive?0:Px(head.Height);
            footInset=immersive||!HasDock?0:Px(foot.Height);
            frameY=2*rim+topInset+footInset;
            var root=Part<Grid>("Chrome");
            root.Margin=new Thickness(rim/dpi);
            head.Visibility=TitleVisible?Visibility.Visible:Visibility.Collapsed;
            foot.Visibility=DockVisible?Visibility.Visible:Visibility.Collapsed;
            chrome.CaptionHeight=TitleVisible?head.Height+rim/dpi-4:0;
            RefreshZoom();
        }
        bool TitleVisible {get{return !immersive||peekTop||MenuOpen||hintText!=null;}}
        bool DockVisible {get{return HasDock&&(!immersive||peekBottom);}}
        // Only the viewport changes when the immersive controls are revealed.
        // The video and pointer coordinate system stay exactly where they are.
        void Layout(){
            if(layingOut||!Connected||IsIconic(hwnd))return;
            Bounds client;
            if(!GetClientRect(hwnd,out client)||client.Right<=frameX||client.Bottom<=frameY)return;
            layingOut=true;
            try{
                int w=client.Right-frameX,h=client.Bottom-frameY;
                int coverTop=immersive&&TitleVisible?Px(head.Height):0;
                int coverBottom=immersive&&DockVisible?Px(foot.Height):0;
                // Give the resize grip a hit target on demand without
                // reserving a permanent border around immersive content.
                int cut=immersive&&!IsZoomed(hwnd)&&resizeSide!=0?Px(4):0;
                int cutLeft=resizeSide<0?cut:0;
                lastWidth=w;lastHeight=h;
                SetWindowPos(viewport,IntPtr.Zero,rim+cutLeft,rim+topInset+coverTop,Math.Max(1,w-cut),Math.Max(1,h-coverTop-coverBottom),KeepZ|Show);
                SetWindowPos(video,IntPtr.Zero,-cutLeft,-coverTop,w,h,KeepZ);
                if(session.Game!=null)session.Game.ClipTitle();
            }finally{layingOut=false;}
        }
        internal void Sync(){
            if(disposed||hwnd==IntPtr.Zero||session.Returning)return;
            int oldX=frameX,oldY=frameY;
            ReadScale();UpdateInsets();
            if(!IsZoomed(hwnd)&&!IsIconic(hwnd)&&(oldX!=frameX||oldY!=frameY)&&lastWidth>0)
                ResizeAroundContent(lastWidth,lastHeight);
            Layout();
        }
        void ResizeAroundContent(int width,int height){
            Bounds rect;
            if(!GetWindowRect(hwnd,out rect))return;
            var old=Area.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom);
            var target=Fit(old,width,height,frameX,frameY,Screen.FromHandle(hwnd).WorkingArea);
#if TEST
            if(rect.Left<-9000)target.Location=old.Location;
#endif
            SetWindowPos(hwnd,IntPtr.Zero,target.X,target.Y,target.Width,target.Height,KeepZ);
        }
        void SizeToRatio(int side,IntPtr data){
            if(IsZoomed(hwnd)||ratio<=0)return;
            var box=(Bounds)Marshal.PtrToStructure(data,typeof(Bounds));
            int w=box.Right-box.Left-frameX,h=box.Bottom-box.Top-frameY;
            bool vertical=side==3||side==6;
            if(vertical)w=(int)Math.Round(h*ratio);else h=(int)Math.Round(w/ratio);
            if(h<Px(window.MinHeight)-frameY){h=Px(window.MinHeight)-frameY;w=(int)Math.Round(h*ratio);}
            if(w<Px(window.MinWidth)-frameX){w=Px(window.MinWidth)-frameX;h=(int)Math.Round(w/ratio);}
            if(side==1||side==4||side==7)box.Left=box.Right-w-frameX;else box.Right=box.Left+w+frameX;
            if(side==3||side==4||side==5)box.Top=box.Bottom-h-frameY;else box.Bottom=box.Top+h+frameY;
            Marshal.StructureToPtr(box,data,false);
        }
        delegate void WindowEvent(IntPtr hook,uint code,IntPtr h,int obj,int child,uint thread,uint time);
        [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint from,uint to,IntPtr dll,WindowEvent callback,uint process,uint thread,uint flags);
        [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
        WindowEvent rotation;
        IntPtr watcher;
        void WatchRotation(){
            // SDL can resize itself on a new video aspect (e.g. rotation).
            // Observe this one client, never follow the host with a second bar.
            rotation=delegate(IntPtr hook,uint code,IntPtr h,int obj,int child,uint thread,uint time){
                if(h!=video||obj!=0||child!=0||layingOut||!Connected)return;
                Bounds box;
                if(!GetClientRect(video,out box)||box.Right<40||box.Bottom<40||
                    (box.Right==lastWidth&&box.Bottom==lastHeight))return;
                double updated=(double)box.Right/box.Bottom;
                if(Math.Abs(updated/ratio-1)>.02)ratio=updated;
                if(!IsZoomed(hwnd)&&!IsIconic(hwnd))ResizeAroundContent(box.Right,box.Bottom);
                Layout();
            };
            watcher=SetWinEventHook(0x800B,0x800B,IntPtr.Zero,rotation,(uint)session.Client.Id,0,0);
        }
        internal void ToggleImmersive(){
            if(disposed||session.Returning||app.concealed)return;
            DismissMenu();ClearHint();
            immersive=!immersive;
            peekTop=peekBottom=false;resizeSide=0;
            keepTop=keepBottom=DateTime.MinValue;
            if(immersive){
                hover.Start();
                ShowHint(ImmersionHint);
            }else hover.Stop();
            Sync();
        }
        void ShowHint(string message){
            hint.Stop();hintText=message;DrawTitle();hint.Start();Sync();
        }
        void ClearHint(){
            hint.Stop();
            if(hintText==null)return;
            hintText=null;DrawTitle();Sync();
        }
        internal int CoveredTop(int videoTop,int videoHeight){
            Bounds rect;
            if(!immersive||!TitleVisible||disposed||!GetWindowRect(viewport,out rect))return 0;
            return Math.Min(videoHeight,Math.Max(0,rect.Top-videoTop));
        }
        void CheckEdge(){
            if(disposed||!immersive||MenuOpen||app.concealed||IsIconic(hwnd)||!IsWindowVisible(hwnd))return;
            var at=System.Windows.Forms.Cursor.Position;
            var hit=WindowFromPoint(at);
            Bounds rect;
            bool over=hit==hwnd||IsChild(hwnd,hit)||session.Game!=null&&session.Game.CanReveal(hit);
            if(!over||!GetWindowRect(hwnd,out rect))RevealEdges(-1,-1);
            else RevealEdges(at.Y-rect.Top,rect.Bottom-at.Y-1,
                at.X-rect.Left<Px(5)?-1:rect.Right-at.X<=Px(5)?1:0);
        }
        void RevealEdges(int fromTop,int fromBottom,int side=0){
            var now=DateTime.UtcNow;
            bool drag=GetKeyState(1)<0||GetKeyState(2)<0;
            bool top=fromTop>=0&&fromTop<(TitleVisible?Px(head.Height+6):Px(10));
            bool bottom=HasDock&&fromBottom>=0&&fromBottom<(peekBottom?Px(foot.Height+6):Px(10));
            if(top&&(!drag||peekTop))keepTop=now.AddMilliseconds(260);
            if(bottom&&(!drag||peekBottom))keepBottom=now.AddMilliseconds(260);
            bool nextTop=now<keepTop,nextBottom=HasDock&&now<keepBottom;
            if(drag)side=resizeSide;
            if(nextTop==peekTop&&nextBottom==peekBottom&&side==resizeSide)return;
            resizeSide=side;peekTop=nextTop;peekBottom=nextBottom;Sync();
        }

        // The renderer owns focus in a separate process. Reserve the local shortcut
        // only while this frame is active and release it on hide or deactivation.
        const int ImmersionKey=0x311,FullKey=0x312,GuardKey=0x320;
        readonly List<int> accelerators=new List<int>();
        void Bind(int id,uint mods,uint vk){
            if(RegisterHotKey(hwnd,id,mods|0x4000,vk))accelerators.Add(id);
        }
        void ReleaseKeys(){
            session.ReleasePointer();
            foreach(var id in accelerators)UnregisterHotKey(hwnd,id);
            accelerators.Clear();
        }
        bool immersionConflict;
        internal bool OwnsImmersion {get{return accelerators.Contains(ImmersionKey);}}
        internal void PauseShortcuts(){
            if(accelerators.Remove(ImmersionKey))UnregisterHotKey(hwnd,ImmersionKey);
        }
        internal void ResumeShortcuts(){
            if(disposed)return;
            immersionConflict=false;
            if(GetForegroundWindow()==hwnd&&attached&&!app.concealed&&!IsIconic(hwnd)&&IsWindowVisible(hwnd))BindImmersion();
            else RefreshShortcutLabels();
        }
        void BindImmersion(){
            if(disposed||OwnsImmersion)return;
            var key=app.immersiveKey;
            if(key.Enabled)Bind(ImmersionKey,key.Mods,key.Vk);
            immersionConflict=key.Enabled&&!OwnsImmersion;
            RefreshShortcutLabels();
        }
        void BindKeys(){
            if(disposed||accelerators.Count!=0||app.concealed||!attached||IsIconic(hwnd))return;
            BindImmersion();
            Bind(FullKey,1,0x46);
            // The only SDL modifier we enable is Left Alt. On a virtual
            // display even MOD+O powers off display 0. Block both panel and
            // power-button shortcuts, including modified variants.
            if(session.Independent){
                int id=GuardKey;
                for(uint mods=1;mods<16;mods+=2){
                    Bind(id++,mods,0x4F);
                    Bind(id++,mods,0x50);
                }
            }
        }
        void OnKey(object sender,KeyEventArgs e){
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(app.immersiveKey.Matches(key,Keyboard.Modifiers)){
                e.Handled=true;if(!e.IsRepeat)ToggleImmersive();return;
            }
            if(key==Key.Escape&&MenuOpen){e.Handled=true;DismissMenu();return;}
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)&&(key==Key.O||key==Key.P)){
                e.Handled=true;
                if(!e.IsRepeat&&key==Key.O&&app.CanPower(session))app.SwitchScreen(session,Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            }
        }
        IntPtr Filter(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
            if(disposed)return IntPtr.Zero;
            switch(msg){
                case WM_ACTIVATE:
                    if((w.ToInt64()&0xffff)==0){ReleaseKeys();DismissMenu();}
                    else {BindKeys();FocusVideoSoon();}
                    break;
                case 0x18: // WM_SHOWWINDOW
                    if(w==IntPtr.Zero){DismissMenu();ReleaseKeys();}
                    break;
                case WM_SIZE:
                    if(w.ToInt32()==1){DismissMenu();ReleaseKeys();}
                    else if(attached){ReadScale();UpdateInsets();Layout();}
                    break;
                case WM_SIZING:
                    SizeToRatio(w.ToInt32(),l);handled=true;return new IntPtr(1);
                case 0x02E0: // WM_DPICHANGED
                    window.Dispatcher.BeginInvoke((Action)Sync);break;
                case 0x001A: // WM_SETTINGCHANGE
                    if(theme==0)ApplyTheme();break;
                case HotMessage:
                    int id=w.ToInt32();
                    if(id==ImmersionKey||id==FullKey||id>=GuardKey&&id<GuardKey+16){
                        handled=true;
                        if(GetForegroundWindow()==hwnd&&!app.concealed&&!session.Returning){
                            if(id==ImmersionKey&&OwnsImmersion&&app.immersiveKey.Matches(
                                KeyInterop.KeyFromVirtualKey((int)((l.ToInt64()>>16)&0xffff)),(ModifierKeys)(l.ToInt64()&15)))ToggleImmersive();
                            if(id==FullKey)ToggleZoom();
                        }
                    }
                    break;
                case WM_CLOSE:
                    if(!app.closed&&!app.quit){
                        handled=true;
                        window.Dispatcher.BeginInvoke((Action)RequestClose);
                    }
                    break;
            }
            return IntPtr.Zero;
        }
        internal void Activate(){
            if(disposed||app.concealed)return;
            if(IsIconic(hwnd))ShowWindow(hwnd,9);
#if !TEST
            SetForegroundWindow(hwnd);
            if(GetForegroundWindow()==hwnd)BindKeys();
            FocusVideoSoon();
#endif
        }
        void FocusVideoSoon(){
            window.Dispatcher.BeginInvoke((Action)delegate{
                if(!disposed&&session.Game==null&&!MenuOpen&&GetForegroundWindow()==hwnd&&Connected&&GetFocus()!=video)SetFocus(video);
            },DispatcherPriority.Background);
        }
        void RequestClose(){
            if(!disposed&&app.CurrentSession(session)&&!session.Returning)app.CloseProjection(session.Client);
        }
        void Disconnect(){
            if(disposed)return;
            disposed=true;hover.Stop();hint.Stop();
            ReleaseKeys();DismissMenu();
            if(watcher!=IntPtr.Zero)UnhookWinEvent(watcher);
            if(source!=null&&!source.IsDisposed)source.RemoveHook(Filter);
            if(Belongs(video,session.Client.Id)&&videoStyle!=0){
                ShowWindow(video,0);
                if(IsChild(viewport,video))SetParent(video,IntPtr.Zero);
                SetWindowLong(video,Style,videoStyle&~0x10000000);
                SetWindowLong(video,ExStyle,videoExStyle);
            }
            attached=false;
            if(viewport!=IntPtr.Zero){DestroyWindow(viewport);viewport=IntPtr.Zero;}
        }
        public void Dispose(){
            if(disposed)return;
            Disconnect();
            window.Close();
        }
    }
}
