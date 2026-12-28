using System;
using System.IO;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.IO.Compression;
using System.Linq;
using System.Windows.Controls;

internal partial class Wizard {
    static void ImportTestTools(){
        PlatformTools.Import(Path.Combine(dir,"scrcpy-win64-v5.1.zip"));
        Assert(PlatformTools.Ready,"verified offline ADB");
    }
    const string AdbChina="https://googledownloads.cn/android/repository/platform-tools_r37.0.4-win.zip";
    const string AdbGlobal="https://dl.google.com/android/repository/platform-tools_r37.0.4-win.zip";
    static string FetchOffline(string folder,CancellationToken cancel){
        return PlatformTools.Export(folder,cancel,PlatformTools.Fetch(cancel,null,AdbSource.Auto));
    }
    static void TestAdbSources(string root,byte[] archive){
        var calls=new List<string>();
        var folder=Path.Combine(root,"sources");
        Directory.CreateDirectory(folder);
        try{
            foreach(var failure in new Exception[]{null,new WebException("DNS"),new TimeoutException(),new IOException("interrupted"),new InvalidDataException("invalid response")}){
                calls.Clear();
                PlatformTools.TestDownload=(url,token,report)=>{
                    calls.Add(url);
                    if(calls.Count==1&&failure!=null)throw failure;
                    return archive;
                };
                var file=FetchOffline(folder,CancellationToken.None);
                var expected=failure==null?new[]{AdbChina}:new[]{AdbChina,AdbGlobal};
                Assert(calls.SequenceEqual(expected)&&File.ReadAllBytes(file).SequenceEqual(archive)&&!PlatformTools.Ready,
                    failure==null?"China source succeeds without contacting global":"global retry after "+failure.GetType().Name);
                File.Delete(file);
            }
            calls.Clear();
            using(var stop=new CancellationTokenSource()){
                PlatformTools.TestDownload=(url,token,report)=>{
                    calls.Add(url);stop.Cancel();
                    throw new WebException("aborted",WebExceptionStatus.RequestCanceled);
                };
                try{FetchOffline(folder,stop.Token);throw new Exception("ignored cancellation");}
                catch(OperationCanceledException){}
                Assert(calls.SequenceEqual(new[]{AdbChina})&&Directory.GetFiles(folder).Length==0,"cancelled request does not fall back or write a ZIP");
            }
            calls.Clear();
            PlatformTools.TestDownload=(url,token,report)=>{calls.Add(url);return archive;};
            try{FetchOffline(Path.Combine(folder,"missing"),CancellationToken.None);throw new Exception("unexpected save");}
            catch(DirectoryNotFoundException){}
            Assert(calls.SequenceEqual(new[]{AdbChina}),"local file error does not trigger another download");
        }finally{PlatformTools.TestDownload=null;}
    }
    static void TestAcquireDialog(string root,bool online){
        var real=Path.Combine(dir,PlatformTools.ArchiveName);
        if(!File.Exists(real)){
            if(!online)throw new FileNotFoundException("Place the original Windows Platform Tools ZIP next to Check.exe or run distribution live first.",real);
            FetchOffline(dir,CancellationToken.None);
        }
        var archive=File.ReadAllBytes(real);
        TestAdbSources(root,archive);
        var cancel=System.Threading.CancellationToken.None;
        int hits=0;
        try{
            PlatformTools.TestDownload=(url,token,report)=>{hits++;return archive;};
            var prompt=new ToolsDialog(false);
            Offscreen(prompt.View);
            Assert(!PlatformTools.Ready&&hits==0&&prompt.Get<System.Windows.Controls.Button>("Fetch").IsVisible&&
                prompt.Get<System.Windows.Controls.Button>("Import").IsVisible,"portable asks before network on first use");
            string bad=Path.Combine(root,"fake.zip");
            File.WriteAllText(bad,"not an archive");
            prompt.Acquire(bad,null);
            for(int i=0;i<250&&prompt.Busy;i++)Spin(20);
            Assert(!PlatformTools.Ready&&hits==0&&prompt.Get<TextBlock>("Status").Text==L.T("Ui.Tools.BadZip"),"reject damaged offline ZIP without network");
            prompt.Acquire(real,null);
            for(int i=0;i<250&&prompt.Busy;i++)Spin(20);
            Assert(PlatformTools.Ready&&hits==0&&!prompt.View.IsVisible,"import succeeds and closes startup prompt");
            Assert(ToolsDialog.EnsurePortable()&&hits==0,"cached tools bypass portable prompt and download");
            File.Delete(Path.Combine(Bridge.Bin,"adb.exe"));
            PlatformTools.TestDownload=(url,token,report)=>{hits++;return new byte[]{1,2};};
            var retry=new ToolsDialog(false);Offscreen(retry.View);
            LocaleClick(retry.Get<Button>("Fetch"));
            for(int i=0;i<250&&retry.Busy;i++)Spin(20);
            Assert(hits==2&&!PlatformTools.Ready&&retry.View.IsVisible&&retry.Get<Button>("Import").IsEnabled&&
                retry.Get<TextBlock>("Status").Text==L.T("Ui.Tools.DownloadError"),"two invalid downloads keep offline import available");
            var urls=new List<string>();
            using(var resume=new ManualResetEventSlim()){
                PlatformTools.TestDownload=(url,token,report)=>{
                    urls.Add(url);
                    if(url==AdbChina){report(83);return new byte[]{0};}
                    resume.Wait(5000,token);
                    return archive;
                };
                LocaleClick(retry.Get<Button>("Fetch"));
                for(int i=0;i<150&&retry.Busy&&retry.Get<TextBlock>("Status").Text!=L.T("Ui.Tools.Fallback");i++)Spin(20);
                bool switched=retry.Get<TextBlock>("Status").Text==L.T("Ui.Tools.Fallback")&&
                    retry.Get<ProgressBar>("Progress").IsIndeterminate&&retry.Get<ProgressBar>("Progress").Value==0;
                resume.Set();
                for(int i=0;i<250&&retry.Busy;i++)Spin(20);
                Assert(switched&&urls.SequenceEqual(new[]{AdbChina,AdbGlobal})&&PlatformTools.Ready&&!retry.View.IsVisible,
                    "portable restarts at China, discards a bad ZIP, resets progress and uses global");
            }
            File.Delete(Path.Combine(Bridge.Bin,"adb.exe"));
            string dest=Path.Combine(root,"offline");
            Directory.CreateDirectory(dest);
            urls.Clear();
            PlatformTools.TestDownload=(url,token,report)=>{
                urls.Add(url);
                return online?PlatformTools.ReadGoogle(url,token,report):archive;
            };
            var save=new ToolsDialog(true);Offscreen(save.View);
            save.Acquire(null,dest);
            for(int i=0;i<6000&&save.Busy;i++)Spin(20);
            string zip=Path.Combine(dest,PlatformTools.ArchiveName);
            Assert(!save.Busy&&File.Exists(zip)&&File.ReadAllBytes(zip).SequenceEqual(archive)&&!PlatformTools.Ready,
                "save official ZIP intact without installing");
            Assert(urls.SequenceEqual(new[]{AdbChina})||urls.SequenceEqual(new[]{AdbChina,AdbGlobal}),
                "offline export uses China first, completed via "+new Uri(urls.Last()).Host);
            save.View.Close();
            PlatformTools.TestDownload=(url,token,report)=>archive;
            File.WriteAllText(zip,"unrelated");
            try{FetchOffline(dest,cancel);throw new Exception("overwrote file");}catch(IOException){}
            Assert(File.ReadAllText(zip)=="unrelated","offline export preserves a different file");
            var cts=new System.Threading.CancellationTokenSource();
            cts.Cancel();
            try{FetchOffline(dest,cts.Token);throw new Exception("ignored cancellation");}catch(OperationCanceledException){}
            Assert(Directory.GetFiles(dest).Length==1,"cancelled export leaves no temporary files");
            cts.Dispose();
        }finally{PlatformTools.TestDownload=null;}
    }
    static int DistributionTests(bool online){
        System.Windows.Application.Current.ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        string root=Path.Combine(dir,"distribution-"+Guid.NewGuid().ToString("N"));
        var saved=Bridge.Bin;
        Bridge.Bin=Path.Combine(root,"scrcpy-5.1-x64");
        Directory.CreateDirectory(root);
        try{
            using(var data=Bridge.Resource("scrcpy.zip"))
            using(var zip=new ZipArchive(data,ZipArchiveMode.Read)){
                Assert(zip.Entries.Count==11&&!zip.Entries.Any(x=>x.Name.StartsWith("adb",StringComparison.OrdinalIgnoreCase)),
                       "filtered mirror runtime omits Platform Tools");
                using(var source=ZipFile.OpenRead(Path.Combine(dir,"scrcpy-win64-v5.1.zip"))){
                    foreach(var item in zip.Entries){
                        var original=source.GetEntry("scrcpy-win64-v5.1/"+item.FullName);
                        using(var upstream=original.Open())
                        using(var runtime=item.Open())
                            Assert(Bridge.Hash(runtime)==Bridge.Hash(upstream),"unmodified upstream "+item.FullName);
                    }
                }
            }
            Assert(!PlatformTools.Ready,"clean machine needs Platform Tools");
            TestAcquireDialog(root,online);
            var page=new Wizard();
            page.Init();
            for(int i=0;i<250&&page.busy;i++)Spin(20);
            Assert(page.needsTools&&!page.started&&!page.busy&&!PlatformTools.Ready,"first run waits for a user choice without starting ADB");
            var bogus=Path.Combine(root,"bad.zip");
            File.WriteAllText(bogus,"invalid payload");
            try{PlatformTools.Import(bogus);throw new Exception("bad tools accepted");}catch(InvalidDataException){}
            page.AcquireTools(bogus);
            for(int i=0;i<250&&page.busy;i++)Spin(20);
            Assert(page.needsTools&&!page.busy&&page.Find<TextBlock>("Message").Text==L.T("Ui.Tools.BadZip")&&!PlatformTools.Ready,
                "invalid offline import can be retried without installing any files");
            page.win.Close();
            ImportTestTools();
            string adb=Path.Combine(Bridge.Bin,"adb.exe");
            var timestamp=File.GetLastWriteTimeUtc(adb);
            PlatformTools.Import(Path.Combine(dir,"scrcpy-win64-v5.1.zip"));
            Assert(timestamp==File.GetLastWriteTimeUtc(adb),"reuse matching ADB without rewriting");
            File.WriteAllText(adb,"corrupt");
            Assert(!PlatformTools.Ready,"damaged ADB rejected");
            ImportTestTools();
            if(online){
                File.Delete(adb);
                PlatformTools.TestDownload=(url,token,report)=>{
                    if(url==AdbChina)throw new WebException("simulated outage");
                    return PlatformTools.ReadGoogle(url,token,report);
                };
                try{PlatformTools.Install(PlatformTools.Fetch(CancellationToken.None,null,AdbSource.Auto));}
                finally{PlatformTools.TestDownload=null;}
                Assert(PlatformTools.Ready,"real global HTTPS download and validation after simulated China outage");
            }
            string official=Path.Combine(dir,"platform-tools_r37.0.4-win.zip");
            if(File.Exists(official)){
                File.Delete(adb);
                PlatformTools.Import(official);
                Assert(PlatformTools.Ready,"official Google ZIP");
            }
            var dlls=new[]{"libusb-1.0.dll","avutil-61.dll","avcodec-63.dll","avformat-63.dll","swresample-7.dll"};
            Bridge.PrepareFiles();
            Assert(Bridge.ClientBin==Bridge.Bin,"default runtime");
            string replace=Path.Combine(Bridge.Bin,dlls[0]);
            File.WriteAllText(replace,"corrupt");
            Bridge.PrepareFiles();
            Assert(new FileInfo(replace).Length>100000,"stock runtime repairs damaged library");
            Bridge.UseLocalLibraries=true;
            Bridge.PrepareFiles();
            string custom=Bridge.ClientBin;
            Assert(custom!=Bridge.Bin,"opt-in mode has a separate directory");
            foreach(var file in dlls)File.WriteAllText(Path.Combine(custom,file),"replacement");
            File.WriteAllText(Path.Combine(custom,"SDL3.dll"),"corrupt");
            Bridge.PrepareFiles();
            Assert(dlls.All(n=>File.ReadAllText(Path.Combine(custom,n))=="replacement"),"five user-supplied libraries survive preparation");
            Assert(new FileInfo(Path.Combine(custom,"SDL3.dll")).Length>100000,"other runtime files remain verified");
            Assert(File.Exists(Path.Combine(custom,"scrcpy.exe"))&&!Directory.EnumerateFiles(custom,"scrcpy-smooth*").Any(),"official client only in optional DLL directory");
            foreach(bool useVirtual in new[]{true,false}){
                var psi=Bridge.MirrorInfo(new Phone{Id="sample"},null,true,"test",useVirtual,1);
                Assert(psi.FileName==Path.Combine(custom,"scrcpy.exe")&&psi.WorkingDirectory==custom&&
                    psi.EnvironmentVariables["ADB"]==adb,"runtime with user libraries and verified ADB remain separate");
            }
            Bridge.UseLocalLibraries=false;
            Bridge.PrepareFiles();
            Assert(Bridge.ClientBin==Bridge.Bin&&dlls.All(n=>File.ReadAllText(Path.Combine(custom,n))=="replacement"),"default mode ignores custom copies");
            Assert(PlatformTools.Ready,"ADB unaffected by custom libraries");
            return 0;
        }finally{
            Bridge.UseLocalLibraries=false;
            PlatformTools.TestDownload=null;
            Bridge.Bin=saved;
            Directory.Delete(root,true);
        }
    }
}
