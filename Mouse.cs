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
            if((parts.Length==3||parts.Length==4) && (parts[0]=="virtual"||parts[0]=="direct") && int.TryParse(parts[1],out src) && int.TryParse(parts[2],out dest)&&ValidDpi(src,dest)){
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
        if(session!=null&&session.Game!=null)label="映射 · "+session.Game.Layout.Name.Substring(0,Math.Min(6,session.Game.Layout.Name.Length));
        else if(session!=null&&!session.Control)label="仅看画面 · 无控制";
        else if(session!=null&&session.Fallback)label="本次 · 普通点击";
        else if(!(session==null?useVirtual:session.Virtual))label="普通点击";
        else if(session==null?localCursor:session.Local)label="虚拟鼠标 · 本地光标";
        else label="兼容模式 · "+Math.Round(100*(session==null?Scale:session.Scale))+"%";
        Find<TextBlock>("ActiveMouse").Text=label;
    }
    string ModeHint(){
        var game=SessionFor(selected);
        if(game!=null&&game.Game!=null)return "已启用「"+game.Game.Layout.Name+"」。F8 显示键位，"+(game.Game.Layout.Get("Look")!=null?"F9 进入视角，再按停用映射。":"F9 停用映射。")+"Esc 安卓返回。";
        if(!useVirtual)return "当前使用普通点击。如需更换控制方式，请打开「高级设置」。";
        return localCursor?"左键点击，按住拖动翻页，滚轮上下滑动。鼠标可以直接移出投屏窗口。":"兼容模式使用手机光标，轻按左 Alt 释放或重新捕获鼠标。";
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
            File.WriteAllLines(MouseFile,new[]{v?"virtual":"direct",baseDpi.ToString(),targetDpi.ToString(),localCursor?"local":"relative"});
        }catch(Exception){Note("选项已用于本次会话，但未能保存到本机。");return;}
        Note(Changed()?"选择已保存。关闭当前投屏窗口后重新打开即可应用。":ModeHint(),false);
    }
    enum ControlMode { Local, Relative, Direct }
    FrameworkElement MousePanel(bool denied){
        var layout=new DockPanel();
        Func<bool> commitProfile;
        var config=ConfigCard(out commitProfile);
        DockPanel.SetDock(config,Dock.Top);layout.Children.Add(config);
        var choice=new System.Windows.Controls.Primitives.UniformGrid{Columns=3};
        var tabs=Box(choice,"EDF4F1",4);
        tabs.Margin=new Thickness(0,0,0,14);
        DockPanel.SetDock(tabs,Dock.Top);layout.Children.Add(tabs);
        var s=new StackPanel();
        var scroll=new ScrollViewer{Content=s,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        var mode=!useVirtual?ControlMode.Direct:localCursor?ControlMode.Local:ControlMode.Relative;
        Action render=null;
        var native=Btn("虚拟鼠标 · 推荐",()=>{mode=ControlMode.Local;render();});
        var relative=Btn("兼容模式 · DPI",()=>{mode=ControlMode.Relative;render();});
        var direct=Btn("普通点击",()=>{mode=ControlMode.Direct;render();});
        foreach(var b in new[]{native,relative,direct}){
            b.MinHeight=38;b.Padding=new Thickness(5,6,5,6);b.Margin=new Thickness(1,0,1,0);choice.Children.Add(b);
        }
        var localPanel=new StackPanel();
        localPanel.Children.Add(Txt("使用电脑本地光标",17,"096459",true));
        var localInfo=Txt("跟随 Windows 鼠标速度，无需额外设置。鼠标可自由移出投屏窗口。",14);
        localInfo.Margin=new Thickness(0,6,0,0);localPanel.Children.Add(localInfo);
        var gestures=new System.Windows.Controls.Primitives.UniformGrid{Columns=3,Margin=new Thickness(0,15,0,0)};
        foreach(string label in new[]{"左键点击","按住拖动翻页","滚轮上下滑动"}){
            var title=Txt(label,14,"12665D",true);title.HorizontalAlignment=HorizontalAlignment.Center;
            var chip=Box(title,"FFFFFF",9);chip.Margin=new Thickness(2,0,2,0);gestures.Children.Add(chip);
        }
        localPanel.Children.Add(gestures);
        var localBox=Box(localPanel,"EFF6F4",16);s.Children.Add(localBox);
        var setup=new StackPanel();
        if(denied)setup.Children.Add(Box(Txt("手机未允许普通点击。可切回虚拟鼠标，或按下方步骤设置后重试。",14,"924816",true),"FFF3DE",10));
        var current=selected==null?brand:BrandGuide.ById(selected.Info.GuideId);
        if(current.Id=="xiaomi"){
        setup.Children.Add(Txt("小米手机的普通点击设置",17,"153F3A",true));
        var intro=Txt("开启后，已授权的电脑可模拟触控和修改权限。请只授权可信电脑。",14,"456561");
        intro.Margin=new Thickness(0,4,0,10);setup.Children.Add(intro);
        Action<string,string> step=(title,copy)=>{
            setup.Children.Add(Txt(title,15,"0B6C60",true));
            var text=Txt(copy,14);text.Margin=new Thickness(0,3,0,8);setup.Children.Add(text);
        };
        step("1   打开 USB 调试（安全设置）","在「设置 → 更多设置 → 开发者选项」中找到带括号的开关。若开关灰显，按手机提示先开启「USB 调试」，再开启下图中的选项。");
        var security=Example(Guide.Security,320);security.Margin=new Thickness(0,0,0,10);setup.Children.Add(security);
        step("2   首次开启后重启手机","保存手机上的工作，在电源菜单点「重启」。只换电脑无需再重启。");
        step("3   重新连接","解锁手机，连回同一 Wi-Fi，打开「无线调试」。保存本页设置，待手机上线后重新打开投屏。");
        }else{
            setup.Children.Add(Txt("普通点击",17,"153F3A",true));
            setup.Children.Add(Txt("此模式通过 Android 的调试权限发送触控。系统可能限制这项功能，请只授权可信电脑。",14));
            setup.Children.Add(Txt("设置 → "+current.Menu,15,"0B6C60",true));
            setup.Children.Add(Txt("保持无线调试开启，按手机上的授权提示操作。若系统仍不允许普通点击，可选虚拟鼠标、兼容模式或仅看画面。",14));
        }
        s.Children.Add(setup);
        var panel=new StackPanel();
        var percent=Txt("",21,"026A5A",true);percent.HorizontalAlignment=HorizontalAlignment.Center;
        panel.Children.Add(percent);
        var slider=new Slider{Minimum=10,Maximum=200,TickFrequency=5,SmallChange=5,LargeChange=10,IsSnapToTickEnabled=true,Margin=new Thickness(5,10,5,8),Value=Scale*100};
        System.Windows.Automation.AutomationProperties.SetName(slider,"虚拟鼠标速度百分比");
        panel.Children.Add(slider);
        TextBox src=null,dest=null;
        var presets=new System.Windows.Controls.Primitives.UniformGrid{Columns=4,Rows=1};
        foreach(int n in new[]{25,50,75,100}){
            int amount=n;
            var b=Btn(n==100?"原速":n+"%",()=>{slider.Value=amount;int a;if(int.TryParse(src.Text,out a)&&a>=100&&a<=100000)dest.Text=((int)Math.Round(a*amount/100.0)).ToString();});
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
        src=field("鼠标当前 DPI");dest=field("目标等效 DPI");
        src.Text=baseDpi.ToString();dest.Text=targetDpi.ToString();
        panel.Children.Add(fields);var legacyBox=Box(panel,"EFF6F4",14);s.Children.Add(legacyBox);
        var info=Txt("",13,"456561");
        info.TextWrapping=TextWrapping.Wrap;s.Children.Add(info);
        var warning=Txt("",13,"A24A19");warning.TextWrapping=TextWrapping.Wrap;warning.Margin=new Thickness(0,7,0,9);s.Children.Add(warning);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var autoCheck=new CheckBox{Content="启动时自动检查更新",IsChecked=updates.Enabled,ToolTip="每天自动检查一次。GitHub 连接失败时尝试 Gitee，下载前会询问你。",
            Foreground=C("265A52"),FontSize=13,VerticalAlignment=VerticalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
        var cancel=Btn("取消",CloseAdvanced);cancel.Margin=new Thickness(0,0,10,0);
        var confirm=Btn("保存设置",()=>{
            int a=0,b=0;
            if(mode==ControlMode.Relative&&(!int.TryParse(src.Text,out a)||!int.TryParse(dest.Text,out b)||!ValidDpi(a,b)))return;
            if(!commitProfile())return;
            SetAutomatic(autoCheck.IsChecked==true);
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
                warning.Text="当前 DPI 为 100 至 100000。目标 DPI 须为当前值的 10% 至 200%。";return;
            }
            updating=true;
            double speed=100.0*b/a;
            slider.Value=speed;
            percent.Text="移动速度   "+speed.ToString("0.#")+"%";
            warning.Text="下次打开投屏时生效。";warning.Foreground=C("43655C");confirm.IsEnabled=true;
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
            info.Text=mode==ControlMode.Local?"若点击无响应或横屏定位不准，可改用兼容模式。":"点击投屏窗口捕获鼠标，轻按左 Alt 释放。拖动滑块或输入 DPI 调节速度。";
            if(mode==ControlMode.Relative)refresh();
            else{warning.Text="下次打开投屏时生效。";warning.Foreground=C("43655C");confirm.IsEnabled=true;}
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
