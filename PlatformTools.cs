using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

// These three files are acquired by the user, never from the embedded payload.
// Match the whole original download AND every permitted member before installing.
internal static class PlatformTools {
    const string Google="https://dl.google.com/android/repository/platform-tools_r37.0.4-win.zip";
    const string GoogleHash="03970b47fa3fa4115287c1ed1a47226bbee4d7af467abf42b31ddcdbac02722a";
    const string UpstreamHash="c605b06a5875f54dcceecc499dcee0eca0e3102ecfacf738660c12dbcbdc78d4";
    const int MaxBytes=16*1024*1024;
    sealed class Part {
        internal readonly string Name,Digest;
        internal readonly int Bytes;
        internal Part(string name,int bytes,string digest){Name=name;Bytes=bytes;Digest=digest;}
        internal bool Matches(string path){
            var f=new FileInfo(path);
            return f.Exists && f.Length==Bytes && (f.Attributes&FileAttributes.ReparsePoint)==0 && Bridge.Valid(path,Digest);
        }
    }
    static readonly Part[] Parts={
        new Part("AdbWinApi.dll",108184,"440711d973a1bec0aa50ba6cc9092c6b20fcc9cabbd96774630ef1eaa3f93e9f"),
        new Part("AdbWinUsbApi.dll",73368,"fbdd4b8e9646df7c8bfbefae742727feb0ec23a364c33885de62dab86af902a5"),
        new Part("adb.exe",8680600,"850de62ff164027a78f23f4ff3e38b1c0b697d84b3271e72f27c345aac02bb5a")
    };
    internal static bool OwnedFile(string path){
        foreach(var part in Parts)if(String.Equals(part.Name,Path.GetFileName(path),StringComparison.OrdinalIgnoreCase))return part.Matches(path);
        return false;
    }
    internal static bool Ready {
        get{
            foreach(var part in Parts)if(!part.Matches(Path.Combine(Bridge.Bin,part.Name)))return false;
            return true;
        }
    }
    internal static void Import(string file){
        using(var input=File.OpenRead(file))Install(input);
    }
    internal static void Download(CancellationToken cancel){
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var request=(HttpWebRequest)WebRequest.Create(Google);
        request.Timeout=25000;request.ReadWriteTimeout=20000;
        request.AllowAutoRedirect=false;
        using(cancel.Register(request.Abort))
        using(var response=(HttpWebResponse)request.GetResponse()){
            if(response.StatusCode!=HttpStatusCode.OK||response.ContentLength>MaxBytes)
                throw new IOException(L.T("Ui.Tools.DownloadError"));
            using(var input=response.GetResponseStream())
            using(var data=new MemoryStream()){
                var buffer=new byte[65536];int count;
                while((count=input.Read(buffer,0,buffer.Length))>0){
                    if(data.Length+count>MaxBytes)throw new InvalidDataException(L.T("Ui.Tools.BadZip"));
                    data.Write(buffer,0,count);
                }
                cancel.ThrowIfCancellationRequested();
                data.Position=0;Install(data);
            }
        }
    }
    static void Install(Stream data){
        if(data.Length>MaxBytes)throw new InvalidDataException(L.T("Ui.Tools.BadZip"));
        string digest=Bridge.Hash(data);
        string prefix=digest==GoogleHash?"platform-tools/":digest==UpstreamHash?"scrcpy-win64-v5.1/":null;
        if(prefix==null)throw new InvalidDataException(L.T("Ui.Tools.BadZip"));
        data.Position=0;
        string folder=Bridge.Bin;
        Directory.CreateDirectory(folder);
        if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)throw new IOException(L.T("Ui.Tools.FolderError"));
        string stage=Path.Combine(folder,"adb-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try{
            using(var zip=new ZipArchive(data,ZipArchiveMode.Read,true)){
                foreach(var part in Parts){
                    var item=zip.GetEntry(prefix+part.Name);
                    if(item==null||item.Length!=part.Bytes)throw new InvalidDataException(L.T("Ui.Tools.BadZip"));
                    string tmp=Path.Combine(stage,part.Name);
                    item.ExtractToFile(tmp);
                    if(!part.Matches(tmp))throw new InvalidDataException(L.T("Ui.Tools.BadZip"));
                }
            }
            foreach(var part in Parts){
                string path=Path.Combine(folder,part.Name),tmp=Path.Combine(stage,part.Name);
                if(part.Matches(path))continue;
                if(File.Exists(path)){
                    if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException(L.T("Ui.Tools.FolderError"));
                    File.Replace(tmp,path,null);
                }else File.Move(tmp,path);
            }
        }finally{
            foreach(var part in Parts)File.Delete(Path.Combine(stage,part.Name));
            Directory.Delete(stage,false);
        }
    }
}

internal partial class Wizard {
    bool needsTools;
    void ShowTools(){
        needsTools=true;startError=null;
        Layout(0,L.T("Ui.Tools.Title"),L.T("Ui.Tools.Intro"));
        Find<TextBlock>("Kicker").Text=L.T("Ui.Tools.Kicker");
        Find<StackPanel>("Steps").Children.Clear();
        Find<Button>("ReturnHome").Visibility=Visibility.Hidden;
        Find<TextBlock>("Connection").Text=L.T("Ui.Tools.Pending");
        Item("A",L.T("Ui.Tools.Online"),L.T("Ui.Tools.OnlineDetail"));
        Item("B",L.T("Ui.Tools.Offline"),L.T("Ui.Tools.OfflineDetail"));
        var link=Btn(L.T("Ui.Tools.Terms"),delegate{
            try{openRepository("https://developer.android.com/studio/terms");}
            catch{Note(L.T("Ui.Tools.OpenFailed"));}
        });
        link.HorizontalAlignment=HorizontalAlignment.Left;
        link.Background=System.Windows.Media.Brushes.Transparent;
        body.Children.Add(link);
        Bar(null,null,L.T("Ui.Tools.Download"),delegate{AcquireTools(null);},
            L.T("Ui.Tools.Import"),delegate{
                var picker=new Microsoft.Win32.OpenFileDialog{Filter="ZIP (*.zip)|*.zip",CheckFileExists=true};
                if(picker.ShowDialog(win)==true)AcquireTools(picker.FileName);
            });
        ((Button)right.Children[right.Children.Count-1]).IsDefault=false;
    }
    async void AcquireTools(string archive){
        if(!needsTools||busy||closed||quit)return;
        Lock(true);
        Note(archive==null?L.T("Ui.Tools.Working"):L.T("Ui.Tools.Checking"),false);
        try{
            var cancel=updateLife.Token;
            await Task.Run(delegate{
                if(archive==null)PlatformTools.Download(cancel);else PlatformTools.Import(archive);
            });
        }catch(InvalidDataException){Note(L.T("Ui.Tools.BadZip"));return;}
        catch(WebException){Note(L.T("Ui.Tools.DownloadError"));return;}
        catch(Exception){Note(L.T("Ui.Tools.FolderError"));return;}
        finally{Lock(false);}
        if(closed||quit)return;
        needsTools=false;Note(L.T("Ui.Tools.Checking"),false);
        Init();
    }
}
