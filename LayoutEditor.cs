using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using Microsoft.Win32;

sealed class LayoutEditor {
    public readonly Window Dialog;
    public GameLayout Apply;
    public bool Stop;
    readonly string path;
    readonly GameBook book;
    GameLayout Current {get{return book.Current;}}
    readonly Canvas board;
    readonly Brush grid;
    readonly TextBox name;
    readonly ListBox list;
    readonly Slider radius,speed,size;
    readonly Grid recorder;
    bool replacing;
    public bool Recording {get{return recorder.Visibility==Visibility.Visible;}}
    public bool HasDraft {get{return dirty&&Apply!=null;}}
    GameKey chosen;
    bool updating,dragging,dirty,loaded=true;
    Point offset;
    T Get<T>(string id) where T:FrameworkElement{return (T)Dialog.FindName(id);}
    Button B(string id){return Get<Button>(id);}
    void Info(string text,bool error=false){
        var line=Get<TextBlock>("Status");line.Text=text;
        line.Foreground=error?Brushes.Firebrick:Brushes.Teal;
    }
    void On(string id,Action action){
        B(id).Click+=delegate{try{action();}catch(Exception e){Info(e.GetBaseException().Message,true);}};
    }
    public LayoutEditor(GameBook library,string file,string target,Func<BitmapSource> capture,bool hasDraft=false){
        book=library;path=file;
        using(var x=Bridge.Resource("layouts.xaml"))Dialog=(Window)XamlReader.Load(x);
        Dialog.MaxHeight=SystemParameters.WorkArea.Height;Dialog.MaxWidth=SystemParameters.WorkArea.Width;
        Dialog.MinHeight=Math.Min(Dialog.MinHeight,Dialog.MaxHeight);Dialog.MinWidth=Math.Min(Dialog.MinWidth,Dialog.MaxWidth);
        board=Get<Canvas>("Board");grid=board.Background;
        name=Get<TextBox>("ProfileName");list=Get<ListBox>("Profiles");recorder=Get<Grid>("Recorder");size=Get<Slider>("SizeSlider");
        radius=Get<Slider>("Radius");speed=Get<Slider>("Speed");
        Get<TextBlock>("Target").Text=target??"离线编辑   ·   先打开「手机投屏」再启用";
        B("Snapshot").IsEnabled=capture!=null;B("Apply").IsEnabled=target!=null;
        list.SelectionChanged+=delegate{
            if(updating||list.SelectedItem==null)return;
            var previous=Current;var next=(GameLayout)list.SelectedItem;
            if(!Rename()){updating=true;list.SelectedItem=previous;updating=false;return;}
            book.Current=next;SelectProfile();
        };
        name.TextChanged+=delegate{if(!updating)dirty=true;};
        name.LostKeyboardFocus+=delegate{if(!updating)Rename();};
        name.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;if(Rename())list.Focus();}};
        Dialog.PreviewKeyDown+=(sender,e)=>{
            if(!Recording||e.Key==Key.System)return;
            e.Handled=true;if(!e.IsRepeat)Record(e.Key);
        };
        size.ValueChanged+=delegate{
            if(updating||chosen==null)return;
            chosen.Scale=size.Value/100;dirty=true;ShowSize();Render();
        };
        board.KeyDown+=(sender,e)=>{
            if(chosen==null)return;
            int dx=e.Key==Key.Left?-1:e.Key==Key.Right?1:0;
            int dy=e.Key==Key.Up?-1:e.Key==Key.Down?1:0;
            if(dx==0&&dy==0)return;
            e.Handled=true;Move(chosen.X*board.Width+dx,chosen.Y*board.Height+dy);
        };
        radius.ValueChanged+=delegate{Adjust();};speed.ValueChanged+=delegate{Adjust();};
        board.MouseMove+=(s,e)=>{if(dragging){Point p=e.GetPosition(board);Move(p.X-offset.X,p.Y-offset.Y);}};
        board.MouseLeftButtonUp+=delegate{dragging=false;board.ReleaseMouseCapture();Render();};
        board.LostMouseCapture+=delegate{if(dragging){dragging=false;Render();}};
        board.MouseLeftButtonDown+=(s,e)=>{board.Focus();var p=e.GetPosition(board);if(chosen!=null)Move(p.X,p.Y);};
        On("New",()=>Create(false));On("Clone",()=>Create(true));On("Delete",Delete);
        On("Preset",delegate{
            if(!Rename())return;
            var preset=GameBook.Genshin();
            var existing=book.Items.FirstOrDefault(x=>x.Export()==preset.Export());
            if(existing==null){
                book.Import(preset.Export());dirty=true;
            }else book.Current=existing;
            SelectProfile();Info(existing==null?"已添加原神预设。原有布局已保留，点击「保存布局」即可保存。":"已选中原神默认布局。");
        });
        On("Import",Import);On("Export",Export);
        On("Add",()=>BeginRecord(false));On("Change",()=>BeginRecord(true));
        On("CancelKey",CancelRecord);
        On("Remove",delegate{if(chosen!=null){Current.Keys.Remove(chosen);chosen=Current.Keys.FirstOrDefault();dirty=true;RefreshKey();Render();}});
        On("Rotate",delegate{
            Current.Portrait=!Current.Portrait;dirty=true;Background(null);
            Info("已切换画布方向，按键位置按比例保留。");
        });
        On("Clear",delegate{Background(null);Info("底图已清除。");});
        B("Snapshot").Click+=async delegate{
            var targetProfile=Current;B("Snapshot").IsEnabled=false;Info("正在读取这台手机的画面…");
            try{var image=await Task.Run(capture);if(loaded&&Current==targetProfile){Background(image);Info("底图仅在本次编辑中显示，不会写入布局。");}}
            catch(Exception e){if(loaded)Info(e.GetBaseException().Message,true);}
            finally{if(loaded)B("Snapshot").IsEnabled=true;}
        };
        On("Save",delegate{Save();});
        On("Apply",delegate{
            if(Current.Keys.Count==0){Info("请先添加按键。",true);return;}
            if(!Rename())return;
            Apply=GameLayout.Parse(Current.Export());
            Dialog.Close();
        });
        On("Stop",delegate{Stop=true;Dialog.Close();});
        Dialog.Closing+=(s,e)=>{
            if(Apply!=null||!dirty||Application.Current.Dispatcher.HasShutdownStarted)return;
            var answer=new AppPrompt(PromptKind.Unsaved,"").Show(Dialog);
            e.Cancel=answer==PromptChoice.Cancel||(answer==PromptChoice.Accept&&!Save());
            if(e.Cancel)Stop=false;
        };
        Dialog.Closed+=delegate{loaded=false;};
        SelectProfile();
        dirty=hasDraft;
        if(hasDraft)Info("保留了本次未保存的修改。退出程序前请点「保存布局」。");
    }
    public void Running(string title){
        B("Stop").Visibility=Visibility.Visible;
        var current=book.Items.FirstOrDefault(x=>x.Name==title);
        if(current!=null){book.Current=current;SelectProfile();}
        Info("使用中 · "+title+(dirty?"    有未保存的修改。":"    可选其他布局直接启用。"));
    }
    void Background(BitmapSource image){
        board.Background=image==null?grid:new ImageBrush(image);
        if(image!=null&&Current.Portrait!=(image.PixelHeight>image.PixelWidth)){
            Current.Portrait=!Current.Portrait;dirty=true;
        }
        double ratio=image==null?(Current.Portrait?380.0/800:800.0/380):(double)image.PixelWidth/image.PixelHeight;
        board.Width=800*Math.Min(ratio,1);board.Height=800/Math.Max(ratio,1);
        B("Rotate").Content=Current.Portrait?"切到横屏":"切到竖屏";
        Get<Border>("PortraitTools").Visibility=Current.Portrait?Visibility.Visible:Visibility.Collapsed;
        B("Clear").Visibility=image==null?Visibility.Collapsed:Visibility.Visible;Render();
    }
    bool Rename(){
        string value=name.Text.Trim();
        if(value==Current.Name)return true;
        if(value.Length==0||book.Items.Any(x=>x!=Current&&x.Name.Equals(value,StringComparison.OrdinalIgnoreCase))){
            Info("请输入不重复的布局名。",true);return false;
        }
        Current.Name=value;dirty=true;updating=true;list.Items.Refresh();updating=false;return true;
    }
    bool Save(){
        if(!Rename())return false;
        try{book.Save(path);dirty=false;Info("已保存 "+book.Items.Count+" 套布局，下次打开会选中「"+Current.Name+"」。");return true;}
        catch(Exception e){Info("保存失败。"+e.Message,true);return false;}
    }
    void Create(bool clone){
        if(!Rename())return;
        book.Import(clone?Current.Export():new GameLayout{Name="新布局",Portrait=Current.Portrait}.Export());
        dirty=true;SelectProfile();name.Focus();name.SelectAll();
    }
    void Delete(){
        if(book.Items.Count<2)return;
        if(new AppPrompt(PromptKind.Delete,Current.Name).Show(Dialog)!=PromptChoice.Accept)return;
        book.Items.Remove(Current);book.Current=book.Items[0];dirty=true;SelectProfile();
    }
    const string Filter="随手投屏布局 (*.json)|*.json";
    void Import(){
        if(!Rename())return;
        var open=new OpenFileDialog{Filter=Filter,Title="导入一套键鼠布局"};
        if(open.ShowDialog(Dialog)!=true)return;
        using(var file=File.OpenRead(open.FileName)){
            if(file.Length>65536)throw new InvalidDataException("布局文件不能超过 64 KB。");
            using(var reader=new StreamReader(file,new UTF8Encoding(false,true)))book.Import(reader.ReadToEnd());
        }
        dirty=true;SelectProfile();Info("已导入「"+Current.Name+"」。请核对位置后保存。");
    }
    void Export(){
        if(!Rename())return;
        string safe=string.Concat(Current.Name.Where(c=>!Path.GetInvalidFileNameChars().Contains(c)));
        var save=new SaveFileDialog{Filter=Filter,FileName="随手投屏-"+safe+".json",DefaultExt=".json",OverwritePrompt=false,Title="分享当前布局"};
        if(save.ShowDialog(Dialog)!=true)return;
        string json=GameLayout.Parse(Current.Export()).Export();
        bool exists=File.Exists(save.FileName);
        if(exists&&new AppPrompt(PromptKind.Overwrite,Path.GetFileName(save.FileName)).Show(Dialog)!=PromptChoice.Accept)return;
        using(var output=new FileStream(save.FileName,exists?FileMode.Create:FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var writer=new StreamWriter(output,new UTF8Encoding(false)))writer.Write(json);
        Info("已导出当前布局，可直接发给其他人导入。");
    }
    void SelectProfile(){
        updating=true;list.ItemsSource=null;list.ItemsSource=book.Items;list.SelectedItem=Current;list.ScrollIntoView(Current);
        name.Text=Current.Name;chosen=Current.Keys.FirstOrDefault();
        radius.Value=Current.Radius*100;speed.Value=Current.Speed*100;B("Delete").IsEnabled=book.Items.Count>1;
        updating=false;Adjust(false);RefreshKey();Background(null);
        Info(Current.Name=="番茄小说"?"← 上一页，→ 或空格下一页。请先在手机上开启点击翻页。":"直接启用可临时试用，保存布局后下次仍可使用。");
    }
    void Adjust(bool changed=true){
        if(updating)return;
        if(changed){Current.Radius=radius.Value/100;Current.Speed=speed.Value/100;dirty=true;Render();}
        Get<TextBlock>("RadiusLabel").Text=radius.Value.ToString("0")+"%";
        Get<TextBlock>("SpeedLabel").Text=speed.Value.ToString("0")+"%";
    }
    void BeginRecord(bool replace){
        if(!replace&&Current.Keys.Count>=40){Info("每套布局最多 40 个按键。",true);return;}
        replacing=replace;
        Get<TextBlock>("RecordTitle").Text=replace?"更换「"+chosen.Label+"」的按键":"按下要添加的键";
        var hint=Get<TextBlock>("RecordHint");
        hint.Foreground=Ink("46645E");hint.Text="直接按键盘，或点击下方按键。灰色表示已占用。";
        var rows=Get<StackPanel>("KeyRows");rows.Children.Clear();
        foreach(string row in new[]{"1234567890","QWERTYUIOP","ASDFGHJKL","ZXCVBNM","LeftShift LeftCtrl Space Tab","Left Up Down Right"}){
            var keys=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            var codes=row.Contains(" ")?row.Split(' '):row.Select(c=>char.IsDigit(c)?"D"+c:c.ToString()).ToArray();
            foreach(string code in codes)keys.Children.Add(Choice(code,false));
            rows.Children.Add(keys);
        }
        var special=Get<System.Windows.Controls.Primitives.UniformGrid>("SpecialKeys");special.Children.Clear();
        foreach(string code in new[]{"WASD","Look","MouseLeft","MouseRight"})special.Children.Add(Choice(code,true));
        Get<Grid>("Workspace").IsEnabled=false;recorder.Visibility=Visibility.Visible;
        recorder.UpdateLayout();recorder.Focus();
    }
    Button Choice(string code,bool special){
        var label=new GameKey(code,0,0).Label;
        var b=new Button{Content=code=="WASD"?"WASD 摇杆":code=="Look"?"鼠标视角":special?"鼠标"+label:label,
            Margin=new Thickness(3),Height=36,Padding=new Thickness(2),Focusable=false,
            IsEnabled=Current.Free(code,replacing?chosen:null),Tag=code};
        if(!special){
            b.Width=code=="Space"?156:label.Length>1?83:44;
            b.Background=Ink(b.IsEnabled?"F2FAF8":"567477");b.Foreground=Ink(b.IsEnabled?"133B39":"FFFFFF");
        }
        b.Click+=delegate{Assign(code);};return b;
    }
    void CancelRecord(){
        recorder.Visibility=Visibility.Collapsed;Get<Grid>("Workspace").IsEnabled=true;board.Focus();
    }
    public void Record(Key key){
        if(!Recording)return;
        if(key==Key.Escape){CancelRecord();return;}
        Assign(key.ToString());
    }
    void Assign(string code){
        if(!Current.Free(code,replacing?chosen:null)){
            var message=Get<TextBlock>("RecordHint");
            message.Foreground=Ink("AE4631");
            message.Text=GameLayout.Options.Contains(code)?"该键已占用。WASD 摇杆会占用四个方向键，请换一个键。":"暂不支持这个键，请选择面板上的按键。";
            return;
        }
        if(replacing)chosen.Key=code;
        else{
            // Prefer the nearest unoccupied spot to the center when adding several keys.
            var spots=from i in Enumerable.Range(-4,9) from j in Enumerable.Range(-2,5)
                      let x=.5+i*.1 let y=.5+j*.18
                      orderby i*i+j*j select new GameKey(code,x,y);
            chosen=spots.FirstOrDefault(p=>!Current.Keys.Any(k=>Math.Abs(k.X-p.X)<.075&&Math.Abs(k.Y-p.Y)<.14))??new GameKey(code,.5,.5);
            Current.Keys.Add(chosen);
        }
        dirty=true;CancelRecord();RefreshKey();Render();
        Info("已设置「"+chosen.Label+"」。拖动到目标位置，滚轮调整大小。");
    }
    void ShowSize(){Get<TextBlock>("SizeLabel").Text=chosen==null?"—":size.Value.ToString("0")+"%";}
    void RefreshKey(){
        updating=true;
        B("Change").Content=chosen==null?"更换按键":"换键  ·  "+chosen.Label;
        B("Change").IsEnabled=B("Remove").IsEnabled=size.IsEnabled=chosen!=null;
        size.Value=chosen==null?100:chosen.Scale*100;ShowSize();
        Get<StackPanel>("StickOptions").Visibility=chosen!=null&&chosen.Key=="WASD"?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("LookOptions").Visibility=chosen!=null&&chosen.Key=="Look"?Visibility.Visible:Visibility.Collapsed;
        PositionHint();updating=false;
    }
    void PositionHint(){
        Get<TextBlock>("Hint").Text=chosen==null?"点「添加按键」后直接按键盘，或选择鼠标、摇杆和视角。":
            "双击换键   ·   滚轮调大小   ·   方向键微调   ·   触点中心   X "+chosen.X.ToString("0.0%")+"   Y "+chosen.Y.ToString("0.0%");
    }
    void Move(double x,double y){
        chosen.X=Math.Max(0,Math.Min(1,x/board.Width));chosen.Y=Math.Max(0,Math.Min(1,y/board.Height));
        dirty=true;Render();PositionHint();
    }
    static Brush Ink(string hex){return (Brush)new BrushConverter().ConvertFromString("#"+hex);}
    void Place(FrameworkElement item,GameKey k){
        Canvas.SetLeft(item,k.X*board.Width-item.Width/2);Canvas.SetTop(item,k.Y*board.Height-item.Height/2);
        board.Children.Add(item);
    }
    void RenderList(){
        var list=Get<StackPanel>("PortraitKeys");list.Children.Clear();
        bool novel=Current.Name=="番茄小说";
        Get<TextBlock>("PortraitTip").Text=novel?"手机开启点击翻页后，把按键拖到书页对应区域。可按阅读习惯交换左右。":"点击列表选中按键，在画布中拖动或用方向键微调位置。";
        foreach(var k in Current.Keys){
            bool selected=k==chosen;
            var row=new Grid{Width=182};
            row.Children.Add(new TextBlock{Text=k.Label,FontSize=16,FontWeight=FontWeights.Bold});
            string value=novel&&k.X<.33?"上一页":novel&&k.X>.67?"下一页":k.X.ToString("0%")+"  ·  "+k.Y.ToString("0%");
            row.Children.Add(new TextBlock{Text=value,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center});
            var b=new Button{Content=row,Margin=new Thickness(0,4,0,4),Padding=new Thickness(6,11,6,11),
                Foreground=selected?Brushes.White:Ink("096459"),Background=selected?Ink("08796B"):Brushes.White};
            b.Click+=delegate{chosen=k;board.Focus();RefreshKey();Render();};
            list.Children.Add(b);
        }
    }
    void Render(){
        board.Children.Clear();
        Get<TextBlock>("Shortcuts").Text=Current.Get("Look")!=null?"F8 显示键位    ·    F9 进入视角，再按停用    ·    Esc 安卓返回":"F8 显示键位    ·    F9 停用映射    ·    Esc 安卓返回";
        if(Current.Portrait&&!dragging)RenderList();
        foreach(var k in Current.Keys.OrderBy(key=>key==chosen)){
            bool focus=chosen==k,stick=k.Key=="WASD",look=k.Key=="Look";
            var color=Ink(focus?"73FFCE":look?"98C8FF":"E7FAF9");
            if(stick||look){
                double d=stick?Current.Radius*Math.Min(board.Width,board.Height)*2:92;
                Place(new System.Windows.Shapes.Ellipse{Width=d,Height=d,Stroke=color,StrokeThickness=1.4,Fill=Ink("245CDECD"),
                    StrokeDashArray=new DoubleCollection{4,3},IsHitTestVisible=false},k);
            }
            double dKey=k.Diameter;
            var badge=new Border{Width=dKey,Height=dKey,CornerRadius=new CornerRadius(dKey/2),
                Background=Ink(focus?"7CFFD1":look?"E2335383":"E3264D53"),BorderBrush=color,BorderThickness=new Thickness(1.6),Cursor=Cursors.SizeAll,
                ToolTip="双击换键，滚轮调大小，方向键微调位置",Tag=k};
            var body=new Grid{IsHitTestVisible=false};
            body.Children.Add(new Viewbox{StretchDirection=StretchDirection.DownOnly,Margin=new Thickness(3),
                Child=new TextBlock{Text=k.Label,Foreground=focus?Ink("104339"):Brushes.White,FontSize=Math.Max(11,Math.Min(19,dKey*.42)),FontWeight=FontWeights.Bold}});
            if(focus&&dragging){
                badge.Background=Ink("1A7CFFD1");body.Children.Clear();
                body.Children.Add(new Border{Background=Ink("75FFD4"),Width=14,Height=2});
                body.Children.Add(new Border{Background=Ink("75FFD4"),Width=2,Height=14});
            }
            badge.Child=body;
            badge.MouseWheel+=(s,e)=>{
                e.Handled=true;chosen=k;board.Focus();RefreshKey();size.Value=Math.Max(45,Math.Min(200,size.Value+Math.Sign(e.Delta)*5));Render();
            };
            badge.MouseLeftButtonDown+=(s,e)=>{
                e.Handled=true;board.Focus();chosen=k;RefreshKey();
                if(e.ClickCount==2){BeginRecord(true);Render();return;}
                var p=e.GetPosition(board);offset=new Point(p.X-k.X*board.Width,p.Y-k.Y*board.Height);
                dragging=board.CaptureMouse();Render();
            };
            Place(badge,k);
            if(focus){
                // Extend alignment ticks beyond the circle so labels never obscure the axes.
                double r=dKey/2;
                foreach(int sign in new[]{-1,1}){
                    var horizontal=new Border{Width=6,Height=2,Background=color,IsHitTestVisible=false};
                    Place(horizontal,k);Canvas.SetLeft(horizontal,k.X*board.Width+sign*(r+5)-3);
                    var vertical=new Border{Width=2,Height=6,Background=color,IsHitTestVisible=false};
                    Place(vertical,k);Canvas.SetTop(vertical,k.Y*board.Height+sign*(r+5)-3);
                }
            }
        }
    }
}
