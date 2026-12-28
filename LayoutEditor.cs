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
    readonly CheckBox dynamicStick;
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
        using(var x=Bridge.Resource("layouts.xaml"))Dialog=L.Load(x);
        Dialog.MaxHeight=SystemParameters.WorkArea.Height;Dialog.MaxWidth=SystemParameters.WorkArea.Width;
        Dialog.MinHeight=Math.Min(Dialog.MinHeight,Dialog.MaxHeight);Dialog.MinWidth=Math.Min(Dialog.MinWidth,Dialog.MaxWidth);
        board=Get<Canvas>("Board");grid=board.Background;
        name=Get<TextBox>("ProfileName");list=Get<ListBox>("Profiles");recorder=Get<Grid>("Recorder");size=Get<Slider>("SizeSlider");
        radius=Get<Slider>("Radius");speed=Get<Slider>("Speed");
        dynamicStick=Get<CheckBox>("DynamicStick");
        dynamicStick.Checked+=StickChanged;dynamicStick.Unchecked+=StickChanged;
        Get<TextBlock>("Target").Text=target??L.T("Ui.LayoutEditor.OfflineEditorStartMirrorControlTo");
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
            SelectProfile();Info(existing==null?L.T("Ui.LayoutEditor.GenshinPresetAddedExistingLayoutsAre"):L.T("Ui.LayoutEditor.DefaultGenshinImpactLayoutSelected"));
        });
        On("Import",Import);On("Export",Export);
        On("Add",()=>BeginRecord(false));On("Change",()=>BeginRecord(true));
        On("CancelKey",CancelRecord);
        On("Remove",delegate{
            if(chosen==null)return;
            if(chosen.Key=="WASD")Current.DynamicStick=false;
            Current.Keys.Remove(chosen);chosen=Current.Keys.FirstOrDefault();dirty=true;RefreshKey();Render();
        });
        On("Rotate",delegate{
            Current.Portrait=!Current.Portrait;dirty=true;Background(null);
            Info(L.T("Ui.LayoutEditor.CanvasRotatedKeyPositionsScaledTo"));
        });
        On("Clear",delegate{Background(null);Info(L.T("Ui.LayoutEditor.BackgroundCleared"));});
        B("Snapshot").Click+=async delegate{
            var targetProfile=Current;B("Snapshot").IsEnabled=false;Info(L.T("Ui.LayoutEditor.CapturingThePhoneScreen"));
            try{var image=await Task.Run(capture);if(loaded&&Current==targetProfile){Background(image);Info(L.T("Ui.LayoutEditor.TheBackgroundIsOnlyUsedFor"));}}
            catch(Exception e){if(loaded)Info(e.GetBaseException().Message,true);}
            finally{if(loaded)B("Snapshot").IsEnabled=true;}
        };
        On("Save",delegate{Save();});
        On("Apply",delegate{
            if(Current.Keys.Count==0){Info(L.T("Ui.LayoutEditor.AddAKeyFirst"),true);return;}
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
        if(hasDraft)Info(L.T("Ui.LayoutEditor.YourUnsavedChangesAreStillHere"));
    }
    public void Running(string title){
        B("Stop").Visibility=Visibility.Visible;
        var current=book.Items.FirstOrDefault(x=>x.Name==title);
        if(current!=null){book.Current=current;SelectProfile();}
        Info(L.T("Ui.LayoutEditor.Active")+GameLayout.Display(title)+(dirty?L.T("Ui.LayoutEditor.UnsavedChanges"):L.T("Ui.LayoutEditor.YouCanSwitchToAnotherLayout")));
    }
    void Background(BitmapSource image){
        board.Background=image==null?grid:new ImageBrush(image);
        if(image!=null&&Current.Portrait!=(image.PixelHeight>image.PixelWidth)){
            Current.Portrait=!Current.Portrait;dirty=true;
        }
        double ratio=image==null?(Current.Portrait?380.0/800:800.0/380):(double)image.PixelWidth/image.PixelHeight;
        board.Width=800*Math.Min(ratio,1);board.Height=800/Math.Max(ratio,1);
        B("Rotate").Content=Current.Portrait?L.T("Ui.LayoutEditor.Landscape"):L.T("Ui.Layouts.Portrait");
        Get<Border>("PortraitTools").Visibility=Current.Portrait?Visibility.Visible:Visibility.Collapsed;
        B("Clear").Visibility=image==null?Visibility.Collapsed:Visibility.Visible;Render();
    }
    bool Rename(){
        string value=name.Text.Trim();
        if(value==Current.DisplayName||value==Current.Name)return true;
        if(value.Length==0||book.Items.Any(x=>x!=Current&&(x.Name.Equals(value,StringComparison.OrdinalIgnoreCase)||x.DisplayName.Equals(value,StringComparison.OrdinalIgnoreCase)))){
            Info(L.T("Ui.LayoutEditor.EnterAUniqueLayoutName"),true);return false;
        }
        Current.Name=value;dirty=true;updating=true;list.Items.Refresh();updating=false;return true;
    }
    bool Save(){
        if(!Rename())return false;
        try{book.Save(path);dirty=false;Info(L.F("Ui.LayoutEditor.LayoutsSavedWillBeSelectedNext",book.Items.Count,Current.DisplayName));return true;}
        catch(Exception e){Info(L.T("Ui.LayoutEditor.CouldntSave")+e.Message,true);return false;}
    }
    void Create(bool clone){
        if(!Rename())return;
        book.Import(clone?Current.Export():new GameLayout{Name=L.T("Ui.LayoutEditor.NewLayout"),Portrait=Current.Portrait}.Export());
        dirty=true;SelectProfile();name.Focus();name.SelectAll();
    }
    void Delete(){
        if(book.Items.Count<2)return;
        if(new AppPrompt(PromptKind.Delete,Current.DisplayName).Show(Dialog)!=PromptChoice.Accept)return;
        book.Items.Remove(Current);book.Current=book.Items[0];dirty=true;SelectProfile();
    }
    static string Filter {get{return L.T("Ui.LayoutEditor.AppLayoutJsonJson");}}
    void Import(){
        if(!Rename())return;
        var open=new OpenFileDialog{Filter=Filter,Title=L.T("Ui.LayoutEditor.ImportAKeyLayout")};
        if(open.ShowDialog(Dialog)!=true)return;
        using(var file=File.OpenRead(open.FileName)){
            if(file.Length>65536)throw new InvalidDataException(L.T("Ui.LayoutEditor.LayoutFilesMustBe64KB"));
            using(var reader=new StreamReader(file,new UTF8Encoding(false,true)))book.Import(reader.ReadToEnd());
        }
        dirty=true;SelectProfile();Info(L.F("Ui.LayoutEditor.ImportedCheckThePositionsBeforeSaving",Current.DisplayName));
    }
    void Export(){
        if(!Rename())return;
        string safe=string.Concat(Current.DisplayName.Where(c=>!Path.GetInvalidFileNameChars().Contains(c)));
        var save=new SaveFileDialog{Filter=Filter,FileName=L.T("Ui.LayoutEditor.App")+safe+".json",DefaultExt=".json",OverwritePrompt=false,Title=L.T("Ui.LayoutEditor.ShareCurrentLayout")};
        if(save.ShowDialog(Dialog)!=true)return;
        string json=GameLayout.Parse(Current.Export()).Export();
        bool exists=File.Exists(save.FileName);
        if(exists&&new AppPrompt(PromptKind.Overwrite,Path.GetFileName(save.FileName)).Show(Dialog)!=PromptChoice.Accept)return;
        using(var output=new FileStream(save.FileName,exists?FileMode.Create:FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var writer=new StreamWriter(output,new UTF8Encoding(false)))writer.Write(json);
        Info(L.T("Ui.LayoutEditor.LayoutExportedSendTheFileTo"));
    }
    void SelectProfile(){
        updating=true;list.ItemsSource=null;list.ItemsSource=book.Items;list.SelectedItem=Current;list.ScrollIntoView(Current);
        name.Text=Current.DisplayName;chosen=Current.Keys.FirstOrDefault();
        radius.Value=Current.Radius*100;speed.Value=Current.Speed*100;B("Delete").IsEnabled=book.Items.Count>1;
        updating=false;Adjust(false);RefreshKey();Background(null);
        Info(Current.Name=="番茄小说"?L.T("Ui.LayoutEditor.EnableTapToTurnOnYour"):L.T("Ui.Layouts.TryALayoutImmediatelySaveIt"));
    }
    void Adjust(bool changed=true){
        if(updating)return;
        if(changed){Current.Radius=radius.Value/100;Current.Speed=speed.Value/100;dirty=true;Render();}
        Get<TextBlock>("RadiusLabel").Text=radius.Value.ToString("0",L.Culture)+"%";
        Get<TextBlock>("SpeedLabel").Text=speed.Value.ToString("0",L.Culture)+"%";
    }
    void StickChanged(object sender,RoutedEventArgs e){
        if(updating||chosen==null||chosen.Key!="WASD")return;
        Current.DynamicStick=dynamicStick.IsChecked==true;dirty=true;
    }
    void BeginRecord(bool replace){
        if(!replace&&Current.Keys.Count>=40){Info(L.T("Ui.LayoutEditor.EachLayoutSupportsUpTo40"),true);return;}
        replacing=replace;
        Get<TextBlock>("RecordTitle").Text=replace?L.F("Ui.LayoutEditor.Rebind",chosen.Label):L.T("Ui.LayoutEditor.PressAKeyToAdd");
        var hint=Get<TextBlock>("RecordHint");
        hint.Foreground=Ink("46645E");hint.Text=L.T("Ui.LayoutEditor.PressAKeyOrClickOne");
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
        var b=new Button{Content=code=="WASD"?L.T("Ui.LayoutEditor.WASDStick"):code=="Look"?L.T("Ui.LayoutEditor.MouseLook"):special?L.F("Ui.LayoutEditor.MouseButton",label):label,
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
            message.Text=GameLayout.Options.Contains(code)?L.T("Ui.LayoutEditor.KeyInUseTheWASDStick"):L.T("Ui.LayoutEditor.UnsupportedKeyChooseOneFromThe");
            return;
        }
        if(replacing){
            if(chosen.Key=="WASD"&&code!="WASD")Current.DynamicStick=false;
            chosen.Key=code;
        }
        else{
            // Prefer the nearest unoccupied spot to the center when adding several keys.
            var spots=from i in Enumerable.Range(-4,9) from j in Enumerable.Range(-2,5)
                      let x=.5+i*.1 let y=.5+j*.18
                      orderby i*i+j*j select new GameKey(code,x,y);
            chosen=spots.FirstOrDefault(p=>!Current.Keys.Any(k=>Math.Abs(k.X-p.X)<.075&&Math.Abs(k.Y-p.Y)<.14))??new GameKey(code,.5,.5);
            Current.Keys.Add(chosen);
        }
        dirty=true;CancelRecord();RefreshKey();Render();
        Info(L.F("Ui.LayoutEditor.SetDragToPositionItAnd",chosen.Label));
    }
    void ShowSize(){Get<TextBlock>("SizeLabel").Text=chosen==null?"—":size.Value.ToString("0",L.Culture)+"%";}
    void RefreshKey(){
        updating=true;
        B("Change").Content=chosen==null?L.T("Ui.Layouts.Rebind"):L.T("Ui.LayoutEditor.Rebind2")+chosen.Label;
        B("Change").IsEnabled=B("Remove").IsEnabled=size.IsEnabled=chosen!=null;
        size.Value=chosen==null?100:chosen.Scale*100;ShowSize();
        dynamicStick.IsChecked=Current.DynamicStick;
        Get<StackPanel>("StickOptions").Visibility=chosen!=null&&chosen.Key=="WASD"?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("LookOptions").Visibility=chosen!=null&&chosen.Key=="Look"?Visibility.Visible:Visibility.Collapsed;
        PositionHint();updating=false;
    }
    void PositionHint(){
        Get<TextBlock>("Hint").Text=chosen==null?L.T("Ui.LayoutEditor.SelectAddKeyThenPressA"):
            L.T("Ui.LayoutEditor.DoubleClickToRebindScrollTo")+chosen.X.ToString("0.0%",L.Culture)+"   Y "+chosen.Y.ToString("0.0%",L.Culture);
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
        Get<TextBlock>("PortraitTip").Text=novel?L.T("Ui.LayoutEditor.EnableTapToTurnOnYour2"):L.T("Ui.LayoutEditor.SelectAKeyInTheList");
        foreach(var k in Current.Keys){
            bool selected=k==chosen;
            var row=new Grid{Width=182};
            row.Children.Add(new TextBlock{Text=k.Label,FontSize=16,FontWeight=FontWeights.Bold});
            string value=novel&&k.X<.33?L.T("Ui.LayoutEditor.PrevPage"):novel&&k.X>.67?L.T("Ui.LayoutEditor.NextPage"):k.X.ToString("0%",L.Culture)+"  ·  "+k.Y.ToString("0%",L.Culture);
            row.Children.Add(new TextBlock{Text=value,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center});
            var b=new Button{Content=row,Margin=new Thickness(0,4,0,4),Padding=new Thickness(6,11,6,11),
                Foreground=selected?Brushes.White:Ink("096459"),Background=selected?Ink("08796B"):Brushes.White};
            b.Click+=delegate{chosen=k;board.Focus();RefreshKey();Render();};
            list.Children.Add(b);
        }
    }
    void Render(){
        board.Children.Clear();
        Get<TextBlock>("Shortcuts").Text=Current.Get("Look")!=null?L.T("Ui.Layouts.F8ShowKeysF9CameraAgain"):L.T("Ui.LayoutEditor.F8ShowKeysF9StopMapping");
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
                ToolTip=L.T("Ui.LayoutEditor.DoubleClickToRebindScrollTo2"),Tag=k};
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
