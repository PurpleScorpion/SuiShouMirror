using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

internal partial class Wizard {
    static string OptionsFile {get{return Path.Combine(Path.GetDirectoryName(memoryPath),"updates.txt");}}
    readonly UpdateOptions updates=UpdateOptions.Load(OptionsFile);
    MirrorRelease update;
    Window updateDialog;
    bool pickingCheck,installAfterDownload;
    UpdateHost checkHost,downloadHost;
    CancellationTokenSource query;
    bool checking {get{return query!=null;}}
    string updateError="",downloaded,checkedSource="";
    CancellationTokenSource transfer;
    int downloadedPercent;
    ProgressBar meter;
    TextBlock progressLabel;
    Task<string> downloadTask;
    readonly CancellationTokenSource updateLife=new CancellationTokenSource();
    bool Projecting {get{return startingMirror!=null||sessions.Count!=0||otherReader!=null&&!otherReader.HasExited;}}
    bool HasUpdate {get{return MirrorRelease.Newer(updates.Available,DisplayVersion)&&updates.Available!=updates.Skipped;}}
    void UpdateSetup(){
        ShowBadge();
        Find<Button>("VersionButton").Click+=delegate{ManualUpdate(false);};
        win.Closed+=delegate{
            updateLife.Cancel();
            if(update!=null&&transfer==null)update.DiscardSetup();
        };
    }
    void ShowBadge(){
        var label=Find<TextBlock>("UpdateBadge");
        label.Text=transfer!=null?"下载中":downloaded!=null?"新版已就绪":"发现新版本";
        label.Visibility=HasUpdate||transfer!=null||downloaded!=null?Visibility.Visible:Visibility.Collapsed;
        Find<Button>("VersionButton").ToolTip=label.Visibility==Visibility.Visible?"查看 "+updates.Available:"检查更新";
    }
    void SaveUpdates(){
        if(!updates.Save(OptionsFile))Note("更新偏好已用于本次运行，但未能保存。");
        ShowBadge();
    }
    void SetAutomatic(bool enabled){
        updates.Enabled=enabled;
        if(!enabled&&downloaded==null&&transfer==null)updates.Available="";
        SaveUpdates();
    }
    async void OnUpdateStartup(){
        if(!updates.Due)return;
        await Task.Delay(1800);
        if(!quit&&!closed&&!checking&&updates.Due&&updateDialog==null&&checkedSource=="")CheckUpdates(true);
    }
    void ChooseCheck(){
        // Ignore a late automatic result once the user takes over.
        var pending=query;query=null;
        if(pending!=null)pending.Cancel();
        updateError="";pickingCheck=true;
        DrawUpdate();
    }
    void ManualUpdate(bool refresh){
        if(updateDialog!=null){updateDialog.Activate();return;}
        if(!win.IsEnabled||win.OwnedWindows.Count!=0)return;
        if(transfer==null){
            checkHost=UpdateHost.Auto;
            if(downloaded!=null&&update!=null&&update.Installer)pickingCheck=false;
            else if(refresh||checking||downloaded==null&&(!HasUpdate||update==null))ChooseCheck();
            else pickingCheck=false;
        }
        OpenUpdate();
    }
    async void CheckUpdates(bool auto){
        if(checking||quit||closed||transfer!=null)return;
        var request=CancellationTokenSource.CreateLinkedTokenSource(updateLife.Token);
        query=request;pickingCheck=false;updateError="";
        var source=auto?UpdateHost.Auto:checkHost;
        if(downloaded==null)update=null;
        if(auto){checkHost=UpdateHost.Auto;updates.Day=UpdateOptions.Today;SaveUpdates();}
        DrawUpdate();
        try{
            bool installed=Installation.Installed;
            var result=await Task.Run(()=>MirrorRelease.Latest(request.Token,source,installed));
            if(quit||closed||query!=request||auto&&!updates.Enabled)return;
            if(downloaded==null||update==null||result.tag_name!=update.tag_name||result.Installer!=update.Installer){
                if(update!=null)update.DiscardSetup();
                downloaded=null;
                update=MirrorRelease.Newer(result.tag_name,DisplayVersion)?result:null;
                downloadHost=UpdateHost.Auto;
            }
            checkedSource=result.Source;
            updates.Available=update==null?"":update.tag_name;
            SaveUpdates();
        }catch(Exception){
            if(query!=request||quit||closed)return;
            updateError=source==UpdateHost.Auto?"GitHub 和 Gitee 均未返回可用版本，请稍后重试。":
                "无法从 "+source+" 获取版本信息。请重试或选择其他仓库。";
            pickingCheck=!auto;
        }finally{
            if(query==request)query=null;
            request.Dispose();
        }
        if(quit||closed)return;
        DrawUpdate();
        if(auto&&updates.Enabled&&updateError==""&&HasUpdate&&CanNotify())OpenUpdate();
    }
    bool CanNotify(){
        return started&&page==3&&win.IsVisible&&win.IsActive&&win.IsEnabled&&win.WindowState!=WindowState.Minimized&&
            !inTray&&!concealed&&!busy&&!Projecting&&!AdvancedOpen&&detailDevice==null&&win.OwnedWindows.Count==0;
    }
    void OpenUpdate(){
        if(updateDialog!=null||quit||closed)return;
        var dlg=new Window{Owner=win,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Title="随手投屏 · 软件更新",Width=514,MaxHeight=SystemParameters.WorkArea.Height,
            SizeToContent=SizeToContent.Height,WindowStyle=WindowStyle.None,AllowsTransparency=true,
            Background=Brushes.Transparent,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
            FontFamily=win.FontFamily,UseLayoutRounding=true};
        dlg.Resources[typeof(Button)]=win.Resources[typeof(Button)];
        SetupButtonFocus(dlg);
        // Keep the expanded offer centered when the shorter check panel changes size.
        dlg.SizeChanged+=delegate(object sender,SizeChangedEventArgs e){
            if(dlg.IsVisible&&e.PreviousSize.Height>0&&!double.IsNaN(dlg.Top))
                dlg.Top+=(e.PreviousSize.Height-e.NewSize.Height)/2;
        };
        dlg.PreviewKeyDown+=delegate(object s,KeyEventArgs e){if(e.Key==Key.Escape){e.Handled=true;dlg.Close();}};
        updateDialog=dlg;DrawUpdate();
        try{dlg.ShowDialog();}finally{installAfterDownload=false;updateDialog=null;meter=null;progressLabel=null;}
    }
    void BrowseRelease(){BrowseUrl(update==null?MirrorRelease.Releases+"latest":update.Page);}
    void BrowseUrl(string url){
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
        catch(Exception){updateError="浏览器未能打开，请稍后再试。";DrawUpdate();}
    }
    void DrawUpdate(){
        if(updateDialog!=null)updateDialog.Content=UpdateCard();
    }
    // Each selector edits only this operation. Neither changes daily startup checks.
    FrameworkElement SourcePicker(bool download){
        var panel=new StackPanel{Margin=new Thickness(0,16,0,0)};
        string label=download?"下载来源":"检查来源";
        panel.Children.Add(Txt(label,14,"154B44",true));
        var row=new System.Windows.Controls.Primitives.UniformGrid{Columns=download?4:3,Rows=1};
        var track=Box(row,"EDF4F2",4);track.Margin=new Thickness(0,7,0,0);
        panel.Children.Add(track);
        var hint=Txt("",13,"4D6E69");hint.TextWrapping=TextWrapping.Wrap;
        hint.Margin=new Thickness(0,8,0,0);panel.Children.Add(hint);
        Action refresh=()=>{
            var selectedHost=download?downloadHost:checkHost;
            foreach(Button button in row.Children){
                bool active=(UpdateHost)button.Tag==selectedHost;
                button.Foreground=active?Brushes.White:C("315955");
                button.Background=active?C("08796B"):Brushes.Transparent;
                System.Windows.Automation.AutomationProperties.SetName(button,label+" "+button.Content+(active?" 已选中":""));
            }
            if(selectedHost==UpdateHost.Auto){
                hint.Text=download?"优先从 CNB 下载，失败时依次尝试 GitHub、Gitee。":"优先检查 GitHub，连接失败时自动尝试 Gitee。";
            }else{
                hint.Text=download?"仅从 "+selectedHost+" 下载 "+update.tag_name+"，并按 "+update.Source+" 的校验值验证。":
                    "仅检查 "+selectedHost+"，不影响启动时的自动检查。";
            }
        };
        var choices=download?new[]{UpdateHost.Auto,UpdateHost.CNB,UpdateHost.GitHub,UpdateHost.Gitee}
            :new[]{UpdateHost.Auto,UpdateHost.GitHub,UpdateHost.Gitee};
        foreach(UpdateHost host in choices){
            var b=Btn(host==UpdateHost.Auto?"自动":host.ToString(),()=>{
                if(download)downloadHost=host;else checkHost=host;
                refresh();
            });
            b.Tag=host;b.MinHeight=35;b.Padding=new Thickness(6,5,6,5);b.Margin=new Thickness(1,0,1,0);
            row.Children.Add(b);
        }
        refresh();return panel;
    }
    Border UpdateCard(){
        bool getting=transfer!=null,ready=downloaded!=null,failed=updateError!="";
        var panel=new StackPanel{Margin=new Thickness(24,22,24,21)};
        var top=new DockPanel();
        var close=Btn("×",()=>updateDialog.Close());
        close.ToolTip=getting?"转到后台下载":"关闭";close.Padding=new Thickness(0);
        close.FontSize=20;close.Width=close.Height=close.MinHeight=30;
        DockPanel.SetDock(close,Dock.Right);top.Children.Add(close);
        var icon=Txt(pickingCheck||checking?"↻":ready||update==null&&!failed?"✓":"↓",27,"FFFFFF",true);
        icon.HorizontalAlignment=HorizontalAlignment.Center;
        var badge=Box(icon,"08796B",0);badge.Width=badge.Height=46;badge.Margin=new Thickness(0,0,14,0);
        DockPanel.SetDock(badge,Dock.Left);top.Children.Add(badge);
        var heading=new StackPanel();
        string title=pickingCheck?"检查更新":checking?"正在检查更新":ready?"新版已就绪":getting?"正在下载新版":failed?"更新未完成":update!=null?"发现新版本":"已是最新版本";
        heading.Children.Add(Txt(title,22,"123C39",true));
        heading.Children.Add(Txt("随手投屏  "+DisplayVersion+(update==null||checking||pickingCheck?"":"     →     "+update.tag_name),14,"42736C",true));
        top.Children.Add(heading);
        top.MouseLeftButtonDown+=delegate{if(updateDialog!=null&&Mouse.LeftButton==MouseButtonState.Pressed)updateDialog.DragMove();};
        panel.Children.Add(top);
        Action<string,string> info=(text,color)=>{
            var label=Txt(text,14,color);label.TextWrapping=TextWrapping.Wrap;
            label.Margin=new Thickness(0,13,0,0);panel.Children.Add(label);
        };
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,20,0,0)};
        Action<string,Action,bool> button=(name,fn,primary)=>{
            var b=Btn(name,fn,primary);b.Margin=new Thickness(8,0,0,0);b.Padding=new Thickness(16,8,16,8);
            actions.Children.Add(b);
        };
        if(failed)info(updateError,"A04F24");
        if(pickingCheck){
            panel.Children.Add(SourcePicker(false));
            button("取消",()=>updateDialog.Close(),false);
            button("开始检查",()=>CheckUpdates(false),true);
        }else if(checking){
            panel.Children.Add(new ProgressBar{IsIndeterminate=true,Height=5,Margin=new Thickness(0,22,0,0),Foreground=C("08796B")});
            info(checkHost==UpdateHost.Auto?"正在检查 GitHub，连接失败时会自动尝试 Gitee…":"正在检查 "+checkHost+"…","50716C");
            button("更换来源",ChooseCheck,false);
        }else if(ready&&update.Installer){
            info("安装包已通过 SHA-256 校验。继续后将退出随手投屏，在原目录升级并自动启动。","08695F");
            info("保留配对、键位和配置。新版成功启动后会清理本次替换的程序和临时安装包。","435F61");
            button("稍后安装",()=>updateDialog.Close(),false);
            button("安装并重启",SwitchVersion,true);
        }else if(ready){
            info((update.DownloadSource??update.Source)+" 下载完成，已通过 SHA-256 校验。旧版和配置会保留。","08695F");
            info(downloaded,"435F61");
            button("打开所在文件夹",ShowDownload,false);
            button("退出并启动新版",SwitchVersion,true);
        }else if(getting){
            meter=new ProgressBar{Value=downloadedPercent,Height=8,Margin=new Thickness(0,24,0,0),Foreground=C("0C917F"),Background=C("E1EFEC"),BorderThickness=new Thickness(0)};
            progressLabel=Txt(ProgressText(),14,"42645F");progressLabel.Margin=new Thickness(0,10,0,0);
            panel.Children.Add(meter);panel.Children.Add(progressLabel);
            if(update.Installer)info(installAfterDownload?"校验通过后将自动安装并重启随手投屏。选择后台下载可稍后安装。":"下载完成后，请结束投屏并点「安装并重启」。","435F61");
            button("取消下载",()=>{if(transfer!=null)transfer.Cancel();},false);
            button("后台下载",()=>updateDialog.Close(),true);
        }else if(update==null){
            if(!failed)info("无需更新。"+(checkedSource==""?"":"  检查来源 · "+checkedSource),"42645F");
            button("更换来源",ChooseCheck,false);
            button("知道了",()=>updateDialog.Close(),true);
        }else{
            var section=new StackPanel();
            var header=new DockPanel();
            var source=Btn(update.Source+" ↗",BrowseRelease);
            source.Background=Brushes.Transparent;source.Padding=new Thickness(3);source.MinHeight=26;
            DockPanel.SetDock(source,Dock.Right);header.Children.Add(source);
            var again=Btn("换源检查",ChooseCheck);again.Background=Brushes.Transparent;again.Padding=new Thickness(9,3,9,3);again.MinHeight=26;
            DockPanel.SetDock(again,Dock.Right);header.Children.Add(again);
            header.Children.Add(Txt("本次更新",15,"0A5F54",true));section.Children.Add(header);
            var bodyText=Txt(update.Summary,14,"264E4B");bodyText.TextWrapping=TextWrapping.Wrap;
            section.Children.Add(new ScrollViewer{Content=bodyText,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                MaxHeight=Math.Min(186,SystemParameters.WorkArea.Height*.22),Margin=new Thickness(0,6,0,0)});
            var box=Box(section,"F0F7F5",14);box.Margin=new Thickness(0,18,0,0);panel.Children.Add(box);
            if(update.CanDownload)panel.Children.Add(SourcePicker(true));
            else info("发布包或校验值暂不可用，请换源检查或前往发布页查看。","4D6E69");
            if(update.Installer&&update.CanDownload)
                info(Projecting||busy?"当前仅下载安装包，结束投屏或当前操作后再安装。":"安装版将在原目录升级并自动重启，保留配对、键位和配置。新版启动成功后清理被替换的程序。","08695F");
            button("跳过此版本",()=>{updates.Skipped=update.tag_name;SaveUpdates();updateDialog.Close();},false);
            button("稍后提醒",()=>updateDialog.Close(),false);
            if(update.CanDownload)button(update.Installer&&(Projecting||busy)?"仅下载":"立即更新",StartDownload,true);
            else button("前往 "+update.Source,BrowseRelease,true);
        }
        panel.Children.Add(actions);
        var card=Box(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false},"FFFFFF",0);
        card.Margin=new Thickness(14);card.CornerRadius=new CornerRadius(17);
        card.BorderBrush=C("D1E6E1");card.BorderThickness=new Thickness(1);
        card.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=19,ShadowDepth=3,Opacity=.23};
        return card;
    }
    string ProgressText(){
        string host=downloadHost==UpdateHost.Auto?(update.DownloadSource??"CNB"):downloadHost.ToString();
        return downloadedPercent>=98?"下载完成，正在校验 SHA-256…":downloadedPercent==0?"正在连接 "+host+"…":host+"  ·  正在下载  "+downloadedPercent+"%";
    }
    async void StartDownload(){
        if(transfer!=null||checking||update==null||!update.CanDownload||quit||closed)return;
        var candidate=update;var source=downloadHost;
        installAfterDownload=candidate.Installer&&!Projecting&&!busy;
        var cts=CancellationTokenSource.CreateLinkedTokenSource(updateLife.Token);
        transfer=cts;downloadedPercent=0;updateError="";updates.Skipped="";SaveUpdates();DrawUpdate();
        var progress=new Progress<int>(value=>{
            if(transfer!=cts)return;
            downloadedPercent=value;
            if(meter==null)return;
            meter.Value=value;
            progressLabel.Text=ProgressText();
        });
        try{
            var folder=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            downloadTask=Task.Run(()=>candidate.Download(folder,cts.Token,progress,source));
            downloaded=await downloadTask;
        }catch(Exception e){
            if(cts.IsCancellationRequested)updateError="";
            else if(e is InvalidDataException||e is BadImageFormatException)updateError="文件或版本校验失败，已停止更新。请稍后重新检查。";
            else if(source!=UpdateHost.Auto&&e is System.Net.WebException)updateError=source+" 下载失败。请重试或更换下载来源。";
            else if(e is UnauthorizedAccessException||e is IOException)updateError="下载中断或无法保存，请检查网络与磁盘空间，或从发布页下载。";
            else updateError="下载未完成，请检查网络后重试，或从发布页下载。";
        }finally{
            transfer=null;cts.Dispose();downloadTask=null;
            if(quit||closed)candidate.DiscardSetup();
            if(!quit&&!closed){
                ShowBadge();DrawUpdate();
                if(updateDialog==null&&updateError!="")Note(updateError+" 点「使用帮助 → 检查更新」重试。");
            }
        }
        if(installAfterDownload&&downloaded!=null&&!quit&&!closed&&updateDialog!=null&&updateDialog.IsVisible&&
            !concealed&&!inTray&&!Projecting&&!busy)SwitchVersion();
    }
    void ShowDownload(){
        try{Process.Start("explorer.exe","/select,\""+downloaded+"\"");}
        catch(Exception){updateError="无法打开文件夹，请按下方路径查找。";DrawUpdate();}
    }
    void SwitchVersion(){
        if(Projecting||busy){updateError="请先结束投屏和当前操作，再启动新版。";DrawUpdate();return;}
        if(update.Installer!=Installation.Installed){
            updateError="安装状态已改变，请退出并重新打开随手投屏。";DrawUpdate();return;
        }
        if(update.Installer&&!Profile.Same(Installation.Self,Installation.Active)){
            updateError="请打开当前安装版再更新，原版本和配置均已保留。";DrawUpdate();return;
        }
        try{update.Launch(downloaded,DisplayVersion);}
        catch(Exception e){
            if(e is IOException||e is InvalidDataException){
                update.DiscardSetup();
                downloaded=null;updateError="文件已丢失或发生变化，请重新下载。";ShowBadge();
                if(e is InvalidDataException)updateError=e.Message;
            }else updateError="新版未启动，当前版本会保持运行。";
            DrawUpdate();return;
        }
        updateDialog.Close();ExitTray();
    }
}
