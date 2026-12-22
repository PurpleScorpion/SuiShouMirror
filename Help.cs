using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

internal partial class Wizard {
    void Help(){
        Window dialog;
        using(var stream=Bridge.Resource("help.xaml"))dialog=(Window)XamlReader.Load(stream);
        dialog.Owner=win;
        dialog.MaxHeight=SystemParameters.WorkArea.Height;
        dialog.MaxWidth=SystemParameters.WorkArea.Width;
        dialog.Resources[typeof(Button)]=win.Resources[typeof(Button)];
        SetupButtonFocus(dialog);
        foreach(string name in new[]{"TitleDrag","HelpDrag"})
            ((UIElement)dialog.FindName(name)).MouseLeftButtonDown+=delegate{
                if(Mouse.LeftButton==MouseButtonState.Pressed)dialog.DragMove();
            };
        Action next=null;
        ((TextBlock)dialog.FindName("HelpHotkey")).Text=HotText;
        ((Button)dialog.FindName("HelpBoss")).Click+=delegate{next=KeySettings;dialog.DialogResult=true;};
        ((Button)dialog.FindName("HelpUpdate")).Click+=delegate{next=()=>ManualUpdate(true);dialog.DialogResult=true;};
        ((Button)dialog.FindName("HelpUninstall")).Click+=delegate{next=RequestRemoval;dialog.DialogResult=true;};
        ((Button)dialog.FindName("HelpFolder")).Click+=delegate{
            try{OpenProfileFolder();}
            catch(Exception e){new AppPrompt(PromptKind.FolderError,e.Message).Show(dialog);}
        };
        ((Button)dialog.FindName("HelpCleanup")).Click+=delegate{CleanupDialog(null,dialog).ShowDialog();};
        var topics=(StackPanel)dialog.FindName("Topics");
        var sections=(StackPanel)dialog.FindName("TopicBody");
        Action<bool> active=null;
        Action<string,string,string,string[],bool> add=(name,path,tip,items,keys)=>{
            var icon=new Path{Data=Geometry.Parse(path),StrokeThickness=1.6,StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,VerticalAlignment=VerticalAlignment.Center,Width=23};
            var row=new StackPanel{Orientation=Orientation.Horizontal,Width=120};
            row.Children.Add(icon);
            row.Children.Add(new TextBlock{Text=name,Margin=new Thickness(9,0,0,0),VerticalAlignment=VerticalAlignment.Center});
            var button=new Button{Content=row,Padding=new Thickness(4),Margin=new Thickness(0,0,0,4),MinHeight=40};
            System.Windows.Automation.AutomationProperties.SetName(button,name);
            Action<bool> highlight=selected=>{
                button.Foreground=icon.Stroke=C(selected?"FFFFFF":"305650");
                button.Background=selected?C("08796B"):Brushes.Transparent;
            };
            highlight(false);
            Action show=()=>{
                if(active!=null)active(false);
                active=highlight;highlight(true);
                ((TextBlock)dialog.FindName("TopicTitle")).Text=name;
                ((TextBlock)dialog.FindName("TopicTip")).Text=tip;
                sections.Children.Clear();
                if(name=="配置与清理")sections.Children.Add(ConfigCard(dialog));
                for(int i=0;i<items.Length;i+=2){
                    var line=new DockPanel{Margin=new Thickness(0,0,0,keys?11:18)};
                    var label=Txt(keys?items[i]:(i/2+1).ToString(),13,"076D5F",true);
                    label.HorizontalAlignment=HorizontalAlignment.Center;
                    var chip=Box(label,keys?"F3F7F7":"E1F3ED",0);
                    chip.Width=keys?120:26;chip.Height=keys?33:26;
                    chip.CornerRadius=new CornerRadius(keys?7:9);
                    chip.Margin=new Thickness(0,0,13,0);
                    chip.VerticalAlignment=VerticalAlignment.Top;
                    if(keys){chip.BorderBrush=C("DCE7E4");chip.BorderThickness=new Thickness(1,1,1,2);}
                    line.Children.Add(chip);
                    var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                    if(!keys)text.Children.Add(Txt(items[i],16,"183D38",true));
                    var detail=Txt(items[i+1],14,"47615F");
                    detail.TextWrapping=TextWrapping.Wrap;detail.LineHeight=23;
                    detail.Margin=new Thickness(0,keys?0:4,0,0);
                    text.Children.Add(detail);line.Children.Add(text);sections.Children.Add(line);
                }
                ((ScrollViewer)dialog.FindName("TopicScroll")).ScrollToTop();
            };
            button.Click+=delegate{show();};
            topics.Children.Add(button);
            if(active==null)show();
        };
        add("连接手机","M5 1 H15 Q17 1 17 3 V18 Q17 20 15 20 H5 Q3 20 3 18 V3 Q3 1 5 1 Z M8 17 H12",
            "换电脑后需要重新配对。已配对的手机连回同一网络，打开无线调试，首页就会自动查找。",new[]{
            "让手机和电脑连上同一网络","手机连接可信 Wi-Fi，电脑可以用同一路由器的有线网络。需要支持无线调试的 Android 11 或更高版本，暂不支持华为。",
            "在手机上打开无线调试","点首页「配对新手机」，选择品牌，按向导开启「开发者选项」，再点进「无线调试」并打开开关。",
            "用无线调试里的扫码入口配对","在手机的「无线调试」页面点「扫描二维码配对设备」，对准电脑上的二维码。系统相机、微信扫一扫都无法完成配对。"
        },false);
        add("投屏操作","M1 3 H19 V15 H1 Z M10 15 V19 M6 19 H14",
            "无需投屏，点「文件管理」可在两栏间或与资源管理器互拖文件和文件夹。断线后连接原手机可自动续传。手动暂停后，在「传输列表」点「继续」。",new[]{
            "选择投屏方式","「手机投屏」支持点击、拖动和滚轮滑动。「仅看画面」只显示屏幕。默认使用本地光标，鼠标可直接移出窗口。",
            "快捷打开应用","只检测番茄小说、抖音、红果短剧、哔哩哔哩和原神。点已安装的应用即可打开，原神优先国服。安装后可点「重新检测」。",
            "手机息屏与窗口置顶","可控投屏时打开「手机息屏」，电脑端仍能操作。关掉可恢复亮屏。点「投屏置顶」可让当前手机窗口保持在最前，再点取消。退出程序后置顶重置。"
        },false);
        add("键鼠映射","M1 4 H20 V17 H1 Z M5 8 H6 M10 8 H11 M15 8 H16 M7 13 H14",
            "添加键位时直接按键，双击换键，滚轮调大小。要保留修改请点「保存布局」。小米若无法操作，可开「USB 调试（安全设置）」并重启。",new[]{
            "启用映射","投屏后点首页「键鼠映射」，选好横屏或竖屏布局，点「启用映射」。",
            "F8","显示或隐藏键位提示。",
            "F9","进入视角控制，再按一次停用映射。没有视角的布局按一次即可停用。",
            "按住 Alt","临时释放鼠标，松开恢复视角控制。",
            "Esc","触发安卓系统的返回键。",
            "←   →   空格","番茄小说用 ← 上一页，→ 或空格下一页。"
        },true);
        add("托盘与快捷键","M2 3 H18 V17 H2 Z M2 7 H18 M12 13 H15",
            "点下方「老板键设置」可修改组合键。隐藏窗口后投屏仍在继续，手机也不会因此锁屏或断开。",new[]{
            "关闭主窗口","程序收进系统托盘，左键单击图标恢复。关闭投屏窗口会结束对应手机的投屏。",
            "退出程序","右键托盘图标选「退出随手投屏」，关闭投屏和本程序的独立 ADB 服务，保留配对记录。",
            "默认 Alt+Q","隐藏或恢复电脑上的主窗口和投屏窗口。",
            "左 Alt+O","在可控投屏窗口让手机息屏。手机仍可能按系统设置自动休眠。",
            "左 Alt+Shift+O","在可控投屏窗口恢复手机亮屏。"
        },true);
        add("常见问题","M10 1 A9 9 0 1 0 10.01 1 M7 7 C7 3.5 13 3.5 13 7 C13 9 10 9 10 12 M10 15 V15.3",
            "连接后点「连接详情」可查看系统版本和虚拟输入检测结果。设备检测不会自动点击手机屏幕。",new[]{
            "找不到已配对的手机","保持手机亮屏，重开无线调试。点「手动连接」，填无线调试主页面的 IP 地址和端口。访客网络可能隔离设备。",
            "扫码配对失败","改用六位配对码，保持手机配对弹窗打开。此时请填弹窗里的配对地址，和主页面的连接端口不同。",
            "能看不能点，或画面变黑","确认选了「手机投屏」。点击无响应或定位不准时，在「高级设置」切换兼容模式、调整 DPI，再重开投屏。部分应用会限制画面显示。"
        },false);
        add("授权与隐私","M10 1 L18 4 V10 Q18 16 10 20 Q2 16 2 10 V4 Z M6 10 L9 13 14 7",
            "仅在可信电脑和网络上配对。关闭投屏窗口或退出程序后，手机仍会保留这台电脑的授权。",new[]{
            "配对会授予什么权限？","配对会授权电脑调试整部手机。投屏结束后，建议在手机上关闭无线调试。",
            "如何取消授权？","在「无线调试 → 已配对的设备」中点这台电脑的名称，选择「忘记」或「取消配对」。",
            "组件保存在什么地方？",@"程序在本机运行，不设开机自启。scrcpy、ADB、虚拟鼠标客户端、QRCoder 及许可证位于 %LOCALAPPDATA%\SuiShouMirror。"
        },false);
        add("配置与清理","M1 4 H8 L10 7 H19 V17 H1 Z M6 12 H14 M10 9 V15",
            "点下方「清理旧版」可选择旧程序和安装包，确认后移至回收站。",new[]{
            "备份键位和偏好","点下方「配置文件夹」，备份 game-layouts.v2 和配置文本。分享单套键位可在「键鼠映射」中导出。",
            "迁移配置","点「更改位置」，选好文件夹后点「保存位置」。原文件保留。"
        },false);
        add("版本更新","M18 8 A8 8 0 1 0 18 13 M18 2 V8 H12",
            "当前版本  "+DisplayVersion+"    ·    默认每天启动时自动检查一次，可在「高级设置」中关闭。投屏时仅显示更新提示。",new[]{
            "选择检查来源","点下方的「检查更新」，也可以右键托盘图标。选择「自动」、GitHub 或 Gitee，再点「开始检查」。",
            "选择下载来源","点「立即更新」开始下载。自动模式依次尝试 CNB、GitHub、Gitee。手动指定时只使用所选平台，下载后校验文件。",
            "切换到新版","安装版自动原位升级并重启，保留配置。后台下载后点「安装并重启」。便携版点「退出并启动新版」，旧文件保留。"
        },false);
        if(dialog.ShowDialog()==true&&next!=null)next();
    }
}
