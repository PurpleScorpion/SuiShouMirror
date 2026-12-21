using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Input;

#if !TEST
[assembly: AssemblyTitle("随手投屏安装向导")]
[assembly: AssemblyDescription("随手投屏 Windows 安装版")]
#endif
internal sealed class Setup {
    internal readonly Window View;
    int page;
    internal Func<Stream> Payload=()=>Assembly.GetExecutingAssembly().GetManifestResourceStream("portable.exe");
    readonly Version version=Version.Parse(Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
    internal T Get<T>(string id) where T:FrameworkElement{return (T)View.FindName(id);}
    static Brush ColorOf(string hex){return (Brush)new BrushConverter().ConvertFromString("#"+hex);}
    internal Setup(){
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("setup.xaml"))View=(Window)XamlReader.Load(s);
        View.MaxWidth=SystemParameters.WorkArea.Width;View.MaxHeight=SystemParameters.WorkArea.Height;
        View.Title="随手投屏 v"+version+" · 安装向导";
        Get<TextBlock>("Version").Text="v"+version+"   ·   安装版";
        string root=Installation.Root;
        Get<TextBox>("Folder").Text=root==""?Installation.DefaultDir:root;
        if(root!=""){
            Get<CheckBox>("Desktop").IsChecked=File.Exists(Installation.Link(Installation.Desktop));
            Get<CheckBox>("Menu").IsChecked=File.Exists(Installation.Link(Installation.Menu));
        }
        Get<TextBlock>("LocationHint").Text=root==""?"首次安装请选择空文件夹。会复制本机便携版的键位和偏好设置，原配置保留。":"检测到已安装版本，将在原位置升级，保留已有配置。";
        foreach(var name in new[]{"DragBar","Rail"})Get<Grid>(name).MouseLeftButtonDown+=delegate{if(Mouse.LeftButton==MouseButtonState.Pressed)View.DragMove();};
        Get<Button>("CloseSetup").Click+=delegate{View.Close();};
        Get<Button>("Cancel").Click+=delegate{View.Close();};
        Get<Button>("Back").Click+=delegate{ShowPage(page-1);};
        Get<Button>("Browse").Click+=delegate{
            var field=Get<TextBox>("Folder");
            var selected=Profile.Pick(View,field.Text,"请选择安装位置。首次安装请使用空目录。");
            if(selected!=null){
                try{
                    if(!Profile.Same(selected,Installation.Root)&&!Profile.Same(Path.GetFileName(selected),"SuiShouMirror")&&
                        Directory.EnumerateFileSystemEntries(selected).Any())selected=Path.Combine(selected,"SuiShouMirror");
                    field.Text=selected;field.ScrollToEnd();
                }catch(Exception e){Get<TextBlock>("Error").Text=e.Message;}
            }
        };
        Get<Button>("Next").Click+=delegate{Next();};
        View.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)View.Close();};
        ShowPage(0);
    }
    bool Desktop {get{return Get<CheckBox>("Desktop").IsChecked==true;}}
    bool Menu {get{return Get<CheckBox>("Menu").IsChecked==true;}}
    string Folder {get{return Get<TextBox>("Folder").Text;}}
    internal void ShowPage(int index){
        page=index;
        var steps=Get<StackPanel>("Steps");steps.Children.Clear();
        var labels=new[]{"安装位置","快捷方式","确认安装","安装完成"};
        for(int i=0;i<labels.Length;i++){
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,17)};
            var dot=new Border{Width=27,Height=27,CornerRadius=new CornerRadius(14),
                Background=ColorOf(i==page?"A5F1D7":"265F5D")};
            dot.Child=new TextBlock{Text=i<page?"✓":(i+1).ToString(),FontWeight=FontWeights.Bold,
                Foreground=ColorOf(i==page?"085849":"DEF9EF"),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            row.Children.Add(dot);
            row.Children.Add(new TextBlock{Text=labels[i],Margin=new Thickness(11,0,0,0),VerticalAlignment=VerticalAlignment.Center,
                FontWeight=i==page?FontWeights.Bold:FontWeights.Normal,Foreground=ColorOf(i==page?"FFFFFF":"C3E3DE")});
            steps.Children.Add(row);
        }
        Get<TextBlock>("Error").Text="";
        Get<TextBlock>("Heading").Text=new[]{"选择安装位置","创建快捷方式","准备安装随手投屏","安装完成"}[index];
        Get<StackPanel>("Location").Visibility=index==0?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("Options").Visibility=index==1?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("Summary").Visibility=index>=2?Visibility.Visible:Visibility.Collapsed;
        Get<TextBlock>("SummaryPath").Text=Folder;
        Get<TextBlock>("SummaryLinks").Text="快捷方式    "+(Desktop&&Menu?"桌面、开始菜单":Desktop?"桌面":Menu?"开始菜单":"不创建");
        Get<TextBlock>("SummaryLabel").Text=index==3?"随手投屏 v"+version+" 已安装到以下位置。":"确认以下选项后，点「安装」为当前 Windows 账户安装。";
        Get<TextBlock>("SummaryHint").Text=index==3?"可从「使用帮助」或控制面板卸载，按需保留配置。":"安装前请从系统托盘退出正在运行的随手投屏。";
        Get<Button>("Next").Content=index==3?"启动随手投屏":index==2?"安装":"下一步  →";
        Get<Button>("Back").Visibility=index==1||index==2?Visibility.Visible:Visibility.Collapsed;
        Get<Button>("Cancel").Content=index==3?"完成":"取消";
        Get<ScrollViewer>("Scroll").ScrollToTop();
    }
    void Next(){
        try{
            if(page==0){
                string dir=Profile.Normalize(Folder);
                Installation.Validate(dir,version);
                Get<TextBox>("Folder").Text=dir;
            }else if(page==2){
                using(var gate=new Mutex(false,Installation.Gate)){
                    bool acquired;
                    try{acquired=gate.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
                    if(!acquired)throw new IOException("随手投屏正在运行或安装、卸载中。请关闭相关窗口或从托盘退出后重试。");
                    try{
                        using(var file=Payload())
                            Installation.Install(file,Folder,version,Desktop,Menu);
                    }finally{gate.ReleaseMutex();}
                }
            }else if(page==3){
                Process.Start(new ProcessStartInfo(Installation.Active){WorkingDirectory=Folder,UseShellExecute=true});
                View.Close();return;
            }
            ShowPage(page+1);
        }catch(Exception e){
            Get<TextBlock>("Error").Text=e.GetBaseException().Message;
            Get<ScrollViewer>("Scroll").ScrollToBottom();
        }
    }
#if !TEST
    [STAThread]public static int Main(string[] args){
        if(args.Length>0&&args[0]=="--upgrade"){
            if(args.Length!=3)return 1;
            try{
                var assembly=Assembly.GetExecutingAssembly();
                return Upgrade.Run(args[1],args[2],Version.Parse(assembly.GetName().Version.ToString(3)),
                    ()=>assembly.GetManifestResourceStream("portable.exe"));
            }catch(Exception){return 1;}
        }
        var app=Profile.CreateApp();var wizard=new Setup();
        return app.Run(wizard.View);
    }
#endif
}
