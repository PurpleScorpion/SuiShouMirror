using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Threading;
using System.Web.Script.Serialization;

internal partial class Wizard {
    static string SampleTag(int ahead=1){
        var v=MirrorRelease.Number(DisplayVersion);
        return "v"+new Version(v.Major,v.Minor,v.Build+ahead);
    }
    const string BilingualNotes=
        "## 简体中文\n- 更新说明会跟随软件语言切换。\n- 没有对应语言的更新说明时，显示原文。\n\n"+
        "## English\n- Release notes now follow the app language.\n- If a translation is missing, you’ll see the original.\n\n"+
        "## 下载 / Downloads\n- Installer and portable ZIP";
    static void ReleaseNotesTests(string tag){
        byte[] data={1,2,3};
        string hash=new string('A',64);
        string notes=BilingualNotes.Replace("\n","\r\n")+"\r\n### SHA-256\r\n- ZIP　"+hash+"\r\n- SETUP　"+hash+"\r\n- SOURCES　"+new string('D',64)+"\r\n";
        var github=SampleRelease(tag,data,notes:notes);
        var gitee=SetupRelease(tag,true,null,notes);
        Assert(github.CanDownload&&gitee.CanDownload,"bilingual notes preserve GitHub and Gitee download metadata");
        Assert(github.Summary==gitee.Summary&&github.Summary.StartsWith("•  更新说明")&&!github.Summary.Contains("Release notes")&&
            !github.Summary.Contains("Installer")&&!github.Summary.Contains(hash),"show only Chinese notes, no download section or checksum");
        var reverse=SampleRelease(tag,data,notes:"Intro\n## English\n- **Fix** `A`\n## 简体中文\n- 修复 A\n### SHA-256\n- ZIP "+hash);
        var old=SampleRelease(tag,data,notes:"## 本次更新\n- 保留旧版说明\n## 下载\n- ignored");
        var only=SampleRelease(tag,data,notes:"## 简体中文\n- 仅有原文\n## English\n\n### SHA-256\n- ZIP "+hash);
        var missing=SampleRelease(tag,data,notes:"### SHA-256\n- ZIP "+hash);
        var longNotes=SampleRelease(tag,data,notes:"## 简体中文\n- "+new string('文',2500)+"\n## English\n- Short");
        Assert(reverse.Summary=="•  修复 A"&&longNotes.Summary.Length==2401&&longNotes.Summary.EndsWith("…"),
            "select a language before trimming long notes, including English-first releases");
        try{
            L.Select("en");
            Assert(github.Summary==gitee.Summary&&github.Summary.StartsWith("•  Release notes")&&!github.Summary.Contains("更新说明")&&
                !github.Summary.Contains(hash)&&!github.Summary.Contains("Installer"),"reuse the same GitHub and Gitee response in English");
            Assert(reverse.Summary=="•  Fix A"&&longNotes.Summary=="•  Short","handle Markdown and long preceding translations");
            Assert(old.ShowOriginalNotes&&only.ShowOriginalNotes&&!github.ShowOriginalNotes&&old.Summary=="•  保留旧版说明"&&only.Summary=="•  仅有原文","keep older or untranslated notes readable");
            Assert(!missing.ShowOriginalNotes&&missing.Summary==L.T("Ui.UpdateSource.NoReleaseNotesWereProvided"),"empty release uses localized fallback");
        }finally{L.Select("zh-CN");}
        Assert(github.Summary==gitee.Summary&&gitee.Summary.StartsWith("•  更新说明")&&gitee.CanDownload,"switch a cached release back to Chinese");
    }
    static MirrorRelease SampleRelease(string tag,byte[] bytes,bool draft=false,string digest=null,string host=null,string notes=null){
        string name="SuiShouMirror-"+tag+"-win-x64.zip";
        using(var sha=System.Security.Cryptography.SHA256.Create()){
            var hash="sha256:"+BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            var json=new JavaScriptSerializer().Serialize(new{tag_name=tag,draft=draft,prerelease=false,
                body=notes??BilingualNotes,
                assets=new[]{new{name="SuiShouMirror-"+tag+"-third-party-sources.zip",size=1234,state="uploaded",
                    digest="sha256:"+new string('d',64),browser_download_url=MirrorRelease.Releases+"download/"+tag+"/SuiShouMirror-"+tag+"-third-party-sources.zip"},
                    new{name=name,size=bytes.Length,state="uploaded",digest=digest??hash,
                    browser_download_url=(host??MirrorRelease.Releases)+"download/"+tag+"/"+name}}});
            return MirrorRelease.Parse(new MemoryStream(Encoding.UTF8.GetBytes(json)));
        }
    }
    static void UpdatePicture(Wizard w,string name){
        var el=new Grid{Background=C("E2EBE8")};el.Children.Add(w.UpdateCard());el.Resources[typeof(Button)]=w.win.Resources[typeof(Button)];
        el.Measure(new Size(514,690));el.Arrange(new Rect(0,0,514,el.DesiredSize.Height));el.UpdateLayout();Save(el,name);
    }
    static MirrorRelease SampleGitee(string tag,string hash,bool preview=false,bool legacy=false){
        string name="SuiShouMirror-"+tag+"-win-x64.zip";
        var json=new JavaScriptSerializer().Serialize(new{tag_name=tag,prerelease=preview,
            body=BilingualNotes+"\n### SHA-256\n- ZIP　"+hash+"\r\n",
            assets=legacy?new[]{new{name=name,browser_download_url=MirrorRelease.GiteeReleases+"download/"+tag+"/"+name}}:null});
        return MirrorRelease.Parse(new MemoryStream(Encoding.UTF8.GetBytes(json)),true);
    }
    static int TestCnbLive(){return TestDownloadsLive(UpdateHost.CNB);}
    static int TestSourceLive(){return TestDownloadsLive(UpdateHost.GitHub);}
    static int TestMirrorLive(){return TestDownloadsLive(UpdateHost.Auto);}
    static int TestDownloadsLive(UpdateHost choice){
        string folder=Path.Combine(dir,"live-"+Guid.NewGuid().ToString("N"));
        // Live checks never request Gitee. Its release format is covered by offline fixtures.
        foreach(bool setup in new[]{false,true}){
            var release=MirrorRelease.Latest(CancellationToken.None,UpdateHost.GitHub,setup);
            Assert(release.CanDownload&&release.Installer==setup,"GitHub metadata "+release.tag_name+" installer="+setup);
            var requests=new System.Collections.Generic.List<UpdateHost>();
            var expected=choice==UpdateHost.Auto?UpdateHost.GitHub:choice;
            MirrorRelease.BeforeRequest=(host,asset)=>{
                if(!asset||host==UpdateHost.Gitee)throw new Exception("Unexpected download source");
                requests.Add(host);
                if(choice==UpdateHost.Auto&&host==UpdateHost.CNB)throw new IOException("simulated CNB outage");
            };
            try{
                string path=release.Download(folder,CancellationToken.None,null,choice);
                Assert(requests.SequenceEqual(choice==UpdateHost.Auto?new[]{UpdateHost.CNB,UpdateHost.GitHub}:new[]{choice})
                    &&release.DownloadSource==expected.ToString()&&File.Exists(path),
                    "verified "+choice+" via "+expected+" installer="+setup+" without executing");
            }finally{MirrorRelease.BeforeRequest=null;release.DiscardSetup();}
        }
        return 0;
    }
    static MirrorRelease SetupRelease(string tag,bool mirror,string sum,string body,bool installer=true){
        string name="SuiShouMirror-"+tag+"-win-x64-setup.exe";
        string url=MirrorRelease.Releases+"download/"+tag+"/"+name;
        var json=new JavaScriptSerializer().Serialize(new{tag_name=tag,draft=false,prerelease=false,body=body,
            assets=mirror?null:new[]{new{name=name,browser_download_url=url,digest=sum,state="uploaded",size=1}}});
        return MirrorRelease.Parse(new MemoryStream(Encoding.UTF8.GetBytes(json)),mirror,installer);
    }
    static void InstallerTests(Wizard w,string tag,string folder){
        string sha=new string('A',64),other=new string('B',64);
        string notes=BilingualNotes+"\n### SHA-256\n- ZIP　"+other+"\n- SETUP　"+sha+"\r\n";
        var gh=SetupRelease(tag,false,"sha256:"+sha,notes);
        Assert(gh.CanDownload&&gh.Installer&&!SetupRelease(tag,false,"sha256:"+sha,notes,false).CanDownload,"select installer only for installed users");
        Assert(!SetupRelease(tag,true,null,"- ZIP "+sha).CanDownload&&!SetupRelease(tag,true,null,notes+"- SETUP "+sha).CanDownload,
            "Gitee requires exactly one SETUP checksum, never substitutes ZIP");
        w.update=gh;UpdatePicture(w,"installed-offer");
        w.downloaded="test";UpdatePicture(w,"installed-ready");
        var card=w.UpdateCard();card.Measure(new Size(514,690));card.Arrange(new Rect(0,0,514,card.DesiredSize.Height));card.UpdateLayout();
        Assert(PanelButton(card,"安装并重启")!=null&&PanelButton(card,"退出并启动新版")==null,"installed ready actions");
        w.downloaded=null;w.update=null;
        var package=Path.Combine(dir,WindowCaption+" 安装版.exe");
        if(!File.Exists(package))return;
        var hash=Installation.Digest(package);
        var real=SetupRelease(DisplayVersion,true,null,notes.Replace(sha,hash));
        using(var data=File.OpenRead(package)){
            bool rejected=false;
            try{SetupRelease(DisplayVersion,true,null,notes).Extract(data,folder,CancellationToken.None);}
            catch(InvalidDataException){rejected=true;}
            Assert(rejected,"installer checksum mismatch rejected");
            rejected=false;
            try{SetupRelease(tag,true,null,notes.Replace(sha,hash)).Extract(data,folder,CancellationToken.None);}
            catch(InvalidDataException){rejected=true;}
            Assert(rejected,"wrong installer version rejected");
            string path=real.Extract(data,folder,CancellationToken.None);
            Assert(Installation.Digest(path)==hash&&Path.GetDirectoryName(path)==Path.GetTempPath().TrimEnd('\\'),"verified installer saved in temporary folder");
            real.DiscardSetup();
            Assert(!File.Exists(path),"clean pending installer on exit");
            path=real.Extract(data,folder,CancellationToken.None);
            File.AppendAllText(path,"changed");
            rejected=false;
            try{real.Launch(path,"v1.0.0");}catch(InvalidDataException){rejected=true;}
            real.DiscardSetup();
            Assert(rejected&&File.Exists(path),"block launch and preserve replaced temporary file");
            File.Delete(path);
        }
    }
    static void HistoryUpdateTests(Wizard w,string folder,string tag){
        var journal=new TransferHistory(new string('e',64),folder);
        var mobile=new LocalFiles();
        var result=new TransferJob{Source=new LocalFiles(),Target=mobile,Destination=Path.Combine(folder,"copy.txt"),
            Item=new FileItem{Name="demo.txt",Path=Path.Combine(folder,"demo.txt")},Status=JobStatus.Done};
        journal.Save(new[]{result},mobile,false);
        var m=new FileManager("Demo",folder,mobile,folder,journal);
        m.Window.Owner=w.win;w.managers.Add(journal.Key,m);
        Action<Action,string> opens=(launch,label)=>{
            bool visible=false;
            w.win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                if(w.updateDialog==null)return;
                visible=w.updateDialog.IsVisible&&w.pickingCheck&&PanelButton(w.updateDialog.Content as FrameworkElement,"开始检查")!=null;
                w.updateDialog.Close();
            });
            launch();
            Assert(visible&&w.updateDialog==null,label);
        };
        opens(()=>LocaleClick(w.Find<Button>("VersionButton")),"version button opens with a hidden restored file window");
        w.win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
            var help=w.win.OwnedWindows.Cast<Window>().Single(x=>x.IsVisible);
            LocaleClick((Button)help.FindName("HelpUpdate"));
        });
        opens(()=>LocaleClick(w.Find<Button>("HomeHelp")),"Help opens the updater with restored transfer history");
        Offscreen(m.Window);
        opens(()=>w.ManualUpdate(true),"manual update opens with a visible non-modal file browser");
        w.update=SetupRelease(tag,false,"sha256:"+new string('A',64),BilingualNotes);
        w.pickingCheck=false;w.updateError="";w.downloaded=null;
        Func<string,bool> offers=text=>{
            var card=w.UpdateCard();card.Measure(new Size(514,690));card.Arrange(new Rect(0,0,514,card.DesiredSize.Height));card.UpdateLayout();
            return PanelButton(card,text)!=null;
        };
        Assert(offers("立即更新"),"completed history never prevents installing");
        var job=m.jobs.Single();
        Action<Action,string> blocked=(launch,label)=>{
            bool notified=false;
            var watch=w.win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                var popup=w.win.OwnedWindows.Cast<Window>().SingleOrDefault(x=>x.IsVisible&&x!=m.Window);
                if(popup==null)return;
                var message=popup.FindName("Detail") as TextBlock;
                notified=w.updateDialog==null&&message!=null&&message.Text=="文件传输中，请等待文件传输完毕后再试。"&&
                    !((Button)popup.FindName("Cancel")).IsVisible&&((Button)popup.FindName("Accept")).IsVisible;
                if(notified)Save((FrameworkElement)popup.Content,"update-transfer-busy");
                popup.Close();
            });
            launch();watch.Abort();
            Assert(notified&&w.updateDialog==null&&!w.checking&&!w.quit,label);
        };
        job.Status=JobStatus.Running;
        blocked(()=>LocaleClick(w.Find<Button>("VersionButton")),"running transfer shows one short message instead of the updater");
        job.Status=JobStatus.Waiting;
        blocked(()=>w.ManualUpdate(true),"queued transfer blocks the manual check with the same notice");
        job.Status=JobStatus.Running;
        w.downloaded="test";
        blocked(w.SwitchVersion,"a transfer starting during download also prevents restart");
        Assert(w.downloaded=="test","a blocked restart preserves the verified download");
        w.downloaded=null;
        job.Status=JobStatus.Paused;
        opens(()=>w.ManualUpdate(true),"paused transfers allow a manual update");
        job.Status=JobStatus.Offline;
        opens(()=>w.ManualUpdate(true),"waiting for a phone is not an active file operation");
        job.Status=JobStatus.Done;
        m.Window.Close();w.managers.Remove(journal.Key);
    }
    static int UpdateTests(bool live){
        string folder=Path.Combine(dir,"update-test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);memoryPath=Path.Combine(folder,"profile.txt");
        if(live){
            var current=MirrorRelease.Latest(CancellationToken.None,UpdateHost.GitHub);
            Console.WriteLine("Published "+current.tag_name);
            Assert(current.CanDownload,"GitHub stable ZIP has SHA-256 metadata");
            string saved=current.Download(folder,CancellationToken.None,null);
            Assert(File.Exists(saved)&&Path.GetFileName(saved)==current.FileName,"real ZIP verified, versioned EXE extracted without execution");
            Console.WriteLine(saved);return 0;
        }
        Assert(MirrorRelease.Newer("v1.14.10","v1.14.9")&&!MirrorRelease.Newer("v1.13.8","v1.14.0")&&
            !MirrorRelease.Newer("v1.14.0","v1.14.0"),"numeric version ordering, no downgrades");
        Assert(MirrorRelease.Number("v1.14.1-beta.1")==null&&MirrorRelease.Number("v01.2.3")==null&&
            MirrorRelease.Number("v1.2.3/../")==null,"reject prerelease and path syntax");
        var w=new Wizard();
        Assert(w.updates.Enabled&&w.updates.Due,"defaults to automatic checks");
        w.updates.Day=UpdateOptions.Today;w.SaveUpdates();
        Assert(!UpdateOptions.Load(OptionsFile).Due,"check once per day");
        w.updates.Day="";w.SetAutomatic(false);
        Assert(!UpdateOptions.Load(OptionsFile).Due,"automatic check opt-out persists");
        w.SetAutomatic(true);
        string tag=SampleTag();
        ReleaseNotesTests(tag);
        InstallerTests(w,tag,folder);
        byte[] data={1,2,3};
        string hash=new string('B',64);
        Assert(SampleGitee(tag,hash).CanDownload&&!SampleGitee(tag,"").CanDownload&&!SampleGitee(tag,hash+"\n- ZIP "+hash).CanDownload,
            "require exactly one valid Gitee checksum");
        bool previewRejected=false;
        try{SampleGitee(tag,hash,true);}catch(InvalidDataException){previewRejected=true;}
        Assert(previewRejected,"reject Gitee preview");
        var ge=SampleGitee(tag,hash);
        var previous=SampleGitee(tag,hash,legacy:true);
        Assert(ge.CanDownload&&ge.Page==MirrorRelease.GiteeReleases+"tag/"+tag&&previous.CanDownload&&
            !SampleGitee(tag,"",legacy:true).CanDownload,"metadata-only releases and old Gitee releases require a checksum");
        Assert(!MirrorRelease.RedirectAllowed(new Uri("https://foruda.gitee.com/example"),UpdateHost.Gitee)&&
            !MirrorRelease.RedirectAllowed(new Uri("https://gitee.com/example"),UpdateHost.Gitee)&&
            !MirrorRelease.RedirectAllowed(new Uri("https://foruda.gitee.com/example"),UpdateHost.CNB)&&
            !MirrorRelease.RedirectAllowed(new Uri("https://foruda.gitee.com/example"),UpdateHost.GitHub)&&
            !MirrorRelease.RedirectAllowed(new Uri("https://foruda.gitee.com.example.org/"),UpdateHost.Gitee)&&
            !MirrorRelease.RedirectAllowed(new Uri("http://gitee.com/"),UpdateHost.Gitee)&&
            !MirrorRelease.RedirectAllowed(new Uri("https://gitee.com/"),UpdateHost.GitHub),"strict HTTPS redirect hosts");
        int calls=0;
        MirrorRelease.BeforeRequest=(mirror,asset)=>{calls++;throw new System.Net.WebException("offline");};
        try{MirrorRelease.Latest(CancellationToken.None);}catch(System.Net.WebException){}
        Assert(calls==2,"try each source just once");
        try{MirrorRelease.Latest(new CancellationToken(true));}catch(OperationCanceledException){}
        Assert(calls==2,"cancel does not switch source");
        foreach(var host in new[]{UpdateHost.GitHub,UpdateHost.Gitee}){
            calls=0;
            MirrorRelease.BeforeRequest=(mirror,asset)=>{
                if(mirror!=host)throw new Exception("Forced source must not fall back");
                calls++;throw new System.Net.WebException("offline");
            };
            try{MirrorRelease.Latest(CancellationToken.None,host);}catch(System.Net.WebException){}
            Assert(calls==1,"forced "+host+" check never fails over");
        }
        var tried=new System.Collections.Generic.List<UpdateHost>();
        MirrorRelease.BeforeRequest=(host,asset)=>{
            if(!asset)throw new Exception("download must not check for updates again");
            tried.Add(host);throw new System.Net.WebException("offline");
        };
        foreach(var offer in new[]{SampleRelease(tag,data),ge,previous,SetupRelease(tag,true,null,"- SETUP "+hash)}){
            bool denied=false;
            try{offer.Download(folder,CancellationToken.None,null,UpdateHost.Gitee);}catch(ArgumentOutOfRangeException){denied=true;}
            Assert(denied&&tried.Count==0&&offer.DownloadSource==null,"Gitee cannot be selected even by an old caller");
            denied=false;
            try{offer.AssetUrl(UpdateHost.Gitee);}catch(ArgumentOutOfRangeException){denied=true;}
            Assert(denied,"no Gitee download URL");
            foreach(var host in new[]{UpdateHost.GitHub,UpdateHost.CNB}){
                try{offer.Download(folder,CancellationToken.None,null,host);}catch(System.Net.WebException){}
                Assert(tried.SequenceEqual(new[]{host})&&offer.DownloadSource==host.ToString(),"forced "+host+" only, checked on "+offer.Source);
                tried.Clear();
            }
            try{offer.Download(folder,CancellationToken.None,null);}catch(System.Net.WebException){}
            Assert(tried.SequenceEqual(new[]{UpdateHost.CNB,UpdateHost.GitHub}),"automatic CNB then GitHub, checked on "+offer.Source);
            tried.Clear();
        }
        var trial=SampleRelease(tag,data);
        Assert(trial.AssetUrl(UpdateHost.CNB)=="https://cnb.cool/purplescorpion-2026/SuiShouMirror/-/releases/download/"+tag+"/SuiShouMirror-"+tag+"-win-x64.zip"&&
            SetupRelease(tag,false,"sha256:"+hash,"").AssetUrl(UpdateHost.CNB).EndsWith("-win-x64-setup.exe"),"CNB official release paths");
        Assert(MirrorRelease.RedirectAllowed(new Uri("https://asset.cnb.cool/a"),UpdateHost.CNB)&&
            !MirrorRelease.RedirectAllowed(new Uri("https://asset.cnb.cool.evil.example/a"),UpdateHost.CNB)&&
            !MirrorRelease.RedirectAllowed(new Uri("https://user@asset.cnb.cool/a"),UpdateHost.CNB)&&
            !MirrorRelease.RedirectAllowed(new Uri("https://asset.cnb.cool/a"),UpdateHost.GitHub),"strict CNB redirects");
        using(var cts=new CancellationTokenSource()){
            MirrorRelease.BeforeRequest=(host,asset)=>{tried.Add(host);cts.Cancel();throw new IOException();};
            try{trial.Download(folder,cts.Token,null);}catch(OperationCanceledException){}
            Assert(tried.Count==1,"cancelled CNB download never switches hosts");
        }
        MirrorRelease.BeforeRequest=null;
        w.ChooseCheck();UpdatePicture(w,"choose-check");
        w.checkHost=UpdateHost.GitHub;UpdatePicture(w,"check-github");
        w.pickingCheck=false;w.checkHost=UpdateHost.Auto;
        w.update=ge;UpdatePicture(w,"update-gitee");
        var geCard=w.UpdateCard();
        geCard.Measure(new Size(514,690));geCard.Arrange(new Rect(0,0,514,geCard.DesiredSize.Height));geCard.UpdateLayout();
        Assert(PanelButton(geCard,"Gitee")==null&&PanelButton(geCard,"GitHub")!=null&&PanelButton(geCard,"CNB")!=null
            &&PanelButton(geCard,"立即更新")!=null,"metadata-only Gitee offer has the two download options");
        bool rejected=false;
        try{SampleRelease(tag,data,true);}catch(InvalidDataException){rejected=true;}
        Assert(rejected,"draft rejected");
        Assert(!SampleRelease(tag,data,false,"").CanDownload&&!SampleRelease(tag,data,false,null,"https://example.invalid/").CanDownload,"reject invalid digest and off-repo URL");
        w.update=SampleRelease(tag,data);w.updates.Available=tag;w.ShowBadge();
        Assert(w.HasUpdate&&w.Find<TextBlock>("UpdateBadge").Visibility==Visibility.Visible,"update badge");
        w.updates.Skipped=tag;w.SaveUpdates();
        Assert(!w.HasUpdate&&new Wizard().updates.Skipped==tag,"skip version persists");
        w.updates.Available=SampleTag(2);Assert(w.HasUpdate,"skipped tag does not block next release");
        w.updates.Available=tag;w.updates.Skipped="";
        w.Lock(false);w.InitialPage();w.ShowBadge();w.Draw("update-home");
        UpdatePicture(w,"update-offer");
        w.downloadHost=UpdateHost.CNB;UpdatePicture(w,"download-cnb");
        w.downloadHost=UpdateHost.GitHub;UpdatePicture(w,"download-github");
        w.downloadHost=UpdateHost.Auto;
        w.downloadedPercent=52;w.transfer=new CancellationTokenSource();UpdatePicture(w,"update-progress");w.transfer.Dispose();w.transfer=null;
        w.downloaded=@"C:\Users\Public\Desktop\"+w.update.FileName;UpdatePicture(w,"update-ready");
        w.downloaded=null;
        rejected=false;
        try{w.update.Extract(new MemoryStream(new byte[]{4,5,6}),folder,CancellationToken.None);}catch(InvalidDataException){rejected=true;}
        Assert(rejected,"reject modified archive");
        using(var buffer=new MemoryStream()){
            using(var z=new ZipArchive(buffer,ZipArchiveMode.Create,true))
            using(var file=z.CreateEntry("便携版/"+w.update.FileName).Open())file.Write(data,0,data.Length);
            rejected=false;
            try{SampleRelease(tag,buffer.ToArray()).Extract(buffer,folder,CancellationToken.None);}
            catch(BadImageFormatException){rejected=true;}
            Assert(rejected&&!Directory.GetFiles(folder,"*.part").Any(),"reject non-assembly, remove temporary file");
        }
        var built=Path.Combine(dir,"verify","便携版","随手投屏 "+DisplayVersion+".exe");
        if(File.Exists(built)){
            using(var buffer=new MemoryStream()){
                using(var z=new ZipArchive(buffer,ZipArchiveMode.Create,true))
                using(var file=z.CreateEntry("便携版/"+Path.GetFileName(built)).Open())
                using(var input=File.OpenRead(built))input.CopyTo(file);
                var release=SampleRelease(DisplayVersion,buffer.ToArray());
                string existing=Path.Combine(folder,release.FileName);
                File.WriteAllText(existing,"existing file");
                string got=release.Extract(buffer,folder,CancellationToken.None);
                Assert(got!=existing&&File.ReadAllText(existing)=="existing file","preserve old file on name conflict");
                Assert(release.Extract(buffer,folder,CancellationToken.None)==got,"reuse only identical downloaded file");
                File.WriteAllText(got,"file changed");
                rejected=false;
                try{release.Launch(got,"v1.0.0");}catch(InvalidDataException){rejected=true;}
                Assert(rejected,"changed file blocked at launch");
                rejected=false;
                try{release.Extract(buffer,folder,new CancellationToken(true));}catch(OperationCanceledException){rejected=true;}
                Assert(rejected&&!Directory.GetFiles(folder,"*.part").Any(),"cancel leaves no temporary file");
            }
        }
        w.update=null;UpdatePicture(w,"update-current");
        w.MouseSettings();w.Draw("update-settings");w.CloseAdvanced();
        w.update=SampleRelease(tag,data);w.ShowBadge();
        w.win.WindowStartupLocation=WindowStartupLocation.Manual;w.win.Left=-12500;w.win.Top=-12500;w.win.ShowActivated=false;
        w.win.Show();Spin(100);
        w.win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
            var cached=w.update;
            w.ChangeLanguage("en");w.updateDialog.UpdateLayout();
            var labels=Visuals<TextBlock>(w.updateDialog).Select(t=>t.Text).ToArray();
            Assert(labels.Contains("Release notes")&&labels.Contains(cached.Summary)&&cached.Summary.Contains("Release notes now")&&
                !labels.Any(t=>t.Contains("更新说明")),"open update window renders English notes and header");
            UpdatePicture(w,"notes-en");
            w.ChangeLanguage("zh-CN");w.updateDialog.UpdateLayout();
            labels=Visuals<TextBlock>(w.updateDialog).Select(t=>t.Text).ToArray();
            Assert(ReferenceEquals(w.update,cached)&&labels.Contains("更新说明")&&labels.Contains(cached.Summary)&&
                !labels.Any(t=>t.Contains("Release notes")),"same open dialog renders Chinese notes without another query");
            UpdatePicture(w,"notes-zh");
            var content=(FrameworkElement)w.updateDialog.Content;
            var skip=PanelButton(content,"跳过此版本");
            Assert(skip!=null&&PanelButton(content,"立即更新")!=null,"custom update window and actions");
            Assert(PanelButton(content,"Gitee")==null&&PanelButton(content,"CNB")!=null&&PanelButton(content,"GitHub")!=null,
                "only CNB and GitHub are available for downloads");
            PanelButton(content,"CNB").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(w.downloadHost==UpdateHost.CNB&&w.checkHost==UpdateHost.Auto,"download choice independent of check choice");
            skip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        var version=w.Find<Button>("VersionButton");
        System.Windows.Input.FocusManager.SetFocusedElement(w.win,version);
        version.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        w.win.UpdateLayout();
        var focus=(Border)version.Template.FindName("KeyboardRing",version);
        Assert(version.FocusVisualStyle==null&&focus.BorderBrush==System.Windows.Media.Brushes.Transparent,"closing update leaves no pointer outline");
        Assert(w.updateDialog==null&&w.updates.Skipped==tag&&!w.HasUpdate,"version button opens dialog and skip clears badge");
        int checks=0;
        MirrorRelease.BeforeRequest=(mirror,asset)=>{
            if(mirror!=UpdateHost.Gitee||asset)throw new Exception("wrong manual request");
            Interlocked.Increment(ref checks);
            throw new System.Net.WebException("offline");
        };
        w.win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
            Func<string,Button> action=name=>PanelButton((FrameworkElement)w.updateDialog.Content,name);
            Assert(w.pickingCheck&&checks==0&&action("CNB")==null&&action("GitHub")!=null&&action("Gitee")!=null&&action("开始检查")!=null,"manual check waits for a selection");
            action("Gitee").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(w.checkHost==UpdateHost.Gitee&&checks==0,"selecting a repository sends no request");
            action("开始检查").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for(int i=0;i<70&&w.checking;i++)Spin(25);
            Assert(checks==1&&w.pickingCheck&&!w.checking&&w.updateError.Contains("Gitee"),"failure returns to repository selection");
            Assert(w.updates.Due,"manual selection does not consume daily automatic check");
            w.updateDialog.Close();
        });
        w.ManualUpdate(true);
        MirrorRelease.BeforeRequest=null;
        bool checkedFromHelp=false;
        Assert(w.win.FindName("Boss")==null&&w.win.FindName("CheckUpdatesButton")==null,"management moved off home toolbar");
        w.hotId=1; // Render a configured key without registering a global shortcut.

        string oldPath=memoryPath;
        memoryPath=@"D:\备份\随手投屏\last-phone.txt";
        Action onIdle=delegate{
            var help=w.win.OwnedWindows.OfType<Window>().Single();
            var topics=(StackPanel)help.FindName("Topics");
            Assert(topics.Children.Count==10&&help.WindowStyle==WindowStyle.None,"custom help window");
            var list=(ScrollViewer)help.FindName("TopicList");
            Assert(list.ScrollableHeight==0&&((TextBlock)help.FindName("HelpHotkey")).Text=="Alt+Q · F11","all help topics and current key visible");
            Assert(((Button)help.FindName("HelpFolder")).IsVisible&&((Button)help.FindName("HelpCleanup")).IsVisible,"configuration and cleanup shortcuts always available");
            var saveAdb=(Button)help.FindName("HelpAdb");
            bool openedExport=false;
            help.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                var popup=help.OwnedWindows.OfType<Window>().Single();
                openedExport=popup.Owner==help&&((Button)popup.FindName("SaveZip")).IsVisible&&
                    !((Grid)popup.FindName("Actions")).IsVisible;
                popup.Close();
            });
            saveAdb.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(openedExport&&help.IsVisible,"open offline ADB export and return to help");
            int index=0;
            foreach(Button item in topics.Children){
                item.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                help.UpdateLayout();
                var scroll=(ScrollViewer)help.FindName("TopicScroll");
                Assert(saveAdb.IsVisible==(index==0),"ADB export belongs to connection help only "+index);
                if(index==7)Assert(PanelButton(help,"更改位置")!=null,"configuration location editable in help");
                Save((FrameworkElement)help.Content,"help-"+index++);
                Assert(((TextBlock)help.FindName("TopicTitle")).Text==System.Windows.Automation.AutomationProperties.GetName(item)
                    &&scroll.ScrollableWidth==0&&scroll.ScrollableHeight==0,"help topic fits "+index+" overflow "+scroll.ScrollableHeight);
            }
            CheckNotices(help);
            bool cleanupVisible=false;
            help.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                var manager=help.OwnedWindows.OfType<Window>().Single();
                cleanupVisible=manager.Title.Contains("清理旧版")&&manager.Owner==help;
                manager.Close();
            });
            ((Button)help.FindName("HelpCleanup")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(cleanupVisible&&help.IsVisible,"cleanup opens over help and returns without closing it");
            help.Height=410;help.UpdateLayout();
            var bar=Elements<System.Windows.Controls.Primitives.ScrollBar>(list).Single(b=>b.IsVisible);
            Assert(list.ScrollableHeight>0&&bar.ActualWidth==12&&bar.Template.FindName("Grip",bar)!=null,"slim scroll thumb in compact windows, width "+bar.ActualWidth);
            Save((FrameworkElement)help.Content,"help-small");
            list.ScrollToBottom();help.UpdateLayout();
            Assert(list.VerticalOffset>0&&((Button)help.FindName("HelpUninstall")).IsVisible,"scroll topics independently of fixed actions");
            ((Button)help.FindName("HelpUpdate")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            w.win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                if(w.updateDialog!=null){checkedFromHelp=w.pickingCheck;w.updateDialog.Close();}
            });
        };
        w.win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,onIdle);
        w.Find<Button>("HomeHelp").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        memoryPath=oldPath;
        Assert(checkedFromHelp,"help goes directly to update source picker");
        w.hotId=0;
        foreach(string action in new[]{"HelpBoss","HelpUninstall"}){
            bool opened=false;
            w.win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                var help=w.win.OwnedWindows.OfType<Window>().Single();
                ((Button)help.FindName(action)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                w.win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,(Action)delegate{
                    var target=w.win.OwnedWindows.OfType<Window>().Single();
                    opened=action=="HelpBoss"?target.Title.Contains("快捷键设置")&&target.FindName("ImmersiveField")!=null&&target.FindName("DefaultKeys")!=null:
                        target.Title==L.T("Ui.Adb.Confirm")&&((TextBlock)target.FindName("Detail")).Text.Contains("adb.exe")&&
                        ((Button)target.FindName("Accept")).Content.ToString()==L.T("Ui.Adb.RemoveExit");
                    if(action=="HelpUninstall")Save((FrameworkElement)target.Content,"remove-adb-prompt");
                    target.Close();
                });
            });
            w.Help();
            Assert(opened&&!w.quit,"help opens "+action+" and closing it keeps application running");
        }
        HistoryUpdateTests(w,folder,tag);
        w.win.Close();
        w.pickingCheck=false;w.update=null;
        w.updateError="GitHub 和 Gitee 均未返回可用版本。请检查网络连接，稍后再试。";UpdatePicture(w,"update-error");
        return 0;
    }
}
