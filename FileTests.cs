using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Media;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

internal partial class Wizard {
    sealed class TestCopy {
        readonly FileTransfer transfer;
        readonly CancellationToken token;
        readonly Action<TransferJob> tick;
        internal TestCopy(FileStore from,FileStore to,CancellationToken token,Action<TransferJob> tick){
            transfer=new FileTransfer(from,to,token,new string[0]);this.tick=tick;this.token=token;
        }
        internal void Copy(System.Collections.Generic.List<FileItem> items,string path,Conflict conflict){
            foreach(var job in transfer.Plan(items,path,conflict)){
                if(job.Failed)throw new IOException(job.Error);
                if(job.Pending)job.Run(token,()=>tick(job));
            }
        }
    }
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern uint DragQueryFile(IntPtr handle,uint index,StringBuilder file,uint length);
    static void FileDragTest(string pc){
        var files=Directory.GetFileSystemEntries(pc);
        int calls=0;
        var source=new FileDrag(()=>{calls++;return files;});
        var ptr=Marshal.GetComInterfaceForObject(source,typeof(IFileDropSource));
        Marshal.Release(ptr);
        var fmt=new FORMATETC{cfFormat=15,tymed=TYMED.TYMED_HGLOBAL,dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1};
        var formats=new FORMATETC[1];
        var list=source.EnumFormatEtc(DATADIR.DATADIR_GET);
        Assert(list.Next(1,formats,new int[1])==0&&formats[0].cfFormat==15&&source.QueryGetData(ref fmt)==0&&calls==0,"OLE delayed FileDrop");
        for(int i=0;i<2;i++){
            STGMEDIUM medium;
            source.GetData(ref fmt,out medium);
            try{
                var name=new StringBuilder(512);
                Assert(DragQueryFile(medium.unionmember,0xffffffff,null,0)==files.Length&&
                    DragQueryFile(medium.unionmember,(uint)i,name,512)>0&&name.ToString()==files[i]&&calls==1,
                    "Explorer HDROP Unicode path "+i);
            }finally{ReleaseStgMedium(ref medium);}
        }
    }
    // A loopback-only fake of this app's dedicated ADB server. Run the real
    // shell commands against the sandbox directory, never a connected phone.
    static void MockShell(TcpClient client,string shell,string mount){
        using(client)
        using(var wire=client.GetStream()){
            var reader=new BinaryReader(wire);
            var writer=new BinaryWriter(wire);
            Func<string> request=()=>{
                int length=Convert.ToInt32(Encoding.ASCII.GetString(reader.ReadBytes(4)),16);
                string name=Encoding.UTF8.GetString(reader.ReadBytes(length));
                writer.Write(Encoding.ASCII.GetBytes("OKAY"));return name;
            };
            if(request()!="host:transport-id:8")throw new IOException("wrong phone");
            string cmd=request(),prefix="shell,v2,raw:";
            if(!cmd.StartsWith(prefix))throw new IOException(cmd);
            cmd=cmd.Substring(prefix.Length).Replace("/sdcard",mount);
            string arg="\""+Regex.Replace(cmd,@"(\\*)""",m=>new string('\\',m.Groups[1].Length*2+1)+"\"")+"\"";
            using(var p=Process.Start(new ProcessStartInfo(shell,"--noprofile --norc -c "+arg){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true,RedirectStandardInput=true})){
                var err=p.StandardError.ReadToEndAsync();
                while(true){
                    var type=reader.ReadByte();var len=reader.ReadInt32();
                    if(type==4)break;
                    if(type!=0||len>32768)throw new IOException("bad input frame");
                    p.StandardInput.BaseStream.Write(reader.ReadBytes(len),0,len);
                }
                p.StandardInput.Close();
                byte[] data=new byte[13017];int n;
                while((n=p.StandardOutput.BaseStream.Read(data,0,data.Length))!=0){
                    writer.Write((byte)1);writer.Write(n);writer.Write(data,0,n);
                }
                p.WaitForExit();
                var error=Encoding.UTF8.GetBytes(err.Result);
                if(error.Length>0){writer.Write((byte)2);writer.Write(error.Length);writer.Write(error);}
                writer.Write((byte)3);writer.Write(1);writer.Write((byte)p.ExitCode);
            }
        }
    }
    static void TestPhoneFiles(string pc,string root){
        var transport=new PhoneFiles(new Phone{Id="192.168.1.16:35001",Transport="8"});
        var listing=transport.Parse("/sdcard","./a b\0./c\0./ignored\0\041ff 4096 1\n81a4 4500000000 12\na1ff 0 2\n\0");
        Assert(listing.Count==2&&listing[0].Folder&&listing[1].Size==4500000000L,"stat batches, symlinks and large files");
        try{PhoneFiles.Quote("/sdcard/../system");throw new Exception("parent traversed");}catch(IOException){}
        var shell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Git","bin","bash.exe");
        if(!File.Exists(shell)){Console.WriteLine("SKIP Git Bash shell test");return;}
        var path=Directory.CreateDirectory(Path.Combine(root,"sandbox")).FullName;
        string mount="/"+char.ToLowerInvariant(path[0])+path.Substring(2).Replace('\\','/');
        var server=new TcpListener(IPAddress.Loopback,0);server.Start();
        transport.TestPort=((IPEndPoint)server.LocalEndpoint).Port;
        var service=Task.Run(()=>{
            try{while(true)MockShell(server.AcceptTcpClient(),shell,mount);}
            catch(SocketException){if(server.Server!=null&&server.Server.IsBound)throw;}
            catch(InvalidOperationException){if(server.Server!=null&&server.Server.IsBound)throw;}
        });
        try{
        var token=CancellationToken.None;
        var local=new LocalFiles();
        var output=Directory.CreateDirectory(Path.Combine(root,"export")).FullName;
        var items=local.List(pc,token);
        new TestCopy(local,transport,token,s=>{}).Copy(items,PhoneFiles.Root,Conflict.Keep);
        var back=transport.List(PhoneFiles.Root,token);
        new TestCopy(transport,local,token,s=>{}).Copy(back,output,Conflict.Keep);
        var photo=Path.Combine(items.First(f=>f.Folder).Name,"照片.jpg");
        Assert(File.ReadAllBytes(Path.Combine(output,photo)).SequenceEqual(File.ReadAllBytes(Path.Combine(pc,photo))),"shell binary round trip and quoted directories");
        string file=back.First(f=>!f.Folder).Path;
        transport.Move(file,"/sdcard/改名",false,false,token);
        transport.Delete("/sdcard/改名",false,token);
        Assert(transport.List(PhoneFiles.Root,token).Count==1,"shell create rename delete");
        try{transport.List("/sdcard/missing",token);throw new Exception("shell error ignored");}
        catch(IOException ex){Assert(ex.Message.Contains("missing"),"ADB stderr and nonzero exit");}
        }finally{server.Stop();service.GetAwaiter().GetResult();}
        var offline=new TcpListener(IPAddress.Loopback,0);offline.Start();
        try{
            var timeout=new CancellationTokenSource(500);
            var disconnected=Task.Run(()=>offline.AcceptTcpClient().Close());
            try{
                FileChannel.Run(((IPEndPoint)offline.LocalEndpoint).Port,"host:transport-id:8","ls",timeout.Token,null,null);
                throw new Exception("disconnect ignored");
            }catch(IOException){Assert(true,"ADB disconnect fails transfer");}
            disconnected.Wait();
        }finally{offline.Stop();}
    }
    static void DropTest(ListBox list,System.Windows.IDataObject data){
        var args=(DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),
            System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance,null,
            new object[]{data,DragDropKeyStates.None,DragDropEffects.Copy,list,new Point(10,10)},null);
        args.RoutedEvent=DragDrop.DropEvent;
        list.RaiseEvent(args);
        Assert(args.Handled&&args.Effects==DragDropEffects.Copy,"WPF accepts copy drop");
        Spin(400);
    }
    static void FileSample(FileManager manager){
        var date=new DateTime(2026,12,18,14,25,0);
        Func<string,long,FileItem> demo=(name,size)=>new FileItem{Name=name,Folder=size<0,Size=size,Modified=date=date.AddMinutes(-37)};
        manager.PC.Get<TextBox>("Address").Text=@"C:\Users\Public\Downloads";
        manager.Mobile.Get<TextBox>("Address").Text="/sdcard";
        manager.PC.Entries.ItemsSource=new[]{demo("旅行照片",-1),demo("阅读资料",-1),demo("周末骑行.mp4",103243823),
            demo("城市地图.pdf",6827119),demo("随手投屏-原神.json",5360),demo("风景.jpg",3524843)};
        manager.Mobile.Entries.ItemsSource=new[]{demo("DCIM",-1),demo("Documents",-1),demo("Download",-1),demo("Movies",-1),
            demo("Music",-1),demo("Pictures",-1),demo("录音",-1)};
        manager.PC.Entries.SelectedIndex=0;
        manager.PC.Entries.SelectedItems.Add(manager.PC.Entries.Items[2]);
        if(((Border)manager.Window.FindName("QueueView")).IsVisible)
            ((Button)manager.Window.FindName("BackFiles")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        manager.Mobile.Entries.ScrollIntoView(manager.Mobile.Entries.Items[0]);
        Spin(80);Save((FrameworkElement)manager.Window.Content,"files");
    }
    static void FileWindowTest(string pc,string phone){
        var manager=new FileManager("Xiaomi 14 Pro   ·   192.168.1.16",pc,new LocalFiles(),phone);
        var view=manager.Window;
        view.ShowActivated=false;view.WindowStartupLocation=WindowStartupLocation.Manual;view.Left=-9000;view.Top=-9000;
        view.Show();Spin(450);
        Assert(manager.PC.Ready&&manager.Mobile.Ready,"both views loaded");
        manager.PC.Entries.SelectAll();
        Spin(50);
        manager.PC.Button("Send").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Spin(450);
        Assert(File.Exists(Path.Combine(phone,"空文件 (3).txt")),"send button copies selection");
        ((Button)view.FindName("BackFiles")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        manager.Mobile.Entries.SelectedIndex=0;
        manager.Mobile.Button("Rename").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var input=(TextBox)view.FindName("Input");input.Text="重命名测试";
        ((Button)view.FindName("Accept")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Spin(300);
        Assert(Directory.Exists(Path.Combine(phone,"重命名测试")),"rename selected folder");
        string external=Directory.CreateDirectory(Path.Combine(pc,"拖入")).FullName;
        File.WriteAllText(Path.Combine(external,"文档.txt"),"双向");
        DropTest(manager.Mobile.Entries,new DataObject(DataFormats.FileDrop,new[]{external}));
        Assert(File.ReadAllText(Path.Combine(phone,"拖入","文档.txt"))=="双向","Explorer FileDrop into phone pane");
        var item=manager.Mobile.Entries.Items.Cast<FileItem>().First(f=>f.Name=="重命名测试");
        manager.Mobile.Entries.SelectedItem=item;
        var selection=manager.Mobile.Selection;
        var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
        typeof(FileManager).GetField("dragging",flags).SetValue(manager,manager.Mobile);
        typeof(FileManager).GetField("dragged",flags).SetValue(manager,selection);
        DropTest(manager.PC.Entries,new DataObject());
        typeof(FileManager).GetField("dragging",flags).SetValue(manager,null);
        Assert(File.Exists(Path.Combine(pc,item.Name,"照片.jpg")),"internal phone drop into PC pane");
        var exported=manager.Export(selection);
        Assert(exported.Length==1&&File.Exists(Path.Combine(exported[0],"照片.jpg")),"Explorer staging preserves nested files");
        FileSample(manager);
        view.Close();
    }
    sealed class HeldFiles:LocalFiles {
        public readonly ManualResetEventSlim Gate=new ManualResetEventSlim();
        public int Count;
        public override void Write(string path,long size,Action<Stream> produce,CancellationToken token){
            Interlocked.Increment(ref Count);
            try{Gate.Wait(token);base.Write(path,size,produce,token);}
            finally{Interlocked.Decrement(ref Count);}
        }
    }
    static void WaitFiles(Func<bool> check,string title){
        for(int i=0;i<160&&!check();i++)Spin(30);
        Assert(check(),title);
    }
    static void FileHistory(FileManager m,FileManager.Pane p){
        var scroll=FileManager.Pane.Scroller(p.Entries);
        scroll.ScrollToVerticalOffset(38);Spin(80);
        p.Entries.SelectedIndex=40;Spin(80);
        string root=p.Folder,into=p.Selection[0].Path;
        int at=(int)scroll.VerticalOffset;
        Assert(at>30&&at<44,"navigation midway");
        m.Enter(p);WaitFiles(()=>p.Folder==into&&!p.Loading,"enter folder");
        Directory.CreateDirectory(Path.Combine(root,"000"));
        p.Button("Up").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitFiles(()=>p.Folder==root&&!p.Loading,"go up");Spin(140);
        Console.WriteLine("Before="+at+" after="+scroll.VerticalOffset+" selected="+p.Entries.SelectedIndex);
        Assert(p.Selection.Count==1&&p.Selection[0].Path==into&&scroll.VerticalOffset==at+1,"restore anchor and selection after directory change");
        p.Button("Refresh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Spin(160);
        Assert(p.Selection.Count==1&&p.Selection[0].Path==into&&scroll.VerticalOffset==at+1,"refresh keeps position");
    }
    static void QueueTests(string path){
        string pc=Directory.CreateDirectory(Path.Combine(path,"QueuePC")).FullName;
        string phone=Directory.CreateDirectory(Path.Combine(path,"QueuePhone")).FullName;
        foreach(var root in new[]{pc,phone})for(int i=1;i<=85;i++)Directory.CreateDirectory(Path.Combine(root,"目录"+i.ToString("D2")));
        var folder=Directory.CreateDirectory(Path.Combine(pc,"视频")).FullName;
        for(int i=1;i<=10;i++)File.WriteAllText(Path.Combine(folder,i+".mp4"),"part"+i);
        var store=new HeldFiles();
        var m=new FileManager("Xiaomi 14 Pro",pc,store,phone);
        var w=m.Window;
        w.ShowActivated=false;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-9000;w.Top=-9000;
        w.Show();Spin(350);
        FileHistory(m,m.PC);FileHistory(m,m.Mobile);
        m.PC.Entries.SelectedItem=m.PC.Entries.Items.Cast<FileItem>().First(x=>x.Path==folder);
        m.PC.Button("Send").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitFiles(()=>store.Count==1&&m.jobs.Count==10,"one folder expanded into 10 jobs, serial by default");
        ((RadioButton)w.FindName("Together")).IsChecked=true;
        WaitFiles(()=>store.Count==3&&m.jobs.Count(j=>j.Status==JobStatus.Waiting)==7,"live switch starts at most 3");
        var list=(ListBox)w.FindName("Jobs");Spin(150);
        // A visual fixture only. Workers are blocked at the test gate, before the write.
        for(int i=0;i<10;i++){
            var job=m.jobs[i];
            string title="旅行视频 "+(i+1).ToString("D2")+".mp4";
            job.Direction="电脑  →  手机    ·    /sdcard/Movies/旅行";
            job.Item.Name=title;job.Item.Size=5L*1024*1024*1024;
            job.Done=i<3?(i+2)*1024*1024:0;job.Refresh();
        }
        m.PaintQueue();Spin(100);
        Assert(m.jobs.Sum(j=>j.Size)==50L*1024*1024*1024,"50 GB queue uses 64-bit sizes");
        Save((FrameworkElement)w.Content,"queue-test");
        foreach(var job in m.jobs){job.Item=LocalFiles.Item(job.Item.Path);job.Done=0;job.Refresh();}
        var first=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
        var button=FindJobAction(first);
        Assert(button!=null&&button.Content.ToString()=="取消","per-file action bound");
        ((RadioButton)w.FindName("Serial")).IsChecked=true;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitFiles(()=>store.Count==2&&m.jobs[0].Status==JobStatus.Canceled,"cancel one without interrupting other two");
        m.ChangeJob(m.jobs[5]);Assert(m.jobs[5].Status==JobStatus.Canceled,"remove waiting job");
        store.Gate.Set();
        WaitFiles(()=>m.jobs.All(j=>!j.Pending)&&m.jobs.Count(j=>j.Status==JobStatus.Done)==8,"drain remaining queue");
        m.ChangeJob(m.jobs[0]);m.ChangeJob(m.jobs[5]);
        WaitFiles(()=>m.jobs.All(j=>j.Status==JobStatus.Done),"retry canceled jobs");
        Assert(Directory.GetFiles(Path.Combine(phone,"视频")).Length==10&&
            Enumerable.Range(1,10).All(n=>File.ReadAllText(Path.Combine(phone,"视频",n+".mp4"))=="part"+n),"10 distinct files, no duplicate retries");
        store.Gate.Reset();
        ((Button)w.FindName("BackFiles")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Spin(150);
        m.PC.Button("Send").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitFiles(()=>store.Count==1,"second batch respects serial setting");
        ((Button)w.FindName("Cancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitFiles(()=>m.jobs.All(j=>j.Status==JobStatus.Canceled),"cancel all including waiting jobs");
        Assert(Directory.GetFiles(phone,"*.part",SearchOption.AllDirectories).Length==0,"no partial files after queue cancellation");
        Spin(150);
        ((Button)w.FindName("BackFiles")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var single=Path.Combine(folder,"1.mp4");
        DropTest(m.Mobile.Entries,new DataObject(DataFormats.FileDrop,new[]{single}));
        WaitFiles(()=>store.Count==1,"single drop runs while browser stays available");
        DropTest(m.Mobile.Entries,new DataObject(DataFormats.FileDrop,new[]{single}));
        WaitFiles(()=>m.jobs.Count==2&&m.jobs[1].Status==JobStatus.Waiting,"append second drag to active queue");
        store.Gate.Set();
        WaitFiles(()=>m.jobs.All(j=>j.Status==JobStatus.Done),"appended jobs complete");
        Assert(File.Exists(Path.Combine(phone,"1.mp4"))&&File.Exists(Path.Combine(phone,"1 (2).mp4")),"pending name reserved across simultaneous drops");
        Spin(150);w.Close();
    }
    static Button FindJobAction(DependencyObject element){
        if(element==null||element is Button)return element as Button;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++){
            var result=FindJobAction(VisualTreeHelper.GetChild(element,i));if(result!=null)return result;
        }
        return null;
    }
    static int FileTests(){
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        string root=Directory.CreateDirectory(Path.Combine(dir,"files-"+Guid.NewGuid().ToString("N"))).FullName;
        string pc=Directory.CreateDirectory(Path.Combine(root,"电脑")).FullName;
        string phone=Directory.CreateDirectory(Path.Combine(root,"手机")).FullName;
        var a=new LocalFiles();var b=new LocalFiles();
        var token=CancellationToken.None;
        foreach(string bad in new[]{"..",@"..\escape","a/b","CON.txt","n:ads","foo.","bad\nname","NUL",""}){
            try{FileStore.Validate(bad);throw new Exception("untrusted path accepted");}catch(IOException){}
        }
        Assert(true,"remote paths cannot escape Windows target");
        var bytes=new byte[1048581];new Random(7).NextBytes(bytes);
        var name="相册 '试验' & (1)";
        string folder=Directory.CreateDirectory(Path.Combine(pc,name)).FullName;
        Directory.CreateDirectory(Path.Combine(folder,"空文件夹"));
        File.WriteAllBytes(Path.Combine(folder,"照片.jpg"),bytes);
        File.WriteAllBytes(Path.Combine(pc,"空文件.txt"),new byte[0]);
        var files=a.List(pc,token);
        Action<TransferJob> tick=s=>{};
        var send=new TestCopy(a,b,token,tick);
        send.Copy(files,phone,Conflict.Keep);
        var copy=Path.Combine(phone,name,"照片.jpg");
        Assert(File.ReadAllBytes(copy).SequenceEqual(bytes)&&Directory.Exists(Path.Combine(phone,name,"空文件夹"))&&
            new FileInfo(Path.Combine(phone,"空文件.txt")).Length==0,"folders, empty entries, Chinese, spaces, binary");
        var dest=Directory.CreateDirectory(Path.Combine(root,"取回")).FullName;
        new TestCopy(b,a,token,tick).Copy(b.List(phone,token),dest,Conflict.Keep);
        Assert(File.ReadAllBytes(Path.Combine(dest,name,"照片.jpg")).SequenceEqual(bytes),"round trip");
        new TestCopy(a,b,token,tick).Copy(files,phone,Conflict.Keep);
        Assert(Directory.Exists(Path.Combine(phone,name+" (2)"))&&File.Exists(Path.Combine(phone,"空文件 (2).txt")),"safe duplicate names");
        File.WriteAllText(copy,"keep");
        new TestCopy(a,b,token,tick).Copy(files,phone,Conflict.Skip);
        Assert(File.ReadAllText(copy)=="keep","skip existing");
        var cancel=new CancellationTokenSource();
        try{
            new TestCopy(a,b,cancel.Token,s=>{if(s.Done>0)cancel.Cancel();}).Copy(files,phone,Conflict.Replace);
            throw new Exception("cancel ignored");
        }catch(OperationCanceledException){}
        Assert(File.ReadAllText(copy)=="keep"&&Directory.GetFiles(phone,"*.part",SearchOption.AllDirectories).Length==0,"cancel preserves previous copy and removes partial file");
        new TestCopy(a,b,token,tick).Copy(files,phone,Conflict.Replace);
        Assert(File.ReadAllBytes(copy).SequenceEqual(bytes),"verified overwrite");
        var stale=a.List(folder,token).Where(x=>!x.Folder).ToList();
        stale[0].Size++;
        try{
            new TestCopy(a,b,token,tick).Copy(stale,Path.GetDirectoryName(copy),Conflict.Replace);
            throw new Exception("incomplete transfer accepted");
        }catch(IOException){}
        Assert(File.ReadAllBytes(copy).SequenceEqual(bytes)&&Directory.GetFiles(phone,"*.part",SearchOption.AllDirectories).Length==0,"truncated transfer never replaces original");
        FileDragTest(pc);
        TestPhoneFiles(pc,root);
        FileWindowTest(pc,phone);
        QueueTests(root);
        return 0;
    }
}
