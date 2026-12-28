using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Media;
using System.Text.RegularExpressions;

// Built only by -Test. Exercise the same live resource dictionary as the shipped
// windows, with a new profile, mock devices, local folders and no network access.
internal partial class Wizard {
    static IEnumerable<T> Visuals<T>(DependencyObject root) where T:DependencyObject{
        if(root is T)yield return (T)root;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var v in Visuals<T>(VisualTreeHelper.GetChild(root,i)))yield return v;
    }
    static void LocaleClick(Button button){
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static void Offscreen(Window w){
        w.WindowStartupLocation=WindowStartupLocation.Manual;
        w.Left=-14000;w.Top=-14000;w.ShowActivated=false;w.ShowInTaskbar=false;
        w.Show();w.UpdateLayout();
    }
    static readonly HashSet<string> localeIssues=new HashSet<string>();
    static void CheckLabels(string id,params string[] texts){
        foreach(var s in texts){
            if(string.IsNullOrEmpty(s))continue;
            if((!L.Chinese&&Regex.IsMatch(s,@"[\u3400-\u9FFF，。、「」]"))||Regex.IsMatch(s,@"^Ui\.|\{\d+\}"))
                localeIssues.Add("Untranslated "+id+" · "+s);
        }
    }
    static void InspectLocale(Window view,string id,bool picture=true){
        view.UpdateLayout();
        string scene=L.Code+"-"+id;
        var root=(FrameworkElement)view.Content;
        CheckLabels(scene,view.Title);
        foreach(var node in Visuals<FrameworkElement>(root)){
            if(!node.IsVisible)continue;
            var label=node as TextBlock;
            var field=node as TextBox;
            var item=node as ContentControl;
            CheckLabels(scene,AutomationProperties.GetName(node),node.ToolTip as string,
                label==null?null:label.Text,field==null?null:field.Text,item==null?null:item.Content as string);
            if(label==null||label.Text==""||label.TextTrimming!=TextTrimming.None)continue;
            // A horizontal stack can clip a child even when the text itself
            // measured at its full width. Check ancestor clips up to a scroll area.
            for(FrameworkElement host=label;host!=null&&!(host is ScrollViewer);host=VisualTreeHelper.GetParent(host) as FrameworkElement){
                var clip=LayoutInformation.GetLayoutClip(host);
                if(clip==null)continue;
                var area=new Rect(label.RenderSize);
                if(host!=label)area=label.TransformToAncestor(host).TransformBounds(area);
                bool clipped=area.Left<clip.Bounds.Left-2||area.Right>clip.Bounds.Right+2;
                if(host==label&&label.ActualHeight>clip.Bounds.Height+2)clipped=true;
                if(clipped)localeIssues.Add("CLIP "+scene+" "+label.Name+" "+label.Text+" in "+host.GetType().Name+" "+host.Name);
            }
        }
        if(picture)Save(root,"lang-"+scene);
    }
    static void SelectLanguage(LanguageMenu menu,string code){
        Button selected;
        var panel=menu.Panel(out selected);
        var host=new Grid{Background=C("F3F7F6")};
        System.Windows.Documents.TextElement.SetFontFamily(host,L.Font);
        host.Children.Add(panel);
        host.Measure(new Size(400,600));
        host.Arrange(new Rect(host.DesiredSize));host.UpdateLayout();
        Save(host,"lang-"+L.Code+"-selector");
        var buttons=Visuals<Button>(panel).ToList();
        Assert(buttons.Count==3&&selected!=null&&(string)selected.Tag==L.Choice,"two languages, automatic option and current selection");
        LocaleClick(buttons.Single(b=>(string)b.Tag==code));
    }
    static void CatalogTests(string root){
        foreach(var zone in new[]{"China Standard Time","Taipei Standard Time","Asia/Taipei","Asia/Hong_Kong","Asia/Macau","Asia/Shanghai"})
            Assert(L.ForZone(zone)=="zh-CN","Chinese zone "+zone);
        foreach(var zone in new[]{null,"","UTC","Unknown","Singapore Standard Time","Pacific Standard Time","Russian Standard Time","Asia/Tokyo","Europe/Berlin"})
            Assert(L.ForZone(zone)=="en","English fallback "+zone);
        string file=Path.Combine(root,L.FileName);
        Assert(!File.Exists(file)&&L.ReadChoice(root)==L.Auto,"first launch follows zone");
        L.Select(L.ReadChoice(root));
        Assert(L.Code==L.ForZone(TimeZoneInfo.Local.Id),"automatic selection uses this PC’s time zone");
        File.WriteAllText(file,"xxx");
        Assert(L.ReadChoice(root)==L.Auto,"invalid preference returns to automatic selection");
        foreach(string choice in new[]{"en","zh-CN",L.Auto}){
            L.Save(root,choice);
            Assert(L.ReadChoice(root)==choice,"read back "+choice);
        }
        string moved=Path.Combine(Path.GetDirectoryName(root),"moved");
        Profile.Change(root,root,moved,false);
        L.Save(root,"en");
        Assert(L.ReadChoice(root)=="en"&&File.ReadAllText(file)==L.Auto,"save language in relocated profile");
        Profile.Change(root,moved,root,true);
        Assert(L.ReadChoice(root)=="en","restore profile with language");
        var keys=new List<string>();
        foreach(string code in L.Codes){
            L.Select(code);
            using(var stream=Bridge.Resource("lang."+code))
            using(var reader=new StreamReader(stream)){
                var lines=reader.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
                var names=lines.Where(l=>!l.StartsWith("#")).Select(l=>l.Split('\t')[0]).ToList();
                if(keys.Count==0)keys=names;
                Assert(names.Count>=950&&names.Count==names.Distinct().Count()&&keys.OrderBy(k=>k).SequenceEqual(names.OrderBy(k=>k)),"embedded catalog "+code);
                foreach(string key in names){
                    string value=L.F(key,"[[A]]","[[B]]","[[C]]");
                    if(string.IsNullOrWhiteSpace(value))throw new InvalidDataException(key);
                    CheckLabels(code+" "+key,value);
                }
            }
        }
        L.Select("zh-CN");
    }
    static Phone SamplePhone(string name,string address){
        return new Phone{Id=address,Name=name,Info=new DeviceInfo{Brand=name.Split(' ')[0],Api=35,Release="15",Hid="rw"}};
    }
    static void LanguageSetup(Wizard w){
        w.ShowTools();
        InspectLocale(w.win,"tools");
        SelectLanguage(w.guideLanguage,"en");
        Assert(w.needsTools&&w.Find<TextBlock>("Headline").Text==L.T("Ui.Tools.Title"),"tools setup follows language");
        InspectLocale(w.win,"tools");
        SelectLanguage(w.guideLanguage,"zh-CN");
        w.needsTools=false;
        w.started=true;
        w.StartAdding();
        w.SelectBrand(BrandGuide.ById("xiaomi"));
        SelectLanguage(w.guideLanguage,"en");
        Assert(w.brand.Id=="xiaomi"&&w.page==0,"brand survives switching");
        foreach(var brand in BrandGuide.All.Where(b=>b.Id!="huawei")){
            w.SelectBrand(brand);
            InspectLocale(w.win,"brand-"+brand.Id,brand.Id=="xiaomi");
            w.WirelessSetup();
            InspectLocale(w.win,"wireless-"+brand.Id,brand.Id=="xiaomi");
        }
        w.SelectBrand(BrandGuide.ById("xiaomi"));
        w.PairQR();
        string name=w.qrName;
        DateTime expiry=w.qrExpiry;
        w.ChangeLanguage("zh-CN");
        Assert(w.qrName==name&&w.qrExpiry==expiry,"valid QR challenge survives switching");
        w.ChangeLanguage("en");
        InspectLocale(w.win,"qr");
        w.PairDigits();
        w.pairBox.Text="192.0.2.1:31337";w.secret.Password="012345";
        var field=w.secret;
        w.ChangeLanguage("zh-CN");w.ChangeLanguage("en");
        Assert(field==w.secret&&field.SecurePassword.Length==6&&w.pairBox.Text=="192.0.2.1:31337","switch retains pairing input");
        field.Clear();InspectLocale(w.win,"code");
        w.Manual("");w.manualBox.Text="192.0.2.1:33333";
        w.ChangeLanguage("zh-CN");w.ChangeLanguage("en");
        Assert(w.manualBox.Text=="192.0.2.1:33333","manual address survives switching");
        InspectLocale(w.win,"manual");
        w.started=false;
        w.Ready();
    }
    static void LanguageHome(Wizard w){
        w.snapshot.Phones.Add(SamplePhone("Xiaomi 14 Pro","192.0.2.16:37241"));
        w.Ready();
        w.RenderApps(Enumerable.Repeat(InstallState.Installed,AppLink.All.Length).ToArray());
        foreach(string code in new[]{"zh-CN","en","zh-CN","en"}){
            SelectLanguage(w.homeLanguage,code);
            Assert(w.win.Title==WindowCaption&&L.ReadChoice(profileHome)==code&&w.Find<Button>("Novel").IsEnabled,"switch title, preference and app state "+code);
            InspectLocale(w.win,"home");
            w.ShowDetails(w.selected);InspectLocale(w.win,"details");w.DismissDetails();
        }
        double width=w.win.Width,height=w.win.Height;
        w.win.Width=w.win.MinWidth;w.win.Height=w.win.MinHeight;Spin(50);
        InspectLocale(w.win,"compact");
        w.Find<ScrollViewer>("HomeScroll").ScrollToBottom();Spin(50);
        InspectLocale(w.win,"compact-apps");
        w.Find<ScrollViewer>("HomeScroll").ScrollToTop();
        w.win.Width=width;w.win.Height=height;Spin(50);
        w.snapshot.Phones.Add(SamplePhone("Samsung Galaxy S24","192.0.2.17:33333"));
        w.snapshot.Phones.Add(SamplePhone("Pixel 9","192.0.2.18:34000"));
        w.Ready();InspectLocale(w.win,"cards");
        w.snapshot.Phones.RemoveRange(1,2);w.Ready();
        w.MouseSettings();InspectLocale(w.win,"advanced");
        w.Press("Compatibility · DPI");InspectLocale(w.win,"dpi");
        w.Press("Direct touch");InspectLocale(w.win,"touch");w.CloseAdvanced();
        int priorHotId=w.hotId;
        w.hotId=1; // Display the configured shortcut without registering it.
        var urls=new List<string>();
        var oldOpen=w.openRepository;
        w.openRepository=urls.Add;
        var help=w.HelpDialog(delegate{});Offscreen(help);
        w.openRepository=oldOpen;
        w.hotId=priorHotId;
        int index=0;
        foreach(Button b in ((StackPanel)help.FindName("Topics")).Children){
            LocaleClick(b);InspectLocale(help,"help-"+(++index));
            if(index==2||index==3||index==5||index==7){
                var scroller=(ScrollViewer)help.FindName("TopicScroll");
                Assert(scroller.ScrollableWidth==0&&scroller.ScrollableHeight==0,"mirror/tools/privacy fit "+L.Code+" "+index+" "+scroller.ScrollableHeight);
            }
        }
        Assert(index==10,"all help topics rendered");
        CheckNotices(help,urls);
        help.Close();
    }
    // Operate the same controls in the Chinese and English help windows.
    static void CheckNotices(Window help,List<string> urls=null){
        var topics=(StackPanel)help.FindName("Topics");
        var title=(TextBlock)help.FindName("TopicTitle");
        Assert(title.Text==(L.Chinese?"开源许可与第三方声明":"Open-source licenses and third-party notices"),"localized notices heading "+L.Code);
        var reader=(Grid)help.FindName("NoticeReader");
        var scroll=(ScrollViewer)help.FindName("TopicScroll");
        var text=(TextBox)help.FindName("NoticeText");
        var back=(Button)help.FindName("NoticeBack");
        var find=(TextBox)help.FindName("NoticeFind");
        var next=(Button)help.FindName("NoticeNext");
        var links=Visuals<Button>((StackPanel)help.FindName("TopicBody")).ToDictionary(b=>(string)b.Tag);
        Assert(links.Count==14&&scroll.ScrollableHeight==0&&!reader.IsVisible,"notices index fits without scrolling "+L.Code+" overflow "+scroll.ScrollableHeight+" links "+links.Count);
        string original;
        using(var source=new StreamReader(Bridge.Resource("notices.txt")))original=source.ReadToEnd();
        Assert(original.Contains("Copyright (c) 2026 PurpleScorpion")&&original.Contains("unmodified upstream scrcpy 5.1")&&
            original.Contains("VirtualPointer.cs")&&original.Contains("InputTunnel.cs")&&
            original.Contains("AdbWinUsbApi.dll")&&original.Contains("The MIT License (MIT)"),"embedded notices contain original attribution and upstream client provenance");
        foreach(string id in new[]{"SuiShouMirror","scrcpy","QRCoder","SDL","dav1d","libusb","FFmpeg","Android SDK Platform Tools","Assets","All","MinGW","Kotlin","zlib","Sources"}){
            LocaleClick(links[id]);help.UpdateLayout();
            string expected=original;
            if(id=="Assets")expected=original.Substring(0,original.IndexOf("====== SuiShouMirror ======",StringComparison.Ordinal));
            else if(id=="Sources"){
                var panel=(StackPanel)help.FindName("LibraryLinks");
                Assert(panel.IsVisible&&text.Text.Contains("--use-local-libraries")&&
                    text.Text.Contains(@"%LOCALAPPDATA%\SuiShouMirror\scrcpy-5.1-x64\custom"),"localized library instructions");
                expected=text.Text;
                if(urls!=null){
                    foreach(Button link in panel.Children.OfType<Button>())LocaleClick(link);
                    string tail="/releases/download/"+DisplayVersion+"/SuiShouMirror-"+DisplayVersion+"-third-party-sources.zip";
                    Assert(urls.SequenceEqual(new[]{MirrorRelease.CNBRepo+"/-"+tail,MirrorRelease.GitHubRepo+tail}),
                        "only CNB and GitHub offer library source downloads for this version");
                }
                InspectLocale(help,"notice-sources");
            }
            else if(id!="All"){
                string mark="====== "+id+" ======";
                int start=original.IndexOf(mark,StringComparison.Ordinal)+mark.Length;
                int end=original.IndexOf("\n====== ",start,StringComparison.Ordinal);
                expected=original.Substring(start,(end<0?original.Length:end)-start);
            }
            Assert(reader.IsVisible&&!scroll.IsVisible&&text.IsReadOnly&&!text.IsUndoEnabled&&
                   text.Text.Trim()==expected.Trim()&&find.Text=="","complete offline text "+id+" "+L.Code);
            if(id=="SDL")Assert(text.Text.Contains("Adrien Descamps")&&text.Text.Contains("HIDAPI"),"embedded SDL dependencies");
            if(id=="MinGW")Assert(text.Text.Contains("Lucent Technologies")&&text.Text.Contains("Zope Public License"),"embedded CRT notices");
            if(id=="scrcpy"){
                InspectLocale(help,"notice-scrcpy");
                find.Text="patent";LocaleClick(next);
                int hit=text.SelectionStart;
                Assert(hit>0&&text.SelectedText.ToLowerInvariant()=="patent","find in license");
                LocaleClick(next);
                Assert(text.SelectionStart>hit,"next occurrence in license");
                find.Text="not-a-match-ssm";LocaleClick(next);help.UpdateLayout();
                Assert(((TextBlock)help.FindName("NoticeResult")).Text==(L.Chinese?"未找到":"No match"),"localized search feedback");
            }
            if(id=="All"){
                Assert(text.Text==original&&original.Length>1000000,"all notices preserved including final newline");
                find.Text="unmodified upstream scrcpy";LocaleClick(next);
                Assert(text.SelectedText==find.Text,"search covers attribution");
                // A unique phrase near the end of the bundled ADB notice.
                find.Text="Neither the name Facebook, nor Meta";LocaleClick(next);help.UpdateLayout();
                var position=text.GetRectFromCharacterIndex(text.SelectionStart);
                Assert(text.SelectedText==find.Text&&!position.IsEmpty&&position.Y>=-2&&position.Y<text.ActualHeight,
                    "wrapped search result scrolls into view near the end of the document");
                find.Text="unmodified upstream scrcpy";LocaleClick(next);help.UpdateLayout();
                Assert(text.SelectedText==find.Text&&text.VerticalOffset<text.ExtentHeight/2,"search wraps to the beginning");
            }
            LocaleClick(back);help.UpdateLayout();
            Assert(!reader.IsVisible&&scroll.IsVisible&&text.Text=="","back to notices without keeping a second text copy");
        }
        LocaleClick(links["scrcpy"]);
        LocaleClick((Button)topics.Children[0]);help.UpdateLayout();
        Assert(!reader.IsVisible&&scroll.IsVisible&&text.Text==""&&title.Text==L.T("Ui.Home.Connect"),"switch topics while reading");
        LocaleClick((Button)topics.Children[topics.Children.Count-1]);help.UpdateLayout();
    }
    static void LanguageFiles(Wizard w,string root){
        string pc=Path.Combine(root,"Documents"),phone=Path.Combine(root,"Download");
        Directory.CreateDirectory(pc);Directory.CreateDirectory(phone);
        File.WriteAllText(Path.Combine(pc,"Example.txt"),"Example");
        var manager=new FileManager("Xiaomi 14 Pro    ·    192.0.2.16",pc,new LocalFiles(),phone);
        w.managers.Add("test",manager);
        Window view=manager.Window;
        Offscreen(view);Spin(350);
        InspectLocale(view,"files");
        manager.PC.Entries.SelectedIndex=0;
        LocaleClick(manager.PC.Button("Delete"));
        w.ChangeLanguage("zh-CN");
        Assert(((TextBlock)view.FindName("PromptTitle")).Text==L.F("Ui.FileManager.PermanentlyDeleteTheSelection",1),"deletion text follows language with count");
        w.ChangeLanguage("en");
        InspectLocale(view,"delete-files");
        Assert(((TextBlock)view.FindName("PromptBody")).Text.Contains("Example.txt"),"file name preserved in localized prompt");
        LocaleClick((Button)view.FindName("Dismiss"));
        LocaleClick(manager.PC.Button("Rename"));
        var input=(TextBox)view.FindName("Input");
        input.Text="New folder";w.ChangeLanguage("zh-CN");
        Assert(input.Text=="New folder","never translate a typed name, even if it looks like a label");
        w.ChangeLanguage("en");LocaleClick((Button)view.FindName("Dismiss"));
        LocaleClick(manager.PC.Button("Create"));w.ChangeLanguage("zh-CN");
        Assert(input.Text==L.T("Ui.Files.NewFolder"),"translate default folder name");
        string oldStatus=L.T("Ui.Resume.TransferStoppedTemporaryFilesWillBe")+L.T("Ui.Resume.SourceFileNotFound");
        string path=@"C:\Example\Doc.pdf",oldPath=L.T("Ui.FileTransfer.SkipLinksOrDownloadCloudFiles")+path;
        w.ChangeLanguage("en");LocaleClick((Button)view.FindName("Dismiss"));
        Assert(L.Diagnostic(oldStatus)==L.T("Ui.Resume.TransferStoppedTemporaryFilesWillBe")+L.T("Ui.Resume.SourceFileNotFound")&&
            L.Diagnostic(oldPath)==L.T("Ui.FileTransfer.SkipLinksOrDownloadCloudFiles")+path,"history diagnostics retain paths when relocalized");
        var job=new TransferJob{Item=new FileItem{Name="Archive.zip",Path="Archive.zip",Size=5000000000},Source=manager.PC.Store,
            Target=manager.Mobile.Store,Parent="/sdcard/Download",Status=JobStatus.Running,Phase="Ui.FileTransfer.CheckingSource"};
        job.CheckProgress(100,200);
        manager.jobs.Add(job);
        manager.SampleActivity(true);
        LocaleClick((Button)view.FindName("QueueButton"));
        w.ChangeLanguage("zh-CN");
        Assert(job.Label=="校验原文件"&&job.CheckPercent==50,"translate running verification in place");
        w.ChangeLanguage("en");
        Assert(job.Label=="Checking source"&&job.CheckPercent==50&&manager.PC.Selection.Count==1,"transfer progress and selection preserved");
        InspectLocale(view,"transfers");
        double originalWidth=view.Width,originalHeight=view.Height;
        view.Width=view.MinWidth;view.Height=view.MinHeight;Spin(60);
        InspectLocale(view,"transfers-compact");
        view.Width=originalWidth;view.Height=originalHeight;Spin(60);
        job.Status=JobStatus.Paused;job.Refresh();manager.SampleActivity(false);
        InspectLocale(view,"paused");
        manager.jobs.Clear();manager.PaintQueue();
        LocaleClick((Button)view.FindName("BackFiles"));
        InspectLocale(view,"files-return");
        job.Status=JobStatus.Done;job.Done=job.Size;job.Phase=null;
        manager.jobs.Add(job);manager.PaintQueue();
        FileSample(manager);
        InspectLocale(view,"drag");
        var clear=(Button)view.FindName("ClearHistoryQuick");
        Assert(clear.IsEnabled,"completed transfer enables Clear history in the file browser");
        LocaleClick(clear);
        InspectLocale(view,"clear-history");
        w.ChangeLanguage("zh-CN");
        Assert(((TextBlock)view.FindName("PromptTitle")).Text==L.F("Ui.TransferQueue.ClearFinishedTransfersFromHistory",1),
            "open history confirmation keeps the count when changing language");
        w.ChangeLanguage("en");
        Assert(((TextBlock)view.FindName("PromptTitle")).Text==L.F("Ui.TransferQueue.ClearFinishedTransfersFromHistory",1)&&
            ((Button)view.FindName("Accept")).Content.ToString()=="Clear","English clear action and count");
        LocaleClick((Button)view.FindName("Dismiss"));
        Assert(manager.jobs.Count==1,"closing the translated confirmation preserves history");
        view.Width=view.MinWidth;view.Height=view.MinHeight;Spin(80);
        InspectLocale(view,"files-compact");
        w.managers.Clear();view.Close();
    }
    static void LanguageDialogs(Wizard w,string root){
        string layouts=Path.Combine(root,"test-layouts");
        var book=GameBook.Load(layouts);
        string saved=book.Current.Export();
        Assert(book.Current.DisplayName=="Genshin Impact"&&book.Items.Any(m=>m.DisplayName=="Fanqie Reader"),"translated built-in layouts");
        Assert(GameLayout.Display("原神 (2)")=="Genshin Impact (2)"&&GameLayout.Display("原神-手柄")=="原神-手柄","only localize built-in copies");
        var editor=new LayoutEditor(book,layouts,null,null);
        var dialog=editor.Dialog;
        if(dialog.Content is Panel)((Panel)dialog.Content).Background=dialog.Background;
        Offscreen(dialog);InspectLocale(dialog,"layouts");
        LocaleClick((Button)dialog.FindName("Add"));InspectLocale(dialog,"add-key");
        LocaleClick((Button)dialog.FindName("CancelKey"));
        dialog.Width=dialog.MinWidth;dialog.Height=dialog.MinHeight;Spin(60);
        InspectLocale(dialog,"layouts-compact");
        Assert(book.Current.Export()==saved&&book.Current.Name=="原神","layout data stays language-independent");
        dialog.Close();
        foreach(PromptKind kind in Enum.GetValues(typeof(PromptKind))){
            var prompt=new AppPrompt(kind,"Sample");
            Offscreen(prompt.View);InspectLocale(prompt.View,"prompt-"+kind);
            if(kind==PromptKind.Uninstall){
                ((CheckBox)prompt.View.FindName("Purge")).IsChecked=false;
                InspectLocale(prompt.View,"keep-settings");
            }
            prompt.View.Close();
        }
        var originalFolder=Bridge.Bin;
        Bridge.Bin=Path.Combine(root,"empty-tools");
        var setup=new Setup();
        setup.Get<TextBox>("Folder").Text=@"C:\Apps\SuiShouMirror";
        Offscreen(setup.View);
        setup.ShowPage(1);setup.Get<CheckBox>("Desktop").IsChecked=false;
        SelectLanguage(setup.language,"zh-CN");
        Assert(setup.Get<TextBlock>("Heading").Text==L.T("Ui.Setup.CreateShortcuts"),"the installer stays on its current step");
        SelectLanguage(setup.language,"en");
        Assert(setup.Get<CheckBox>("Desktop").IsChecked==false&&setup.Get<TextBox>("Folder").Text==@"C:\Apps\SuiShouMirror","the installer keeps the folder and shortcut choices");
        for(int i=0;i<4;i++){setup.ShowPage(i);InspectLocale(setup.View,"setup-"+i);}
        setup.View.Close();
        Bridge.Bin=originalFolder;
        foreach(var code in new[]{"zh-CN","en"}){
            L.Select(code);
            foreach(bool saving in new[]{false,true}){
                var tool=new ToolsDialog(saving);
                Offscreen(tool.View);
                InspectLocale(tool.View,saving?"tools-export":"tools-dialog");
                if(!saving){
                    SelectLanguage(tool.Language,code=="en"?"zh-CN":"en");
                    InspectLocale(tool.View,"tools-language",false);
                    SelectLanguage(tool.Language,code);
                }
                tool.View.Close();
            }
        }
        var cleanup=w.CleanupDialog(new[]{root});Offscreen(cleanup);Spin(300);
        InspectLocale(cleanup,"cleanup");cleanup.Close();
        var shortcuts=w.ShortcutDialog();
        Offscreen(shortcuts);InspectLocale(shortcuts,"shortcuts");shortcuts.Close();
        w.pickingCheck=true;
        UpdatePicture(w,"lang-en-update");
        w.pickingCheck=false;
        w.update=SampleRelease(SampleTag(),new byte[256]);
        CheckLabels("release notes",w.update.Summary);
        UpdatePicture(w,"lang-en-offer");
        w.update=null;
    }
    static int LanguageTests(){
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        string id=Guid.NewGuid().ToString("N");
        string root=Path.Combine(dir,"lang-test-"+id);
        Installation.Key=@"Software\SuiShouMirror-Tests-"+id;
        Profile.Portable=profileHome=Path.Combine(root,"profile");
        memoryPath=Path.Combine(profileHome,"last-phone.txt");
        Directory.CreateDirectory(profileHome);
        try{
            CatalogTests(profileHome);
            var w=new Wizard();w.Lock(false);w.InitialPage();
            Offscreen(w.win);InspectLocale(w.win,"welcome");
            w.StartupError(L.T("Ui.Bridge.DebuggingServiceUnresponsiveTryAgainLater"));
            w.ChangeLanguage("en");
            Assert(w.Find<TextBlock>("Message").Text==L.T("Ui.Bridge.DebuggingServiceUnresponsiveTryAgainLater"),"relabel component error before the app is ready");
            InspectLocale(w.win,"startup-error");w.startError=null;w.ChangeLanguage("zh-CN");
            LanguageSetup(w);
            w.CreateTrayMenu();
            using(var icon=new System.Windows.Forms.NotifyIcon()){
                w.tray=icon;
                LanguageHome(w);
                w.ChangeLanguage("zh-CN");
                Assert(w.trayMenu.Items[0].Text==L.T("Ui.Tray.OpenApp"),"Chinese system tray menu");
                w.ChangeLanguage("en");
                Assert(w.trayMenu.Items[6].Text=="Quit SuiShouMirror","English system tray menu");
                foreach(System.Windows.Forms.ToolStripItem item in w.trayMenu.Items)CheckLabels("tray",item.Text);
                w.tray=null;w.trayMenu.Dispose();
            }
            LanguageFiles(w,root);
            LanguageDialogs(w,root);
            SelectLanguage(w.homeLanguage,L.Auto);
            Assert(L.Choice==L.Auto&&L.ReadChoice(profileHome)==L.Auto&&L.Code==L.ForZone(TimeZoneInfo.Local.Id),"restore automatic selection from home");
            w.win.Close();
            foreach(string issue in localeIssues)Console.WriteLine(issue);
            Assert(localeIssues.Count==0,"no untranslated captions, tooltips or accessible names");
            return 0;
        }finally{
            if(Directory.Exists(root)&&Path.GetDirectoryName(Path.GetFullPath(root))==dir.TrimEnd('\\')&&Path.GetFileName(root)=="lang-test-"+id)
                Directory.Delete(root,true);
        }
    }
}

// No work is enqueued. Keep the real footer and the fake job in the same state.
internal sealed partial class FileManager {
    internal void SampleActivity(bool start){
        if(start){running=1;StartBatch();}
        else{
            timer.Stop();batch.Dispose();batch=null;running=0;
            Get<ProgressBar>("Progress").Visibility=Visibility.Collapsed;
            Update(PC);Update(Mobile);PaintQueue();
        }
    }
}
