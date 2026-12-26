using System;
using System.IO;
using System.Linq;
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
    bool Projecting {get{return startingMirror!=null||audio.Count!=0||sessions.Count!=0||otherReader!=null&&!otherReader.HasExited;}}
    bool FilesInUse {get{return managers.Values.Any(m=>m.FileWorkInProgress);}}
    bool NotifyTransferBusy(){
        if(!FilesInUse)return false;
        new AppPrompt(PromptKind.TransferBusy,"").Show(updateDialog??win);
        return true;
    }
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
        label.Text=transfer!=null?L.T("Ui.UpdatePanel.Downloading"):downloaded!=null?L.T("Ui.UpdatePanel.UpdateReady"):L.T("Ui.UpdatePanel.UpdateAvailable");
        label.Visibility=HasUpdate||transfer!=null||downloaded!=null?Visibility.Visible:Visibility.Collapsed;
        Find<Button>("VersionButton").ToolTip=label.Visibility==Visibility.Visible?L.T("Ui.UpdatePanel.View")+updates.Available:L.T("Ui.Help.CheckForUpdates");
    }
    void SaveUpdates(){
        if(!updates.Save(OptionsFile))Note(L.T("Ui.UpdatePanel.UsingTheseUpdatePreferencesForThis"));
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
        if(!CanOpenMainDialog()||NotifyTransferBusy())return;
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
        if(!auto&&NotifyTransferBusy())return;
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
            updateError=source==UpdateHost.Auto?L.T("Ui.UpdatePanel.NeitherGitHubNorGiteeReturnedA"):
                L.F("Ui.UpdatePanel.CouldntGetReleaseInformationFromRetry",source);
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
            !inTray&&!concealed&&!busy&&!Projecting&&!FilesInUse&&!AdvancedOpen&&detailDevice==null&&
            !win.OwnedWindows.Cast<Window>().Any(w=>w.IsVisible);
    }
    void OpenUpdate(){
        if(updateDialog!=null||quit||closed)return;
        var dlg=new Window{Owner=win,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Title=L.T("Ui.UpdatePanel.AppUpdates"),Width=514,MaxHeight=SystemParameters.WorkArea.Height,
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
        catch(Exception){updateError=L.T("Ui.UpdatePanel.CouldntOpenTheBrowserTryAgain");DrawUpdate();}
    }
    void DrawUpdate(){
        if(updateDialog!=null)updateDialog.Content=UpdateCard();
    }
    // Each selector edits only this operation. Neither changes daily startup checks.
    FrameworkElement SourcePicker(bool download){
        var panel=new StackPanel{Margin=new Thickness(0,16,0,0)};
        string label=download?L.T("Ui.UpdatePanel.DownloadFrom"):L.T("Ui.UpdatePanel.CheckOn");
        panel.Children.Add(Txt(label,14,"154B44",true));
        var hosts=download?MirrorRelease.DownloadHosts:new[]{UpdateHost.GitHub,UpdateHost.Gitee};
        var choices=new[]{UpdateHost.Auto}.Concat(hosts).ToArray();
        var row=new System.Windows.Controls.Primitives.UniformGrid{Columns=choices.Length,Rows=1};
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
                System.Windows.Automation.AutomationProperties.SetName(button,label+" "+button.Content+(active?L.T("Ui.UpdatePanel.Selected"):""));
            }
            if(selectedHost==UpdateHost.Auto){
                hint.Text=download?L.T("Ui.UpdatePanel.TryCNBThenGitHub"):L.T("Ui.UpdatePanel.CheckGitHubFirstTryGiteeIf");
            }else{
                hint.Text=download?L.F("Ui.UpdatePanel.DownloadOnlyFromAndVerifyIt",selectedHost,update.tag_name,update.Source):
                    L.F("Ui.UpdatePanel.CheckOnlyThisTimeStartupChecks",selectedHost);
            }
        };
        foreach(UpdateHost host in choices){
            var b=Btn(host==UpdateHost.Auto?L.T("Ui.UpdatePanel.Auto"):host.ToString(),()=>{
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
        close.ToolTip=getting?L.T("Ui.UpdatePanel.DownloadInBackground"):L.T("Ui.Help.Close");close.Padding=new Thickness(0);
        close.FontSize=20;close.Width=close.Height=close.MinHeight=30;
        DockPanel.SetDock(close,Dock.Right);top.Children.Add(close);
        var icon=Txt(pickingCheck||checking?"↻":ready||update==null&&!failed?"✓":"↓",27,"FFFFFF",true);
        icon.HorizontalAlignment=HorizontalAlignment.Center;
        var badge=Box(icon,"08796B",0);badge.Width=badge.Height=46;badge.Margin=new Thickness(0,0,14,0);
        DockPanel.SetDock(badge,Dock.Left);top.Children.Add(badge);
        var heading=new StackPanel();
        string title=pickingCheck?L.T("Ui.Help.CheckForUpdates"):checking?L.T("Ui.UpdatePanel.CheckingForUpdates"):ready?L.T("Ui.UpdatePanel.UpdateReady"):getting?L.T("Ui.UpdatePanel.DownloadingUpdate"):failed?L.T("Ui.UpdatePanel.UpdateIncomplete"):update!=null?L.T("Ui.UpdatePanel.UpdateAvailable"):L.T("Ui.UpdatePanel.YoureUpToDate");
        heading.Children.Add(Txt(title,22,"123C39",true));
        heading.Children.Add(Txt(L.T("Ui.UpdatePanel.VersionPrefix")+DisplayVersion+(update==null||checking||pickingCheck?"":"     →     "+update.tag_name),14,"42736C",true));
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
            button(L.T("Ui.Tray.Cancel"),()=>updateDialog.Close(),false);
            button(L.T("Ui.UpdatePanel.CheckNow"),()=>CheckUpdates(false),true);
        }else if(checking){
            panel.Children.Add(new ProgressBar{IsIndeterminate=true,Height=5,Margin=new Thickness(0,22,0,0),Foreground=C("08796B")});
            info(checkHost==UpdateHost.Auto?L.T("Ui.UpdatePanel.CheckingGitHubIfUnavailableWellTry"):L.F("Ui.UpdatePanel.Checking",checkHost),"50716C");
            button(L.T("Ui.UpdatePanel.ChangeSource"),ChooseCheck,false);
        }else if(ready&&update.Installer){
            info(L.T("Ui.UpdatePanel.InstallerPassedSHA256VerificationContinuing"),"08695F");
            info(L.T("Ui.UpdatePanel.PairingsLayoutsAndSettingsWillBe"),"435F61");
            button(L.T("Ui.UpdatePanel.InstallLater"),()=>updateDialog.Close(),false);
            button(L.T("Ui.UpdatePanel.InstallAndRestart"),SwitchVersion,true);
        }else if(ready){
            info(L.F("Ui.UpdatePanel.DownloadFromVerifiedWithSHA256",update.DownloadSource??MirrorRelease.DownloadHosts[0].ToString()),"08695F");
            info(downloaded,"435F61");
            button(L.T("Ui.UpdatePanel.OpenFolder"),ShowDownload,false);
            button(L.T("Ui.UpdatePanel.QuitAndStartNewVersion"),SwitchVersion,true);
        }else if(getting){
            meter=new ProgressBar{Value=downloadedPercent,Height=8,Margin=new Thickness(0,24,0,0),Foreground=C("0C917F"),Background=C("E1EFEC"),BorderThickness=new Thickness(0)};
            progressLabel=Txt(ProgressText(),14,"42645F");progressLabel.Margin=new Thickness(0,10,0,0);
            panel.Children.Add(meter);panel.Children.Add(progressLabel);
            if(update.Installer)info(installAfterDownload?L.T("Ui.UpdatePanel.AfterVerificationTheAppWillInstall"):L.T("Ui.UpdatePanel.AfterTheDownloadStopMirroringAnd"),"435F61");
            button(L.T("Ui.UpdatePanel.CancelDownload"),()=>{if(transfer!=null)transfer.Cancel();},false);
            button(L.T("Ui.UpdatePanel.RunInBackground"),()=>updateDialog.Close(),true);
        }else if(update==null){
            if(!failed)info(L.T("Ui.UpdatePanel.NoUpdateNeeded")+(checkedSource==""?"":L.T("Ui.UpdatePanel.CheckedOn")+checkedSource),"42645F");
            button(L.T("Ui.UpdatePanel.ChangeSource"),ChooseCheck,false);
            button(L.T("Ui.UpdatePanel.OK"),()=>updateDialog.Close(),true);
        }else{
            var section=new StackPanel();
            var header=new DockPanel();
            var source=Btn(update.Source+" ↗",BrowseRelease);
            source.Background=Brushes.Transparent;source.Padding=new Thickness(3);source.MinHeight=26;
            DockPanel.SetDock(source,Dock.Right);header.Children.Add(source);
            var again=Btn(L.T("Ui.UpdatePanel.ChangeSource2"),ChooseCheck);again.Background=Brushes.Transparent;again.Padding=new Thickness(9,3,9,3);again.MinHeight=26;
            DockPanel.SetDock(again,Dock.Right);header.Children.Add(again);
            string headingKey=update.ShowOriginalNotes?"Ui.UpdatePanel.ReleaseNotesOriginal":"Ui.UpdatePanel.ReleaseNotes";
            header.Children.Add(Txt(L.T(headingKey),15,"0A5F54",true));section.Children.Add(header);
            var bodyText=Txt(update.Summary,14,"264E4B");bodyText.TextWrapping=TextWrapping.Wrap;
            section.Children.Add(new ScrollViewer{Content=bodyText,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                MaxHeight=Math.Min(186,SystemParameters.WorkArea.Height*.22),Margin=new Thickness(0,6,0,0)});
            var box=Box(section,"F0F7F5",14);box.Margin=new Thickness(0,18,0,0);panel.Children.Add(box);
            if(update.CanDownload)panel.Children.Add(SourcePicker(true));
            else info(L.T("Ui.UpdatePanel.PackageOrChecksumUnavailableCheckAnother"),"4D6E69");
            if(update.Installer&&update.CanDownload)
                info(Projecting||busy?L.T("Ui.UpdatePanel.OnlyTheInstallerWillDownloadNow"):L.T("Ui.UpdatePanel.TheAppWillUpgradeInPlace"),"08695F");
            button(L.T("Ui.UpdatePanel.SkipVersion"),()=>{updates.Skipped=update.tag_name;SaveUpdates();updateDialog.Close();},false);
            button(L.T("Ui.UpdatePanel.RemindMeLater"),()=>updateDialog.Close(),false);
            if(update.CanDownload)button(update.Installer&&(Projecting||busy)?L.T("Ui.UpdatePanel.DownloadOnly"):L.T("Ui.UpdatePanel.UpdateNow"),StartDownload,true);
            else button(L.F("Ui.UpdatePanel.Open",update.Source),BrowseRelease,true);
        }
        panel.Children.Add(actions);
        var card=Box(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false},"FFFFFF",0);
        card.Margin=new Thickness(14);card.CornerRadius=new CornerRadius(17);
        card.BorderBrush=C("D1E6E1");card.BorderThickness=new Thickness(1);
        card.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=19,ShadowDepth=3,Opacity=.23};
        return card;
    }
    string ProgressText(){
        string host=downloadHost==UpdateHost.Auto?(update.DownloadSource??MirrorRelease.DownloadHosts[0].ToString()):downloadHost.ToString();
        return downloadedPercent>=98?L.T("Ui.UpdatePanel.DownloadCompleteVerifyingSHA256"):downloadedPercent==0?L.F("Ui.UpdatePanel.ConnectingTo",host):host+L.T("Ui.UpdatePanel.Downloading2")+downloadedPercent+"%";
    }
    async void StartDownload(){
        if(transfer!=null||checking||update==null||!update.CanDownload||quit||closed)return;
        if(NotifyTransferBusy())return;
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
            else if(e is InvalidDataException||e is BadImageFormatException)updateError=L.T("Ui.UpdatePanel.FileOrVersionCheckFailedUpdate");
            else if(source!=UpdateHost.Auto&&e is System.Net.WebException)updateError=L.F("Ui.UpdatePanel.DownloadFromFailedRetryOrChoose",source);
            else if(e is UnauthorizedAccessException||e is IOException)updateError=L.T("Ui.UpdatePanel.DownloadInterruptedOrCouldntBeSaved");
            else updateError=L.T("Ui.UpdatePanel.DownloadIncompleteCheckYourNetworkAnd");
        }finally{
            transfer=null;cts.Dispose();downloadTask=null;
            if(quit||closed)candidate.DiscardSetup();
            if(!quit&&!closed){
                ShowBadge();DrawUpdate();
                if(updateDialog==null&&updateError!="")Note(updateError+L.T("Ui.UpdatePanel.GoToHelpCheckForUpdates"));
            }
        }
        if(installAfterDownload&&downloaded!=null&&!quit&&!closed&&updateDialog!=null&&updateDialog.IsVisible&&
            !concealed&&!inTray&&!Projecting&&!busy)SwitchVersion();
    }
    void ShowDownload(){
        try{Process.Start("explorer.exe","/select,\""+downloaded+"\"");}
        catch(Exception){updateError=L.T("Ui.UpdatePanel.CouldntOpenTheFolderUseThe");DrawUpdate();}
    }
    void SwitchVersion(){
        if(NotifyTransferBusy())return;
        if(Projecting||busy){updateError=L.T("Ui.UpdatePanel.FinishMirroringAndAnyActiveOperations");DrawUpdate();return;}
        if(update.Installer!=Installation.Installed){
            updateError=L.T("Ui.UpdatePanel.InstallationHasChangedQuitAndReopen");DrawUpdate();return;
        }
        if(update.Installer&&!Profile.Same(Installation.Self,Installation.Active)){
            updateError=L.T("Ui.UpdatePanel.OpenTheCurrentlyInstalledVersionTo");DrawUpdate();return;
        }
        try{update.Launch(downloaded,DisplayVersion);}
        catch(Exception e){
            if(e is IOException||e is InvalidDataException){
                update.DiscardSetup();
                downloaded=null;updateError=L.T("Ui.UpdatePanel.TheFileIsMissingOrHas");ShowBadge();
                if(e is InvalidDataException)updateError=e.Message;
            }else updateError=L.T("Ui.UpdatePanel.TheNewVersionDidntStartThis");
            DrawUpdate();return;
        }
        updateDialog.Close();ExitTray();
    }
}
