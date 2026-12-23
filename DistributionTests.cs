using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows.Controls;

internal partial class Wizard {
    static void ImportTestTools(){
        PlatformTools.Import(Path.Combine(dir,"scrcpy-win64-v5.1.zip"));
        Assert(PlatformTools.Ready,"verified offline ADB");
    }
    static int DistributionTests(bool online){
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
            }
            Assert(!PlatformTools.Ready,"clean machine needs Platform Tools");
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
                PlatformTools.Download(System.Threading.CancellationToken.None);
                Assert(PlatformTools.Ready,"Google HTTPS download and validation");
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
            Assert(File.Exists(Path.Combine(custom,"scrcpy.exe"))&&File.Exists(Path.Combine(custom,"scrcpy-smooth-15.exe")),"both clients in custom directory");
            foreach(bool modified in new[]{true,false}){
                var psi=Bridge.MirrorInfo(new Phone{Id="sample"},null,true,"test",modified,1);
                Assert(Path.GetDirectoryName(psi.FileName)==custom&&psi.WorkingDirectory==custom&&
                    psi.EnvironmentVariables["ADB"]==adb,"custom client and verified ADB remain separate");
            }
            Bridge.UseLocalLibraries=false;
            Bridge.PrepareFiles();
            Assert(Bridge.ClientBin==Bridge.Bin&&dlls.All(n=>File.ReadAllText(Path.Combine(custom,n))=="replacement"),"default mode ignores custom copies");
            Assert(PlatformTools.Ready,"ADB unaffected by custom libraries");
            return 0;
        }finally{
            Bridge.UseLocalLibraries=false;
            Bridge.Bin=saved;
            Directory.Delete(root,true);
        }
    }
}
