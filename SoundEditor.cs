using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PathIcon=System.Windows.Shapes.Path;

internal partial class Wizard {
    sealed class SoundEditor {
        internal readonly Window View;
        internal SoundRoute Route;
        internal SoundProfile Choice;
        internal Projection Reopen;
        internal readonly AudioStream Initial;
        readonly Wizard app;
        readonly Phone phone;
        readonly Button[] routes=new Button[3],modes=new Button[5];
        readonly string[] routeNames={"Ui.Sound.Phone","Ui.Sound.PC","Ui.Sound.Both"};
        readonly string[] routeHints={"Ui.Sound.PhoneHelp","Ui.Sound.PCHelp","Ui.Sound.BothHelp"};
        readonly string[] modeNames={"Ui.Sound.Low","Ui.Sound.Balanced","Ui.Sound.Video","Ui.Sound.Music","Ui.Sound.Custom"};
        readonly string[] modeHints={"Ui.Sound.LowHint","Ui.Sound.BalancedHint","Ui.Sound.VideoHint","Ui.Sound.MusicHint","Ui.Sound.CustomHint"};
        readonly TextBox audio,video;
        readonly DispatcherTimer tick=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        PlaybackMode mode;
        int customAudio,customVideo,videoLevel,musicLevel;
        PlaybackMode? displayedLevels;
        T Find<T>(string key) where T:class{return (T)View.FindName(key);}
        internal SoundEditor(Wizard owner,Phone target){
            app=owner;phone=target;Initial=app.AudioFor(phone);
            Route=Initial==null?SoundRoute.Phone:Initial.Route;
            var profile=Initial==null?SoundProfile.Load(SoundFolder):Initial.Profile;
            mode=profile.Mode;customAudio=profile.CustomAudio;customVideo=profile.CustomVideo;
            videoLevel=profile.VideoLevel;musicLevel=profile.MusicLevel;
            using(var stream=Bridge.Resource("sound.xaml"))View=L.Load(stream);
            View.Owner=owner.win;
            View.Resources[typeof(Button)]=owner.win.Resources[typeof(Button)];
            View.MaxHeight=SystemParameters.WorkArea.Height;View.MaxWidth=SystemParameters.WorkArea.Width;
            SetupButtonFocus(View);
            Find<Grid>("Drag").MouseLeftButtonDown+=delegate{
                if(Mouse.LeftButton==MouseButtonState.Pressed)View.DragMove();
            };
            var name=Find<TextBlock>("Device");
            name.Text=L.F("Ui.Sound.AllAudio",Model(phone));name.ToolTip=name.Text;
            Find<Button>("CloseSound").Click+=delegate{View.Close();};
            Find<Button>("CancelSound").Click+=delegate{View.Close();};
            Find<Button>("ApplySound").Click+=delegate{Accept(false);};
            Find<Button>("Reopen").Click+=delegate{Accept(true);};
            audio=Find<TextBox>("AudioMs");video=Find<TextBox>("VideoMs");
            audio.Text=customAudio.ToString();video.Text=customVideo.ToString();
            if(!Bridge.CanListen(target,SoundRoute.Both))routeHints[2]="Ui.Sound.DualLimit";
            var paths=new[]{
                "M7 2 H17 Q19 2 19 4 V20 Q19 22 17 22 H7 Q5 22 5 20 V4 Q5 2 7 2 Z M11 19 H13",
                "M4 4 H20 Q22 4 22 6 V16 H2 V6 Q2 4 4 4 Z M12 16 V20 M8 20 H16",
                "M10 16 H2 V4 H20 V7 M7 16 V20 M4 20 H10 M14 10 H22 V22 H14 Z M17 19 H19",
                "M7 6 H17 Q20 6 21 11 L22 17 Q22 21 19 19 L16 16 H8 L5 19 Q2 21 2 17 L3 11 Q4 6 7 6 Z M6 11 H10 M8 9 V13 M15 12 H15.5 M18 10 H18.5",
                "M2 12 H5 L8 5 L12 19 L16 7 L19 12 H22",
                "M4 4 H20 Q22 4 22 6 V18 Q22 20 20 20 H4 Q2 20 2 18 V6 Q2 4 4 4 Z M10 8 L16 12 L10 16 Z",
                "M9 17 V5 L21 2 V14 M9 17 A3.5 3 0 1 1 8.99 16.99 M21 14 A3.5 3 0 1 1 20.99 13.99 M9 9 L21 6",
                "M2 7 H5 M11 7 H22 M2 17 H13 M19 17 H22 M11 7 A3 3 0 1 1 10.99 6.99 M19 17 A3 3 0 1 1 18.99 16.99"
            };
            for(int i=0;i<routes.Length;i++){
                int index=i;
                var b=Tile("Routes",routeNames[i],routeHints[i],paths[i],null,delegate{Route=(SoundRoute)index;Render();});
                b.IsEnabled=i!=2||Bridge.CanListen(phone,SoundRoute.Both);
                routes[i]=b;
            }
            for(int i=0;i<modes.Length;i++){
                int index=i;
                int ms=new SoundProfile((PlaybackMode)i,customAudio,customVideo,videoLevel,musicLevel).Audio;
                modes[i]=Tile("Modes",modeNames[i],modeHints[i],paths[3+i],ms,delegate{
                    mode=(PlaybackMode)index;
                    if(mode!=PlaybackMode.Custom){
                        audio.Text=customAudio.ToString();video.Text=customVideo.ToString();
                    }
                    Render();
                });
            }
            Step("AudioDown",audio,-10,SoundProfile.MinAudio);
            Step("AudioUp",audio,10,SoundProfile.MinAudio);
            Step("VideoDown",video,-10,0);Step("VideoUp",video,10,0);
            Find<Button>("Align").Click+=delegate{video.Text=SoundProfile.Aligned(customAudio).ToString();};
            audio.TextChanged+=delegate{Render();};video.TextChanged+=delegate{Render();};
            tick.Tick+=delegate{RefreshHealth();};
            View.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.Escape){e.Handled=true;View.Close();}
            };
            View.SizeChanged+=delegate{KeepActionsVisible();};
            View.Loaded+=delegate{KeepActionsVisible();tick.Start();};
            View.Closed+=delegate{tick.Stop();};
            Render();
        }
        // SizeToContent grows downwards when the custom controls or a warning appear.
        // Preserve the user's position unless the footer would go below this monitor.
        void KeepActionsVisible(){
            if(!View.IsVisible||!View.IsLoaded||double.IsNaN(View.Top))return;
            var source=PresentationSource.FromVisual(View);
            if(source==null||source.CompositionTarget==null)return;
            var hwnd=new System.Windows.Interop.WindowInteropHelper(View).Handle;
            var screen=System.Windows.Forms.Screen.FromHandle(hwnd);
            var area=screen.WorkingArea;
            double scale=source.CompositionTarget.TransformToDevice.M22;
            Bounds rect;
            if(!GetWindowRect(hwnd,out rect)||rect.Bottom<=area.Top||rect.Top>=area.Bottom||
                rect.Right<=area.Left||rect.Left>=area.Right||scale<=0)return;
            double limit=Math.Floor(area.Height/scale);
            if(limit>0&&View.MaxHeight!=limit)View.MaxHeight=limit;
            double extra=rect.Top+View.ActualHeight*scale-area.Bottom;
            if(extra>0&&rect.Top>area.Top)View.Top-=Math.Min(rect.Top-area.Top,Math.Ceiling(extra))/scale;
        }
        Button Tile(string parent,string label,string hint,string path,int? ms,Action click){
            var stack=new StackPanel{Orientation=ms.HasValue?Orientation.Vertical:Orientation.Horizontal};
            var icon=new PathIcon{Data=Geometry.Parse(path),StrokeThickness=1.8,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                StrokeLineJoin=PenLineJoin.Round,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                Margin=ms.HasValue?new Thickness(0,0,0,4):new Thickness(0,0,8,0)};
            stack.Children.Add(icon);
            var title=Txt(L.T(label),14,"194841",true);title.HorizontalAlignment=HorizontalAlignment.Center;
            stack.Children.Add(title);
            if(ms.HasValue){
                var value=Txt(ms.Value+" ms",12);value.HorizontalAlignment=HorizontalAlignment.Center;stack.Children.Add(value);
            }
            var tile=Btn("",click);tile.Style=(Style)View.FindResource("AudioChoice");
            tile.Content=stack;tile.ToolTip=L.T(hint);
            ToolTipService.SetShowOnDisabled(tile,true);
            AutomationProperties.SetHelpText(tile,L.T(hint));
            Find<UniformGrid>(parent).Children.Add(tile);
            return tile;
        }
        static void Paint(Button b,bool chosen,bool preset,string caption=null){
            var stack=(StackPanel)b.Content;
            bool dark=chosen&&preset;
            b.Background=C(dark?"08796B":chosen?"E1F6EF":"F6F9F8");
            b.BorderBrush=C(chosen?"088270":"DBE9E5");
            ((PathIcon)stack.Children[0]).Stroke=C(dark?"C4F8E7":chosen?"08796B":"51746E");
            var title=(TextBlock)stack.Children[1];
            title.Foreground=C(dark?"FFFFFF":chosen?"066858":"204743");
            string name=title.Text;
            if(preset){
                var number=(TextBlock)stack.Children[2];
                if(caption!=null)number.Text=caption;
                number.Foreground=C(chosen?"D0F8F0":"4E6E69");
                name+=" · "+number.Text;
            }
            AutomationProperties.SetName(b,chosen?L.F("Ui.Sound.Selected",name):name);
        }
        static string Duration(int ms){
            return ms<1000?ms+" ms":L.F("Ui.Sound.Seconds",(ms/1000.0).ToString("0.#",L.Culture));
        }
        void RenderLevels(){
            var levels=SoundProfile.LevelsFor(mode);
            var panel=Find<Border>("LevelPanel");
            panel.Visibility=levels==null?Visibility.Collapsed:Visibility.Visible;
            if(levels==null)return;
            var row=Find<UniformGrid>("Levels");
            if(displayedLevels!=mode){
                displayedLevels=mode;
                row.Children.Clear();row.Columns=levels.Count;
                for(int i=0;i<levels.Count;i++){
                    int ms=levels[i];
                    var button=Btn("",delegate{
                        if(mode==PlaybackMode.Video)videoLevel=ms;
                        else if(mode==PlaybackMode.Music)musicLevel=ms;
                        Render();
                    });
                    button.Style=(Style)View.FindResource("AudioChoice");
                    button.Margin=new Thickness(3,0,3,0);
                    button.Content=Txt(Duration(ms),13,"17564C",true);
                    var timing=new SoundProfile(mode,customAudio,customVideo,
                        mode==PlaybackMode.Video?ms:videoLevel,mode==PlaybackMode.Music?ms:musicLevel);
                    string tip=L.F("Ui.Sound.Timing",timing.Audio,timing.Video);
                    button.ToolTip=tip;
                    AutomationProperties.SetHelpText(button,tip);
                    row.Children.Add(button);
                }
            }
            // Leave the focused button in place while stepping through levels.
            for(int i=0;i<levels.Count;i++){
                var button=(Button)row.Children[i];
                var label=(TextBlock)button.Content;
                bool active=levels[i]==Choice.Audio;
                button.Background=C(active?"08796B":"FFFFFF");
                button.BorderBrush=C(active?"08796B":"D7E8E3");
                label.Foreground=C(active?"FFFFFF":"17564C");
                AutomationProperties.SetName(button,active?L.F("Ui.Sound.Selected",label.Text):label.Text);
            }
        }
        void Step(string key,TextBox field,int delta,int min){
            var b=Find<Button>(key);
            b.Background=C("DAEEE9");b.Foreground=C("08796B");b.MinHeight=b.Height=31;b.Width=33;b.Padding=new Thickness(0);b.FontSize=17;
            AutomationProperties.SetName(b,AutomationProperties.GetName(field)+(delta<0?" −10":" +10"));
            b.Click+=delegate{
                int n;
                if(!SoundProfile.Milliseconds(field.Text,min,out n))n=field==audio?customAudio:customVideo;
                field.Text=Math.Max(min,Math.Min(SoundProfile.MaxBuffer,n+delta)).ToString();
            };
        }
        void Feedback(string msg){
            var text=Find<TextBlock>("Feedback");
            text.Visibility=string.IsNullOrEmpty(msg)?Visibility.Collapsed:Visibility.Visible;text.Text=msg??"";
        }
        void Render(){
            int a,v;
            bool audioValid=SoundProfile.Milliseconds(audio.Text,SoundProfile.MinAudio,out a);
            bool videoValid=SoundProfile.Milliseconds(video.Text,0,out v);
            bool valid=audioValid&&videoValid;
            if(audioValid)customAudio=a;
            if(videoValid)customVideo=v;
            Choice=new SoundProfile(mode,customAudio,customVideo,videoLevel,musicLevel);
            for(int i=0;i<routes.Length;i++)Paint(routes[i],i==(int)Route,false);
            for(int i=0;i<modes.Length;i++){
                var kind=(PlaybackMode)i;
                var levels=SoundProfile.LevelsFor(kind);
                string caption=kind==PlaybackMode.Custom?customAudio+" ms":null;
                if(levels!=null)caption=L.F("Ui.Sound.LevelSummary",Duration(kind==PlaybackMode.Video?videoLevel:musicLevel),levels.Count);
                Paint(modes[i],i==(int)mode,true,caption);
            }
            RenderLevels();
            Find<TextBlock>("RouteInfo").Text=L.T(routeHints[(int)Route]);
            Find<TextBlock>("ModeInfo").Text=L.T(modeHints[(int)mode]);
            Find<Border>("Adjust").Visibility=mode==PlaybackMode.Custom?Visibility.Visible:Visibility.Collapsed;
            Find<TextBlock>("Timing").Text=valid?L.F("Ui.Sound.Timing",Choice.Audio,Choice.Video):"";
            Find<Button>("ApplySound").IsEnabled=valid;
            Find<Button>("Align").IsEnabled=audioValid;
            Feedback(valid?null:L.T("Ui.Sound.RangeError"));
            RefreshHealth();
        }
        internal void RefreshHealth(){
            var stream=app.AudioFor(phone);
            var meter=stream==null?new SoundMeter.Health():stream.Meter.Snapshot(stream.Clock.ElapsedMilliseconds);
            bool warning=meter.Frequent;
            Find<Border>("Monitor").Background=C(warning?"FFF4E4":"EDF6F3");
            Find<System.Windows.Shapes.Ellipse>("Light").Fill=C(warning?"D88527":meter.Reporting?"15947E":"829793");
            var state=Find<TextBlock>("Health");
            state.Foreground=C(warning?"99511E":"246155");
            state.Text=L.T(stream==null?"Ui.Sound.Idle":!meter.Reporting?"Ui.Sound.Wait":
                warning?"Ui.Sound.Unstable":meter.Periods>0?"Ui.Sound.Occasional":"Ui.Sound.Stable");
            var details=Find<TextBlock>("Details");
            details.Text=stream==null?L.T("Ui.Sound.IdleTip"):!meter.Reporting?L.T("Ui.Sound.WaitTip"):
                L.F("Ui.Sound.Stats",meter.Periods,meter.MissingMs)+(warning?"  "+L.T(Advice(stream)):"");
            var session=Find<TextBlock>("SessionStats");
            session.Visibility=stream!=null&&(meter.Reporting||meter.SessionMs>0)?Visibility.Visible:Visibility.Collapsed;
            if(stream!=null)session.Text=L.F("Ui.Sound.Session",stream.Profile.Audio,meter.SessionMs);
            int target=Route==SoundRoute.Phone?0:Choice.Video;
            bool main=false,detached=false;
            foreach(var s in app.sessions.Values.Where(s=>app.ForDevice(s,phone)&&s.VideoDelay!=target)){
                if(s.Independent)detached=true;
                else main=true;
            }
            var reopen=Find<Button>("Reopen");
            var normal=app.SessionFor(phone);
            bool can=main&&app.CanReopen(normal);
            reopen.Visibility=can?Visibility.Visible:Visibility.Collapsed;
            reopen.IsEnabled=Find<Button>("ApplySound").IsEnabled;
            var sync=Find<TextBlock>("SyncHint");
            sync.Visibility=main||detached?Visibility.Visible:Visibility.Collapsed;
            sync.Text=(main?L.T(can?"Ui.Sound.ReopenHint":"Ui.Sound.NextWindow"):"")+
                (main&&detached?" ":"")+(detached?L.T("Ui.Sound.NextDetached"):"");
        }
        bool Alive(){
            return !app.closed&&!app.quit&&!app.removingAdb&&!app.busy&&!app.concealed&&
                Connection(app.selected)==Connection(phone)&&!app.selected.Info.Blocked&&Initial==app.AudioFor(phone);
        }
        void Accept(bool reopen){
            if(!Find<Button>("ApplySound").IsEnabled)return;
            if(!Alive()||Initial!=null&&(Initial.Failed||Initial.Client==null||Initial.Client.HasExited)){
                Feedback(L.T("Ui.Sound.Changed"));return;
            }
            var normal=app.SessionFor(phone);
            if(reopen&&!app.CanReopen(normal)){RefreshHealth();return;}
            try{Choice.Save(SoundFolder);}
            catch(Exception ex){
                if(!(ex is IOException||ex is UnauthorizedAccessException))throw;
                // A read-only configuration must not trap the user in a running stream.
                if(Route==SoundRoute.Phone&&Initial!=null){
                    app.SetSound(phone,SoundRoute.Phone);
                    View.Close();app.Note(L.T("Ui.Sound.SaveError"));return;
                }
                Feedback(L.T("Ui.Sound.SaveError"));return;
            }
            Reopen=reopen?normal:null;View.DialogResult=true;
        }
    }
}
