using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Globalization;
using System.Threading.Tasks;
using System.Diagnostics;

internal partial class Wizard {
    bool useVirtual=true,localCursor=true;
    int baseDpi=800,targetDpi=400;
    double Scale {get{return (double)targetDpi/baseDpi;}}
    static string MouseFile {get{return Path.Combine(Path.GetDirectoryName(memoryPath),"mouse.txt");}}
    static bool ValidDpi(int source,int target){
        return source>=100&&source<=100000&&target>=source*0.1&&target<=source*2;
    }
    void ReadMouse(){
        try{
            var parts=File.ReadAllLines(MouseFile);int src,dest;
            if(Profile.MouseSettings(parts) && int.TryParse(parts[1],out src) && int.TryParse(parts[2],out dest)&&ValidDpi(src,dest)){
                navigationEnabled=parts.Length<5||parts[4]!="no-nav";
                useVirtual=parts[0]=="virtual";localCursor=parts.Length<4||parts[3]!="relative";baseDpi=src;targetDpi=dest;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    bool AdvancedOpen {get{return Find<Grid>("AdvancedLayer").Visibility==Visibility.Visible;}}
    void MouseSetup(){
        ReadMouse();
        Find<Button>("MouseOptions").Click+=delegate{MouseSettings();};
        Find<Button>("AdvancedClose").Click+=delegate{CloseAdvanced();};
        Find<Border>("AdvancedShade").MouseLeftButtonDown+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs e){
            e.Handled=true;CloseAdvanced();
        };
        win.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){
            if(AdvancedOpen&&e.Key==System.Windows.Input.Key.Escape){e.Handled=true;CloseAdvanced();}
        };
        ModeBar();
    }
    void ModeBar(){
        UpdateWindowControls();
        var session=SessionFor(selected);
        string label;
        if(session!=null&&session.Game!=null)label=L.T("Ui.Mouse.Mapping")+session.Game.Layout.DisplayName.Substring(0,Math.Min(6,session.Game.Layout.DisplayName.Length));
        else if(session!=null&&!session.Control)label=L.T("Ui.Mouse.ViewOnly");
        else if(session!=null&&session.Fallback)label=L.T("Ui.Mouse.DirectTouchThisTime");
        else if(!(session==null?useVirtual:session.Virtual))label=L.T("Ui.Compatibility.DirectTouch");
        else if(session==null?localCursor:session.Local)label=L.T("Ui.Mouse.VirtualMouseLocalCursor");
        else label=L.T("Ui.Mouse.Compatibility")+Math.Round(100*(session==null?Scale:session.Scale))+"%";
        Find<TextBlock>("ActiveMouse").Text=label;
    }
    string ModeHint(){
        var game=SessionFor(selected);
        if(game!=null&&game.Game!=null)return L.F("Ui.Mouse.ActiveF8ShowsKeysEscSends",game.Game.Layout.DisplayName,game.Game.Layout.Get("Look")!=null?L.T("Ui.Mouse.F9EnablesCameraControlPressIt"):L.T("Ui.Mouse.F9StopsMapping"));
        if(!useVirtual)return L.T("Ui.Mouse.DirectTouchIsActiveOpenAdvanced");
        return localCursor?L.T("Ui.Mouse.ClickToTapDragToTurn"):L.T("Ui.Mouse.CompatibilityModeUsesThePhonesCursor");
    }
    bool Changed(){
        var s=SessionFor(selected);
        return s!=null&&s.Control&&(s.Virtual!=useVirtual || (useVirtual&&(s.Local!=localCursor||(!localCursor&&Math.Abs(Scale-s.Scale)>.000001))));
    }
    void ChooseMode(bool v){
        useVirtual=v;
        ModeBar();
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(MouseFile));
            File.WriteAllLines(MouseFile,new[]{v?"virtual":"direct",baseDpi.ToString(),targetDpi.ToString(),localCursor?"local":"relative",navigationEnabled?"nav":"no-nav"});
        }catch(Exception){Note(L.T("Ui.Mouse.AppliedForThisSessionButCouldnt"));return;}
        Note(Changed()?L.T("Ui.Mouse.SavedCloseAndReopenTheMirror"):ModeHint(),false);
    }
    enum ControlMode { Local, Relative, Direct }
    FrameworkElement MousePanel(bool denied){
        var layout=new DockPanel();
        var choice=new System.Windows.Controls.Primitives.UniformGrid{Columns=3};
        var tabs=Box(choice,"EDF4F1",4);
        tabs.Margin=new Thickness(0,0,0,14);
        DockPanel.SetDock(tabs,Dock.Top);layout.Children.Add(tabs);
        var s=new StackPanel();
        var scroll=new ScrollViewer{Content=s,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        var mode=!useVirtual?ControlMode.Direct:localCursor?ControlMode.Local:ControlMode.Relative;
        Action render=null;
        var native=Btn(L.T("Ui.Mouse.VirtualMouseRecommended"),()=>{mode=ControlMode.Local;render();});
        var relative=Btn(L.T("Ui.Mouse.CompatibilityDPI"),()=>{mode=ControlMode.Relative;render();});
        var direct=Btn(L.T("Ui.Compatibility.DirectTouch"),()=>{mode=ControlMode.Direct;render();});
        foreach(var b in new[]{native,relative,direct}){
            b.MinHeight=38;b.Padding=new Thickness(5,6,5,6);b.Margin=new Thickness(1,0,1,0);choice.Children.Add(b);
        }
        var localPanel=new StackPanel();
        localPanel.Children.Add(Txt(L.T("Ui.Mouse.UseThePCCursor"),17,"096459",true));
        var localInfo=Txt(L.T("Ui.Mouse.FollowsWindowsMouseSpeedNoSetup"),14);
        localInfo.Margin=new Thickness(0,6,0,0);localPanel.Children.Add(localInfo);
        var gestures=new System.Windows.Controls.Primitives.UniformGrid{Columns=3,Margin=new Thickness(0,15,0,0)};
        foreach(string label in new[]{L.T("Ui.Mouse.LeftClickToTap"),L.T("Ui.Mouse.DragToTurnPages"),L.T("Ui.Mouse.ScrollToSwipe")}){
            var title=Txt(label,14,"12665D",true);title.HorizontalAlignment=HorizontalAlignment.Center;
            var chip=Box(title,"FFFFFF",9);chip.Margin=new Thickness(2,0,2,0);gestures.Children.Add(chip);
        }
        localPanel.Children.Add(gestures);
        var localBox=Box(localPanel,"EFF6F4",16);s.Children.Add(localBox);
        var setup=new StackPanel();
        if(denied)setup.Children.Add(Box(Txt(L.T("Ui.Mouse.DirectTouchIsBlockedSwitchTo"),14,"924816",true),"FFF3DE",10));
        var current=selected==null?brand:BrandGuide.ById(selected.Info.GuideId);
        if(current.Id=="xiaomi"){
        setup.Children.Add(Txt(L.T("Ui.Mouse.DirectTouchOnXiaomiPhones"),17,"153F3A",true));
        var intro=Txt(L.T("Ui.Mouse.AuthorizedPCsCanSimulateTapsAnd"),14,"456561");
        intro.Margin=new Thickness(0,4,0,10);setup.Children.Add(intro);
        Action<string,string> step=(title,copy)=>{
            setup.Children.Add(Txt(title,15,"0B6C60",true));
            var text=Txt(copy,14);text.Margin=new Thickness(0,3,0,8);setup.Children.Add(text);
        };
        step(L.T("Ui.Mouse.EnableSecurity"),L.T("Ui.Mouse.GoToSettingsAdditionalSettingsDeveloper"));
        var security=Example(Guide.Security,320);security.Margin=new Thickness(0,0,0,10);setup.Children.Add(security);
        step(L.T("Ui.Mouse.RestartPhone"),L.T("Ui.Mouse.SaveYourWorkAndChooseRestart"));
        step(L.T("Ui.Mouse.ReconnectPhone"),L.T("Ui.Mouse.UnlockYourPhoneReconnectToThe"));
        }else{
            setup.Children.Add(Txt(L.T("Ui.Compatibility.DirectTouch"),17,"153F3A",true));
            setup.Children.Add(Txt(L.T("Ui.Mouse.ThisModeUsesAndroidDebuggingPermissions"),14));
            setup.Children.Add(Txt(L.T("Ui.Brands.Settings")+current.Menu,15,"0B6C60",true));
            setup.Children.Add(Txt(L.T("Ui.Mouse.KeepWirelessDebuggingOnAndFollow"),14));
        }
        s.Children.Add(setup);
        var panel=new StackPanel();
        var percent=Txt("",21,"026A5A",true);percent.HorizontalAlignment=HorizontalAlignment.Center;
        panel.Children.Add(percent);
        var slider=new Slider{Minimum=10,Maximum=200,TickFrequency=5,SmallChange=5,LargeChange=10,IsSnapToTickEnabled=true,Margin=new Thickness(5,10,5,8),Value=Scale*100};
        System.Windows.Automation.AutomationProperties.SetName(slider,L.T("Ui.Mouse.VirtualMouseSpeedInPercent"));
        panel.Children.Add(slider);
        TextBox src=null,dest=null;
        var presets=new System.Windows.Controls.Primitives.UniformGrid{Columns=4,Rows=1};
        foreach(int n in new[]{25,50,75,100}){
            int amount=n;
            var b=Btn(n==100?L.T("Ui.Mouse.Default"):n+"%",()=>{slider.Value=amount;int a;if(int.TryParse(src.Text,out a)&&a>=100&&a<=100000)dest.Text=((int)Math.Round(a*amount/100.0)).ToString();});
            b.Margin=new Thickness(3,1,3,6);b.MinHeight=33;b.Padding=new Thickness(4);b.Background=Brushes.White;
            presets.Children.Add(b);
        }
        panel.Children.Add(presets);
        var fields=new System.Windows.Controls.Primitives.UniformGrid{Columns=2,Rows=1};
        Func<string,TextBox> field=title=>{
            var col=new StackPanel{Margin=new Thickness(4,6,4,0)};
            col.Children.Add(Txt(title,14,"163B39",true));
            var input=new TextBox{FontSize=17,MaxLength=6,Height=39,Padding=new Thickness(9,5,9,5),Margin=new Thickness(0,5,0,0),VerticalContentAlignment=VerticalAlignment.Center,BorderBrush=C("A7C4BC")};
            System.Windows.Automation.AutomationProperties.SetName(input,title);
            col.Children.Add(input);fields.Children.Add(col);return input;
        };
        src=field(L.T("Ui.Mouse.CurrentMouseDPI"));dest=field(L.T("Ui.Mouse.TargetDPI"));
        src.Text=baseDpi.ToString();dest.Text=targetDpi.ToString();
        panel.Children.Add(fields);var legacyBox=Box(panel,"EFF6F4",14);s.Children.Add(legacyBox);
        var info=Txt("",13,"456561");
        info.TextWrapping=TextWrapping.Wrap;s.Children.Add(info);
        var warning=Txt("",13,"A24A19");warning.TextWrapping=TextWrapping.Wrap;warning.Margin=new Thickness(0,7,0,9);s.Children.Add(warning);
        var navigation=new CheckBox{Content=L.T("Ui.Nav.Show"),IsChecked=navigationEnabled,ToolTip=L.T("Ui.Nav.Hint"),
            Foreground=C("265A52"),FontSize=13,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,4,0,6)};
        s.Children.Add(navigation);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var autoCheck=new CheckBox{Content=L.T("Ui.Mouse.CheckForUpdatesAtStartup"),IsChecked=updates.Enabled,ToolTip=L.T("Ui.Mouse.ChecksOnceADayAndTries"),
            Foreground=C("265A52"),FontSize=13,VerticalAlignment=VerticalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
        var cancel=Btn(L.T("Ui.Tray.Cancel"),CloseAdvanced);cancel.Margin=new Thickness(0,0,10,0);
        var confirm=Btn(L.T("Ui.Mouse.SaveSettings"),()=>{
            int a=0,b=0;
            if(mode==ControlMode.Relative&&(!int.TryParse(src.Text,out a)||!int.TryParse(dest.Text,out b)||!ValidDpi(a,b)))return;
            SetAutomatic(autoCheck.IsChecked==true);
            ShowNavigation(navigation.IsChecked==true);
            if(mode==ControlMode.Direct){ChooseMode(false);CloseAdvanced();return;}
            if(mode==ControlMode.Local){localCursor=true;ChooseMode(true);CloseAdvanced();return;}
            localCursor=false;baseDpi=a;targetDpi=b;ChooseMode(true);CloseAdvanced();
        },true);
        actions.Margin=new Thickness(0,10,0,0);actions.Children.Add(cancel);actions.Children.Add(confirm);
        var footer=new DockPanel();
        DockPanel.SetDock(actions,Dock.Right);footer.Children.Add(actions);
        autoCheck.Margin=new Thickness(0,10,0,0);footer.Children.Add(autoCheck);
        DockPanel.SetDock(footer,Dock.Bottom);layout.Children.Add(footer);layout.Children.Add(scroll);
        bool updating=false;
        Action refresh=()=>{
            if(updating)return;
            int a,b;
            if(!int.TryParse(src.Text,out a)||!int.TryParse(dest.Text,out b)||!ValidDpi(a,b)){
                confirm.IsEnabled=false;percent.Text="—";
                warning.Text=L.T("Ui.Mouse.EnterACurrentDPIOf100");return;
            }
            updating=true;
            double speed=100.0*b/a;
            slider.Value=speed;
            percent.Text=L.T("Ui.Mouse.PointerSpeed")+speed.ToString("0.#",L.Culture)+"%";
            warning.Text=L.T("Ui.Mouse.AppliesTheNextTimeYouStart");warning.Foreground=C("43655C");confirm.IsEnabled=true;
            updating=false;
        };
        src.TextChanged+=delegate{warning.Foreground=C("A24A19");refresh();};
        dest.TextChanged+=delegate{warning.Foreground=C("A24A19");refresh();};
        slider.ValueChanged+=delegate{
            if(updating)return;
            int a;if(!int.TryParse(src.Text,out a)||a<100||a>100000)return;
            updating=true;dest.Text=((int)Math.Max(Math.Ceiling(a*.1),Math.Round(a*slider.Value/100))).ToString();updating=false;
            refresh();
        };
        render=()=>{
            var buttons=new[]{native,relative,direct};
            for(int i=0;i<buttons.Length;i++){
                bool active=i==(int)mode;
                buttons[i].Background=active?C("08796B"):Brushes.Transparent;
                buttons[i].Foreground=C(active?"FFFFFF":"345954");
            }
            localBox.Visibility=mode==ControlMode.Local?Visibility.Visible:Visibility.Collapsed;
            legacyBox.Visibility=mode==ControlMode.Relative?Visibility.Visible:Visibility.Collapsed;
            setup.Visibility=mode==ControlMode.Direct?Visibility.Visible:Visibility.Collapsed;
            info.Visibility=mode==ControlMode.Direct?Visibility.Collapsed:Visibility.Visible;
            info.Text=mode==ControlMode.Local?L.T("Ui.Mouse.IfTapsDontWorkOrMiss"):L.T("Ui.Mouse.ClickTheMirrorToCaptureThe");
            if(mode==ControlMode.Relative)refresh();
            else{warning.Text=L.T("Ui.Mouse.AppliesTheNextTimeYouStart");warning.Foreground=C("43655C");confirm.IsEnabled=true;}
            scroll.ScrollToTop();
        };
        render();return layout;
    }
    void MouseSettings(bool denied=false){
        Find<Grid>("Home").IsEnabled=false;
        Find<Border>("AdvancedBody").Child=MousePanel(denied);
        Find<Grid>("AdvancedLayer").Visibility=Visibility.Visible;
        Find<Button>("AdvancedClose").Focus();
    }
    void CloseAdvanced(){
        Find<Grid>("AdvancedLayer").Visibility=Visibility.Collapsed;
        Find<Border>("AdvancedBody").Child=null;
        Find<Grid>("Home").IsEnabled=!busy&&detailDevice==null;
        Find<Button>("MouseOptions").Focus();
    }
}
