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
        var help=w.HelpDialog(delegate{});Offscreen(help);
        int index=0;
        foreach(Button b in ((StackPanel)help.FindName("Topics")).Children){
            LocaleClick(b);InspectLocale(help,"help-"+(++index));
        }
        Assert(index>=8,"all help topics rendered");
        help.Close();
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
        FileSample(manager);
        InspectLocale(view,"drag");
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
        var cleanup=w.CleanupDialog(new[]{root});Offscreen(cleanup);Spin(300);
        InspectLocale(cleanup,"cleanup");cleanup.Close();
        var shortcuts=w.ShortcutDialog();
        Offscreen(shortcuts);InspectLocale(shortcuts,"shortcuts");shortcuts.Close();w.shortcutInput=null;w.useExistingKey=null;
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
                Assert(w.trayMenu.Items[5].Text=="Quit SuiShouMirror","English system tray menu");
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
