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
    bool checking,automatic;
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
        win.Closed+=delegate{updateLife.Cancel();};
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
        if(!quit&&!closed&&!checking&&updates.Due)CheckUpdates(true);
    }
    void ManualUpdate(bool refresh){
        if(updateDialog!=null){updateDialog.Activate();return;}
        if(!win.IsEnabled||win.OwnedWindows.Count!=0)return;
        if(transfer==null&&!checking&&(refresh||downloaded==null&&(!HasUpdate||update==null)))CheckUpdates(false);
        automatic=false;
        OpenUpdate();
    }
    async void CheckUpdates(bool auto){
        if(checking||quit||closed||transfer!=null)return;
        automatic=auto;checking=true;updateError="";
        if(downloaded==null)update=null;
        updates.Day=UpdateOptions.Today;SaveUpdates();
        DrawUpdate();
        try{
            var result=await Task.Run(()=>MirrorRelease.Latest(updateLife.Token));
            if(quit||closed||automatic&&!updates.Enabled)return;
            if(downloaded==null||update==null||result.tag_name!=update.tag_name){
                downloaded=null;
                update=MirrorRelease.Newer(result.tag_name,DisplayVersion)?result:null;
            }
            checkedSource=result.Source;
            updates.Available=update==null?"":update.tag_name;
            SaveUpdates();
        }catch(Exception){
            updateError="GitHub 和 Gitee 均未返回可用版本。请检查网络连接，稍后再试。";
        }finally{checking=false;}
        if(quit||closed)return;
        DrawUpdate();
        if(automatic&&updates.Enabled&&updateError==""&&HasUpdate&&CanNotify())OpenUpdate();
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
        dlg.PreviewKeyDown+=delegate(object s,KeyEventArgs e){if(e.Key==Key.Escape){e.Handled=true;dlg.Close();}};
        updateDialog=dlg;DrawUpdate();
        try{dlg.ShowDialog();}finally{updateDialog=null;meter=null;progressLabel=null;}
    }
    void BrowseRelease(){BrowseUrl(update==null?MirrorRelease.Releases+"latest":update.Page);}
    void BrowseUrl(string url){
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
        catch(Exception){updateError="浏览器未能打开，请稍后再试。";DrawUpdate();}
    }
    void DrawUpdate(){
        if(updateDialog!=null)updateDialog.Content=UpdateCard();
    }
    Border UpdateCard(){
        bool getting=transfer!=null,ready=downloaded!=null,failed=updateError!="";
        var panel=new StackPanel{Margin=new Thickness(24,22,24,21)};
        var top=new DockPanel();
        var close=Btn("×",()=>updateDialog.Close());
        close.ToolTip=getting?"转到后台下载":"关闭";close.Padding=new Thickness(0);
        close.FontSize=20;close.Width=close.Height=close.MinHeight=30;
        DockPanel.SetDock(close,Dock.Right);top.Children.Add(close);
        var icon=Txt(ready||!checking&&update==null&&!failed?"✓":"↓",27,"FFFFFF",true);
        icon.HorizontalAlignment=HorizontalAlignment.Center;
        var badge=Box(icon,"08796B",0);badge.Width=badge.Height=46;badge.Margin=new Thickness(0,0,14,0);
        DockPanel.SetDock(badge,Dock.Left);top.Children.Add(badge);
        var heading=new StackPanel();
        string title=checking?"正在检查更新":ready?"新版已就绪":getting?"正在下载新版":failed?"更新未完成":update!=null?"发现新版本":"已是最新版本";
        heading.Children.Add(Txt(title,22,"123C39",true));
        heading.Children.Add(Txt("随手投屏  "+DisplayVersion+(update==null||checking?"":"     →     "+update.tag_name),14,"42736C",true));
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
        if(checking){
            panel.Children.Add(new ProgressBar{IsIndeterminate=true,Height=5,Margin=new Thickness(0,22,0,0),Foreground=C("08796B")});
            info("正在检查 GitHub，连接失败时会自动尝试 Gitee…","50716C");
        }else if(ready){
            info((update.DownloadSource??update.Source)+" 下载完成，已通过 SHA-256 校验。旧版和配置会保留。","08695F");
            info(downloaded,"435F61");
            button("打开所在文件夹",ShowDownload,false);
            button("退出并启动新版",SwitchVersion,true);
        }else if(getting){
            meter=new ProgressBar{Value=downloadedPercent,Height=8,Margin=new Thickness(0,24,0,0),Foreground=C("0C917F"),Background=C("E1EFEC"),BorderThickness=new Thickness(0)};
            progressLabel=Txt(ProgressText(),14,"42645F");progressLabel.Margin=new Thickness(0,10,0,0);
            panel.Children.Add(meter);panel.Children.Add(progressLabel);
            button("取消下载",()=>{if(transfer!=null)transfer.Cancel();},false);
            button("后台下载",()=>updateDialog.Close(),true);
        }else if(update==null){
            if(!failed)info("无需更新。"+(checkedSource==""?"":"  检查来源 · "+checkedSource),"42645F");
            if(failed){button("GitHub",BrowseRelease,false);button("Gitee",()=>BrowseUrl(MirrorRelease.GiteeReleases),false);button("重新检查",()=>CheckUpdates(false),true);}
            else button("知道了",()=>updateDialog.Close(),true);
        }else{
            var section=new StackPanel();
            var header=new DockPanel();
            var source=Btn(update.Source+" ↗",BrowseRelease);
            source.Background=Brushes.Transparent;source.Padding=new Thickness(3);source.MinHeight=26;
            DockPanel.SetDock(source,Dock.Right);header.Children.Add(source);
            header.Children.Add(Txt("本次更新",15,"0A5F54",true));section.Children.Add(header);
            var bodyText=Txt(update.Summary,14,"264E4B");bodyText.TextWrapping=TextWrapping.Wrap;
            section.Children.Add(new ScrollViewer{Content=bodyText,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                MaxHeight=Math.Min(186,SystemParameters.WorkArea.Height*.22),Margin=new Thickness(0,6,0,0)});
            var box=Box(section,"F0F7F5",14);box.Margin=new Thickness(0,18,0,0);panel.Children.Add(box);
            info(update.CanDownload?"下载后校验文件，由你决定何时启动。旧版会保留。":"发布包或校验值暂不可用，请前往发布页查看。","4D6E69");
            button("跳过此版本",()=>{updates.Skipped=update.tag_name;SaveUpdates();updateDialog.Close();},false);
            button("稍后提醒",()=>updateDialog.Close(),false);
            if(update.CanDownload)button("立即更新",StartDownload,true);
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
        string host=update.DownloadSource??update.Source;
        return downloadedPercent>=98?"下载完成，正在校验 SHA-256…":downloadedPercent==0?"正在连接 "+host+"…":host+"  ·  正在下载  "+downloadedPercent+"%";
    }
    async void StartDownload(){
        if(transfer!=null||checking||update==null||!update.CanDownload||quit||closed)return;
        var candidate=update;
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
            downloadTask=Task.Run(()=>candidate.Download(folder,cts.Token,progress));
            downloaded=await downloadTask;
        }catch(Exception e){
            if(cts.IsCancellationRequested)updateError="";
            else if(e is InvalidDataException||e is BadImageFormatException)updateError="文件或版本校验失败，已停止更新。请稍后重新检查。";
            else if(e is UnauthorizedAccessException||e is IOException)updateError="下载中断或无法保存，请检查网络与磁盘空间，或从发布页下载。";
            else updateError="下载未完成，请检查网络后重试，或从发布页下载。";
        }finally{
            transfer=null;cts.Dispose();downloadTask=null;
            if(!quit&&!closed){
                ShowBadge();DrawUpdate();
                if(updateDialog==null&&updateError!="")Note(updateError+" 点击版本号重试。");
            }
        }
    }
    void ShowDownload(){
        try{Process.Start("explorer.exe","/select,\""+downloaded+"\"");}
        catch(Exception){updateError="无法打开文件夹，请按下方路径查找。";DrawUpdate();}
    }
    void SwitchVersion(){
        if(Projecting||busy){updateError="请先结束投屏和当前操作，再启动新版。";DrawUpdate();return;}
        try{update.Launch(downloaded,DisplayVersion);}
        catch(Exception e){
            if(e is IOException||e is InvalidDataException){
                downloaded=null;updateError="文件已丢失或发生变化，请重新下载。";ShowBadge();
            }else updateError="新版未启动，当前版本会保持运行。";
            DrawUpdate();return;
        }
        updateDialog.Close();ExitTray();
    }
}
