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
        int block=PhoneFiles.HashBlock;
        var sample=new byte[2*block+731];new Random(31).NextBytes(sample);
        string localSample=Path.Combine(output,"block.bin"),remoteSample="/sdcard/block.bin";
        File.WriteAllBytes(localSample,sample);
        File.WriteAllBytes(Path.Combine(path,"block.bin"),sample);
        foreach(bool prefix in new[]{false,true}){
            int length=sample.Length-(prefix?137:0);
            var localProgress=new System.Collections.Generic.List<long>();
            var remoteProgress=new System.Collections.Generic.List<long>();
            string h=local.Hash(localSample,length,token,localProgress.Add,prefix);
            string other=transport.Hash(remoteSample,length,token,remoteProgress.Add,prefix);
            Assert(h==other&&localProgress.First()>0&&localProgress.Last()==length&&localProgress.Count>2&&
                remoteProgress.SequenceEqual(new long[]{block,2*block,length}),"actual byte counts and identical SHA-256, prefix="+prefix);
        }
        transport.Delete(remoteSample,false,token);
        var items=local.List(pc,token);
        new TestCopy(local,transport,token,s=>{}).Copy(items,PhoneFiles.Root,Conflict.Keep);
        var back=transport.List(PhoneFiles.Root,token);
        new TestCopy(transport,local,token,s=>{}).Copy(back,output,Conflict.Keep);
        var photo=Path.Combine(items.First(f=>f.Folder).Name,"照片.jpg");
        Assert(File.ReadAllBytes(Path.Combine(output,photo)).SequenceEqual(File.ReadAllBytes(Path.Combine(pc,photo))),"shell binary round trip and quoted directories");
        var bytes=File.ReadAllBytes(Path.Combine(pc,photo));
        var src=LocalFiles.Item(Path.Combine(pc,photo));
        var up=new TransferJob{Source=local,Target=transport,Parent="/sdcard",Destination="/sdcard/resume.bin",Item=src};
        int cut=bytes.Length/2;
        up.Fingerprint=local.Hash(src.Path,-1,token);
        transport.Write(up.Part,cut,0,outfile=>outfile.Write(bytes,0,cut),token);
        up.Run(token,null,()=>{});
        Assert(up.StartedAt==cut&&up.Done==bytes.Length,"phone verifies prefix and appends only missing bytes");
        var mobile=transport.List("/sdcard",token).Single(i=>i.Name=="resume.bin");
        var down=new TransferJob{Source=transport,Target=local,Parent=output,Destination=Path.Combine(output,"resume.bin"),Item=mobile};
        down.Fingerprint=up.Fingerprint;
        File.WriteAllBytes(down.Part,bytes.Take(cut).ToArray());
        down.Run(token,null,()=>{});
        Assert(down.StartedAt==cut&&File.ReadAllBytes(down.Destination).SequenceEqual(bytes),"phone tail and local seek restore exact download");
        transport.Delete(up.Destination,false,token);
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
        manager.PC.Entries.ItemsSource=L.Chinese?new[]{demo("旅行照片",-1),demo("阅读资料",-1),demo("周末骑行.mp4",103243823),
            demo("城市地图.pdf",6827119),demo("随手投屏-原神.json",5360),demo("风景.jpg",3524843)}:
            new[]{demo("Travel photos",-1),demo("Reading list",-1),demo("Weekend ride.mp4",103243823),
            demo("City map.pdf",6827119),demo("Game layout.json",5360),demo("Landscape.jpg",3524843)};
        manager.Mobile.Entries.ItemsSource=new[]{demo("DCIM",-1),demo("Documents",-1),demo("Download",-1),demo("Movies",-1),
            demo("Music",-1),demo("Pictures",-1),demo(L.Chinese?"录音":"Recordings",-1)};
        manager.PC.Entries.SelectedIndex=0;
        manager.PC.Entries.SelectedItems.Add(manager.PC.Entries.Items[2]);
        manager.Mobile.Entries.SelectedIndex=0;manager.Mobile.Entries.SelectedIndex=-1;
        foreach(var pane in new[]{manager.PC,manager.Mobile})pane.Get<TextBlock>("Empty").Visibility=Visibility.Collapsed;
        if(((Border)manager.Window.FindName("QueueView")).IsVisible)
            ((Button)manager.Window.FindName("BackFiles")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        manager.Mobile.Entries.ScrollIntoView(manager.Mobile.Entries.Items[0]);
        Spin(80);
        if(L.Chinese){
            Save((FrameworkElement)manager.Window.Content,"files");
            var w=manager.Window;
            LocaleClick((Button)w.FindName("ClearHistoryQuick"));Spin(60);
            Save((FrameworkElement)w.Content,"clear-history");
            LocaleClick((Button)w.FindName("Dismiss"));
        }
    }
    static void ResumeSample(FileManager m){
        var w=m.Window;
        var hash=m.jobs.First(j=>j.Status==JobStatus.Done&&j.Fingerprint!=null).Fingerprint;
        m.jobs.Clear();
        long[] amounts={5120,3072,1280,0,0};
        for(int i=0;i<amounts.Length;i++){
            string name="旅行视频 0"+(i+1)+".mp4";
            m.jobs.Add(new TransferJob{
                Item=new FileItem{Name=name,Path=@"D:\旅行\"+name,Size=5L*1024*1024*1024},
                Source=m.PC.Store,Target=m.Mobile.Store,Destination="/sdcard/Movies/"+name,
                Direction="电脑  →  手机    ·    /sdcard/Movies",Done=amounts[i]*1024*1024,
                Status=i==0?JobStatus.Done:i==2?JobStatus.Paused:JobStatus.Offline,
                Fingerprint=i==0?hash:null
            });
        }
        var list=(ListBox)w.FindName("Jobs");
        list.ItemsSource=m.jobs;list.Items.Refresh();
        ((Button)w.FindName("QueueButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        m.Disconnect();Spin(120);Save((FrameworkElement)w.Content,"resume");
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
        WaitFiles(()=>!manager.FileWorkInProgress&&!manager.Mobile.Loading&&manager.Mobile.Ready&&
            File.Exists(Path.Combine(phone,"空文件 (3).txt")),"send button copies selection");
        ((Button)view.FindName("BackFiles")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        manager.Mobile.Entries.SelectedIndex=0;
        manager.Mobile.Button("Rename").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var input=(TextBox)view.FindName("Input");input.Text="重命名测试";
        ((Button)view.FindName("Accept")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        // The filesystem operation can complete before the pane has finished reloading.
        WaitFiles(()=>manager.Mobile.Ready&&!manager.Mobile.Loading&&
            manager.Mobile.Entries.Items.Cast<FileItem>().Any(f=>f.Name=="重命名测试"),"renamed folder visible and ready for drag");
        Assert(Directory.Exists(Path.Combine(phone,"重命名测试")),"rename selected folder");
        string external=Directory.CreateDirectory(Path.Combine(pc,"拖入")).FullName;
        File.WriteAllText(Path.Combine(external,"文档.txt"),"双向");
        DropTest(manager.Mobile.Entries,new DataObject(DataFormats.FileDrop,new[]{external}));
        WaitFiles(()=>!manager.FileWorkInProgress&&!manager.Mobile.Loading&&manager.Mobile.Ready&&
            File.Exists(Path.Combine(phone,"拖入","文档.txt")),"drop finishes before reading the copy");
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
        ResumeSample(manager);
        ((Button)view.FindName("BackFiles")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var disks=manager.PC.Get<StackPanel>("Places").Children.OfType<Button>().First(b=>b.Content.ToString()=="磁盘");
        disks.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitFiles(()=>manager.PC.Ready&&!manager.PC.Loading&&manager.PC.Folder=="","load current computer drives");
        var actual=manager.PC.Entries.Items.Cast<FileItem>().Select(f=>f.Path).ToArray();
        Assert(actual.Contains(Path.GetPathRoot(pc))&&actual.All(d=>Directory.Exists(d)),"disk roots exist and include the test volume");
        var demo=new[]{
            FileManager.Disk(@"C:\",DriveType.Fixed,0,()=>true),
            FileManager.Disk(@"D:\",DriveType.Fixed,0,()=>true),
            FileManager.Disk(@"E:\",DriveType.CDRom,0,()=>true),
            FileManager.Disk(@"F:\",DriveType.Network,0,()=>true),
            FileManager.Disk(@"G:\",DriveType.Removable,0,()=>false),
            FileManager.Disk(@"H:\",DriveType.Fixed,1<<7,()=>true),
            FileManager.Disk(@"I:\",DriveType.Fixed,0,()=>false)
        }.Where(d=>d!=null).ToList();
        Assert(demo.Select(d=>d.Path).SequenceEqual(new[]{@"C:\",@"D:\"})&&FileManager.Disk(@"E:\",DriveType.Removable,0,()=>true)!=null,
            "C and D only, exclude ISO, mapped, hidden and inaccessible drives, keep a ready USB drive");
        view.Close();
    }
    sealed class HeldFiles:LocalFiles {
        public readonly ManualResetEventSlim Gate=new ManualResetEventSlim();
        public int Count;
        public override void Write(string path,long size,long offset,Action<Stream> produce,CancellationToken token){
            Interlocked.Increment(ref Count);
            try{Gate.Wait(token);base.Write(path,size,offset,produce,token);}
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
        w.Width=w.MinWidth;
        ((Button)w.FindName("BackFiles")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Spin(120);
        var eta=(TextBlock)w.FindName("Eta");
        Assert(eta.IsVisible&&eta.ActualWidth>=58&&eta.Text.Split(':').Length==3,"ETA visible while browsing at minimum width");
        ((Button)w.FindName("QueueButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        w.Width=1080;Spin(90);
        Func<double[]> positions=()=>new[]{"SentBytes","TotalBytes","Rate","Eta","WaitingCount","Summary"}
            .Select(name=>((FrameworkElement)w.FindName(name)).TranslatePoint(new Point(),w).X).ToArray();
        var before=positions();
        var source=m.jobs[0];source.Phase="校验原文件";source.Done=0;source.CheckProgress(371,1000);
        var resume=m.jobs[1];resume.Phase="核对续传位置";resume.Done=3L*1024*1024*1024;
        resume.CheckProgress(1,2,0,500);Assert(resume.CheckPercent==25,"first half of resume verification");
        resume.CheckProgress(1,2,500,500);Assert(resume.CheckPercent==75,"second half continues without resetting");
        var target=m.jobs[2];target.Done=target.Size;target.Phase="校验接收文件";target.CheckProgress(93,100);
        m.PaintQueue();Spin(100);
        Assert(before.SequenceEqual(positions())&&source.Checking&&source.Percent==0&&target.Percent==100&&
            resume.Percent==60&&source.CheckText=="37.1%","fixed footer columns and independent check/transfer progress");
        Save((FrameworkElement)w.Content,"checking");
        w.Width=w.MinWidth;Spin(120);
        Save((FrameworkElement)w.Content,"checking-small");
        w.Width=1080;
        foreach(var job in m.jobs){job.Item=LocalFiles.Item(job.Item.Path);job.Done=0;job.Phase=null;job.Refresh();}
        var first=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
        var button=FindJobAction(first);
        Assert(button!=null&&button.Content.ToString()=="暂停","per-file pause bound");
        ((RadioButton)w.FindName("Serial")).IsChecked=true;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitFiles(()=>store.Count==2&&m.jobs[0].Status==JobStatus.Paused,"pause one without interrupting other two");
        m.ChangeJob(m.jobs[5]);Assert(m.jobs[5].Status==JobStatus.Canceled,"remove waiting job");
        store.Gate.Set();
        WaitFiles(()=>m.jobs.All(j=>!j.Pending)&&m.jobs.Count(j=>j.Status==JobStatus.Done)==8,"drain remaining queue");
        m.ToggleJob(m.jobs[0]);m.ChangeJob(m.jobs[5]);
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
    sealed class BreakStream:MemoryStream {
        internal Stream Target;
        internal CancellationToken Token;
        internal bool Pause;
        public override void Write(byte[] data,int offset,int count){
            Target.Write(data,offset,count);
            if(Target.Position<524288)return;
            Target.Flush();
            if(Pause){Token.WaitHandle.WaitOne(10000);Token.ThrowIfCancellationRequested();}
            throw new FileLinkLost("simulated disconnect");
        }
    }
    sealed class BreakFiles:LocalFiles {
        internal bool Pause;
        public override void Write(string path,long size,long offset,Action<Stream> produce,CancellationToken token){
            base.Write(path,size,offset,f=>produce(new BreakStream{Target=f,Token=token,Pause=Pause}),token);
        }
    }
    static void ClearHistoryTests(string root){
        string folder=Directory.CreateDirectory(Path.Combine(root,"clear-history")).FullName;
        string pc=Directory.CreateDirectory(Path.Combine(folder,"PC")).FullName;
        string phone=Directory.CreateDirectory(Path.Combine(folder,"Phone")).FullName;
        var journal=new TransferHistory(new string('b',64),folder);
        var other=new TransferHistory(new string('c',64),folder);
        var remote=new LocalFiles();
        Func<JobStatus,string,TransferJob> sample=(state,name)=>new TransferJob{
            Item=new FileItem{Name=name,Path=Path.Combine(pc,name),Size=64},Status=state,
            Source=new LocalFiles(),Target=remote,Parent=phone,Destination=Path.Combine(phone,name)};
        var done=sample(JobStatus.Done,"finished.txt");
        var previous=sample(JobStatus.Skipped,"previous.txt");previous.Past=true;
        var paused=sample(JobStatus.Paused,"paused.txt");paused.Done=12;
        var retry=sample(JobStatus.Failed,"retry.txt");
        File.WriteAllText(done.Item.Path,"source");File.WriteAllText(done.Destination,"copy");
        File.WriteAllText(paused.Part,"partial data");
        journal.Save(new[]{done,previous,paused,retry},remote,true);
        other.Save(new[]{previous},remote,false);
        var untouched=File.ReadAllBytes(other.PathName);
        var m=new FileManager("Demo",pc,remote,phone,journal);
        var w=m.Window;Offscreen(w);Spin(150);
        Func<string,Button> button=id=>(Button)w.FindName(id);
        Assert(button("ClearHistory").IsVisible&&button("ClearHistory").IsEnabled,"clear history is visible on the current transfer list");
        LocaleClick(button("BackFiles"));
        var quick=button("ClearHistoryQuick");
        Assert(quick!=null&&quick.IsVisible&&quick.IsEnabled,"clear history is visible beside Transfers");
        LocaleClick(quick);
        Assert(((Grid)w.FindName("Overlay")).IsVisible&&((TextBlock)w.FindName("PromptTitle")).Text.Contains("2"),
            "clear confirmation counts only finished entries across batches");
        LocaleClick(button("Dismiss"));
        bool together;
        Assert(m.recent.Count==1&&journal.Read(m.PC.Store,remote,out together).Count==4,"dismissing leaves history intact");
        LocaleClick(quick);
        var later=sample(JobStatus.Done,"later.txt");
        m.jobs.Add(later);
        LocaleClick(button("Accept"));
        var kept=journal.Read(m.PC.Store,remote,out together);
        Assert(together&&m.recent.Count==0&&m.jobs.Count==3&&kept.Count==3&&kept.Any(j=>j.PartId==later.PartId)&&
            kept.Any(j=>j.Status==JobStatus.Paused&&j.Done==12)&&kept.Any(j=>j.Status==JobStatus.Failed&&j.CanRetry),
            "preserve new results, resume position, mode and retryable jobs");
        LocaleClick(button("QueueButton"));LocaleClick(button("History"));
        Assert(button("ClearHistory").IsVisible,"clear is available on the history page");
        LocaleClick(button("ClearHistory"));LocaleClick(button("Accept"));
        Assert(m.jobs.Count==2&&!button("ClearHistory").IsEnabled,"no eligible records left");
        Assert(File.ReadAllText(done.Item.Path)=="source"&&File.ReadAllText(done.Destination)=="copy"&&
            File.ReadAllText(paused.Part)=="partial data","clear never changes source, destination or partial files");
        w.Close();
        journal.Save(new[]{done,previous},remote,false);
        m=new FileManager("Demo",pc,remote,phone,journal);
        w=m.Window;Offscreen(w);Spin(100);
        using(File.Open(journal.PathName,FileMode.Open,FileAccess.Read,FileShare.Read)){
            LocaleClick(button("ClearHistoryQuick"));LocaleClick(button("Accept"));
            Assert(m.jobs.Count==1&&m.recent.Count==1&&button("ClearHistoryQuick").IsEnabled,"journal write failure keeps entries available");
        }
        LocaleClick(button("QueueButton"));LocaleClick(button("ClearHistory"));LocaleClick(button("Accept"));
        Assert(!File.Exists(journal.PathName)&&m.jobs.Count==0&&m.recent.Count==0&&
            ((ListBox)w.FindName("Jobs")).Items.Count==0,"last cleared entry removes only this device journal");
        Assert(((TextBlock)w.FindName("Status")).Text=="已清除 2 条传输记录","clear reports the number actually removed");
        LocaleClick(button("BackFiles"));
        Assert(!button("ClearHistoryQuick").IsEnabled,"empty history button disabled on file browser");
        w.Close();
        new FileManager("Demo",pc,remote,phone,journal).Window.Close();
        Assert(!File.Exists(journal.PathName)&&!File.Exists(journal.PathName+".tmp")&&File.ReadAllBytes(other.PathName).SequenceEqual(untouched),
            "reopening and closing does not recreate an empty journal or change another device");
    }
    static void ResumeTests(string root,byte[] bytes){
        var pc=Directory.CreateDirectory(Path.Combine(root,"resume-pc")).FullName;
        var phone=Directory.CreateDirectory(Path.Combine(root,"resume-phone")).FullName;
        var journal=new TransferHistory(new string('a',64),Path.Combine(root,"state"));
        var path=Path.Combine(pc,"数据.bin");File.WriteAllBytes(path,bytes);
        var dest=Path.Combine(phone,"数据.bin");
        Func<FileStore,FileManager> open=nextStore=>{
            var view=new FileManager("Demo",pc,nextStore,phone,journal);
            var w=view.Window;w.ShowActivated=false;w.WindowStartupLocation=WindowStartupLocation.Manual;
            w.Left=-9000;w.Top=-9000;w.Show();Spin(300);return view;
        };
        var m=open(new BreakFiles());
        DropTest(m.Mobile.Entries,new DataObject(DataFormats.FileDrop,new[]{path}));
        var job=m.jobs.Single();
        WaitFiles(()=>m.Offline&&job.Status==JobStatus.Offline,"broken link suspends running job");
        Assert(!File.Exists(dest)&&new FileInfo(job.Part).Length==524288,"partial data retained without publishing incomplete file");
        Assert(!m.Reconnect(new string('b',64),new LocalFiles(),"Different")&&!File.Exists(dest),"different device cannot inherit queue");
        Assert(m.Reconnect(journal.Key,new LocalFiles(),"Demo, new port"),"original device reconnects at new address");
        WaitFiles(()=>job.Status==JobStatus.Done,"automatic resume completes");
        Assert(job.StartedAt==524288&&File.ReadAllBytes(dest).SequenceEqual(bytes),"resumes from on-disk length, not optimistic counter");
        m.Window.Close();
        var half=new BreakFiles{Pause=true};
        m=open(half);
        DropTest(m.Mobile.Entries,new DataObject(DataFormats.FileDrop,new[]{path}));
        job=m.jobs.Single();
        WaitFiles(()=>job.Done>0,"partial upload in progress");
        m.ToggleJob(job);WaitFiles(()=>job.Status==JobStatus.Paused,"manual pause retains partial data");
        m.Window.Close();
        Assert(!Encoding.Unicode.GetString(File.ReadAllBytes(journal.PathName)).Contains(path),"history is not plaintext");
        m=open(new LocalFiles());
        job=m.jobs.Single();
        Assert(m.recent.Count==1&&m.recent[0].Status==JobStatus.Done,"prior batch history survives restart");
        Assert(job.Status==JobStatus.Paused&&File.Exists(job.Part),"manual pause survives manager restart");
        m.Disconnect();
        Assert(m.Reconnect(journal.Key,new LocalFiles(),"Demo")&&job.Status==JobStatus.Paused,"manual pause survives reconnect");
        m.ToggleJob(job);WaitFiles(()=>job.Status==JobStatus.Done,"manual resume after restart");
        Assert(job.StartedAt==524288&&File.ReadAllBytes(job.Destination).SequenceEqual(bytes),"manual resume reused prefix");
        m.Window.Close();
        m=open(new BreakFiles());
        DropTest(m.Mobile.Entries,new DataObject(DataFormats.FileDrop,new[]{path}));
        WaitFiles(()=>m.Offline,"interrupted job for startup");
        m.Window.Close();
        m=open(new LocalFiles());job=m.jobs.Single();
        WaitFiles(()=>job.Status==JobStatus.Done&&job.StartedAt==524288,"startup automatically resumes interrupted upload");
        m.Window.Close();
        m=open(new BreakFiles{Pause=true});
        DropTest(m.Mobile.Entries,new DataObject(DataFormats.FileDrop,new[]{path}));
        job=m.jobs.Single();
        WaitFiles(()=>job.Done>0,"cancel case writing");
        var pauseAll=(Button)m.Window.FindName("PauseAll");
        pauseAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitFiles(()=>job.Status==JobStatus.Paused,"pause-all suspends work");
        m.Disconnect();m.ChangeJob(job);
        Assert(job.Status==JobStatus.Removing&&File.Exists(job.Part),"offline cancellation queues cleanup");
        Assert(m.Reconnect(journal.Key,new LocalFiles(),"Demo"),"connect for deferred cleanup");
        WaitFiles(()=>job.Status==JobStatus.Canceled&&!File.Exists(job.Part),"cancel removes only partial file after reconnect");
        m.Window.Close();
        var store=new LocalFiles();
        var test=new TransferJob{Source=store,Target=store,Parent=phone,Destination=dest,Item=LocalFiles.Item(path),Replace=true};
        test.Fingerprint=store.Hash(path,-1,CancellationToken.None);
        File.WriteAllBytes(test.Part,bytes.Take(1024).ToArray());
        var modified=(byte[])bytes.Clone();modified[modified.Length-1]^=1;File.WriteAllBytes(path,modified);
        try{test.Run(CancellationToken.None,null,()=>{});throw new Exception("changed source accepted");}
        catch(FileChanged){Assert(File.ReadAllBytes(dest).SequenceEqual(bytes),"same-size change rejected before overwrite");}
        File.WriteAllBytes(path,bytes);File.WriteAllBytes(test.Part,new byte[1024]);
        try{test.Run(CancellationToken.None,null,()=>{});throw new Exception("corrupt prefix accepted");}
        catch(FileChanged){Assert(File.ReadAllBytes(dest).SequenceEqual(bytes),"corrupt prefix rejected");}
        File.Delete(test.Part);
        test.Fingerprint=null;test.Status=JobStatus.Paused;
        test.Target=new CorruptFiles();
        try{test.Run(CancellationToken.None,null,()=>{});throw new Exception("bad target checksum accepted");}
        catch(FileChanged){Assert(File.ReadAllBytes(dest).SequenceEqual(bytes),"SHA-256 mismatch protects destination");}
    }
    sealed class CorruptFiles:LocalFiles {
        public override void Write(string path,long size,long offset,Action<Stream> produce,CancellationToken token){
            base.Write(path,size,offset,produce,token);
            var b=File.ReadAllBytes(path);b[0]^=1;File.WriteAllBytes(path,b);
        }
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle handle,uint code,
        IntPtr input,int inputSize,IntPtr output,int outputSize,out int used,IntPtr overlapped);
    static void Sparse(string file,long length){
        using(var f=new FileStream(file,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
            int used;
            if(!DeviceIoControl(f.SafeFileHandle,0x900c4,IntPtr.Zero,0,IntPtr.Zero,0,out used,IntPtr.Zero))
                throw new IOException("Test requires sparse file support");
            f.SetLength(length);
        }
    }
    // Two invocations ensure that no offset, queue or file handle can be carried in memory.
    static int LargeResume(bool seed){
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        const long size=5L*1024*1024*1024,offset=size-1048576;
        string root=Directory.CreateDirectory(Path.Combine(dir,"large-resume")).FullName;
        string destination=Path.Combine(root,"copy.bin"),source=Path.Combine(root,"original.bin");
        var saved=new TransferHistory(new string('c',64),root);
        var pc=new LocalFiles();
        if(seed){
            Sparse(source,size);
            using(var f=File.OpenWrite(source)){
                f.Position=offset;var bytes=new byte[1048576];new Random(7).NextBytes(bytes);f.Write(bytes,0,bytes.Length);
            }
            var j=new TransferJob{Source=pc,Target=new LocalFiles(),Parent=root,Destination=destination,Item=LocalFiles.Item(source),
                Status=JobStatus.Running,Done=offset-12345,Fingerprint=pc.Hash(source,-1,CancellationToken.None)};
            Sparse(j.Part,offset);
            saved.Save(new[]{j},j.Target,true);
            Assert(File.Exists(saved.PathName)&&new FileInfo(j.Part).Length==offset,"persisted 5 GiB job with stale counter and 5119 MiB partial file");
        }else{
            var fm=new FileManager("Large simulation",root,new LocalFiles(),root,saved);
            var j=fm.jobs.Single();
            var seen=new System.Collections.Generic.HashSet<string>();
            double last=0;string stage=null;bool monotone=true;
            for(int i=0;i<6000&&j.Pending;i++){
                Spin(50);
                string label=j.Phase;double pct=j.CheckPercent;
                if(!j.Checking||label!=j.Phase||pct<=0||pct>=100)continue;
                if(stage==label&&pct<last)monotone=false;
                stage=label;last=pct;seen.Add(stage);
            }
            Assert(monotone&&seen.Contains("校验原文件")&&seen.Contains("核对续传位置")&&seen.Contains("校验接收文件"),
                "live 5 GiB source, resume and destination checks all have intermediate monotone progress");
            Assert(j.Status==JobStatus.Done&&j.StartedAt==offset&&j.Done-j.StartedAt==1048576,"fresh process resumed above 4 GiB and copied only remaining 1 MiB");
            Assert(new FileInfo(destination).Length==size&&pc.Hash(destination,-1,CancellationToken.None)==j.Fingerprint,
                "5 GiB restored file matched source SHA-256");
            fm.Window.Close();
            File.Delete(source);File.Delete(destination);File.Delete(saved.PathName);
        }
        return 0;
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
        ClearHistoryTests(root);
        FileWindowTest(pc,phone);
        QueueTests(root);
        ResumeTests(root,bytes);
        return 0;
    }
}
