using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal sealed partial class FileManager {
    internal readonly List<TransferJob> jobs=new List<TransferJob>();
    internal readonly List<TransferJob> recent=new List<TransferJob>();
    bool past;
    readonly Queue<TransferJob> waiting=new Queue<TransferJob>();
    readonly HashSet<FileStore> changed=new HashSet<FileStore>();
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(220)};
    CancellationTokenSource batch;
    DispatcherFrame exportFrame;
    bool planning,staging,showing,pumping,exportOnly;
    string planningError;
    int running;
    int Limit {get{return Get<RadioButton>("Together").IsChecked==true?3:1;}}
    void SetupQueue(){
        timer.Tick+=delegate{PaintQueue();};
        B("Cancel").Click+=delegate{CancelAll();};
        B("PauseAll").Click+=delegate{PauseAll();};
        B("QueueButton").Click+=delegate{ShowQueue(!showing);};
        B("BackFiles").Click+=delegate{ShowQueue(false);};
        B("History").Click+=delegate{ViewHistory(!past);};
        B("ClearHistory").Click+=delegate{
            Prompt("清空已结束的传输记录？","只移除列表中的已结束记录，已传文件和未完成任务会保留。",null,"清空",_=>{
                recent.Clear();
                jobs.RemoveAll(j=>!j.ActiveRecord&&j.Status!=JobStatus.Removing);
                Persist();ViewHistory(false);
            });
        };
        Get<RadioButton>("Together").Checked+=delegate{ModeChanged();};
        Get<RadioButton>("Serial").Checked+=delegate{ModeChanged();};
        Get<ListBox>("Jobs").AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
            var button=e.OriginalSource as Button;
            var job=button==null?null:button.DataContext as TransferJob;
            if(job!=null){
                if(button.Name=="CancelOne")RemovePartial(job);
                else ToggleJob(job);
            }
        }));
        ModeChanged();
    }
    void ModeChanged(){
        Get<TextBlock>("ModeHint").Text=Limit==1?"每次传 1 个，切换后已开始的文件会继续传完。":"最多同时传 3 个文件，其余自动排队。";
        if(!restoring){Persist();Pump();}
    }
    void ViewHistory(bool value){
        past=value;
        var list=Get<ListBox>("Jobs");
        list.ItemsSource=past?recent:jobs;list.Items.Refresh();
        B("History").Content=past?"当前任务":"历史记录";
        B("ClearHistory").Visibility=past?Visibility.Visible:Visibility.Collapsed;
        Get<TextBlock>("QueueTitle").Text=past?"历史记录":"传输列表";
        Get<TextBlock>("ModeHint").Visibility=past?Visibility.Collapsed:Visibility.Visible;
        PaintQueue();
    }
    void ShowQueue(bool show){
        if(past)ViewHistory(false);
        showing=show;
        Get<Grid>("Browser").Visibility=show?Visibility.Hidden:Visibility.Visible;
        Get<Border>("QueueView").Visibility=show?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("PolicyGroup").Visibility=show?Visibility.Collapsed:Visibility.Visible;
        B("QueueButton").Visibility=show?Visibility.Collapsed:Visibility.Visible;
        B("QueueButton").Content="传输列表"+(jobs.Count>0?"  "+jobs.Count:"");
        if(!show&&batch==null&&!jobs.Any(j=>j.ActiveRecord))Status("已就绪","可继续拖入文件，或打开传输列表查看上次结果。");
    }
    void StartBatch(){
        batch=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        B("Cancel").Content="全部取消";B("Cancel").Visibility=Visibility.Visible;
        Get<ProgressBar>("Progress").Visibility=Visibility.Visible;
        timer.Start();
    }
    async void Enqueue(FileStore source,List<FileItem> items,FileStore target,string folder,Conflict policy){
        if(planning||closing||items.Count==0)return;
        if(batch==null){
            var finished=jobs.Where(j=>!j.ActiveRecord&&j.Status!=JobStatus.Removing).ToList();
            foreach(var j in finished)j.Past=true;
            recent.InsertRange(0,finished);
            if(recent.Count>100)recent.RemoveRange(100,recent.Count-100);
            jobs.RemoveAll(j=>j.Past);
            waiting.Clear();Get<ListBox>("Jobs").ItemsSource=null;
            exportOnly=staging;planningError=null;
            StartBatch();
        }
        planning=true;
        changed.Add(target);
        Update(PC);Update(Mobile);
        var token=batch.Token;
        var reserved=jobs.Where(j=>j.Target==target&&(j.ActiveRecord||j.CanRetry)).Select(j=>j.Destination).ToList();
        PaintQueue();
        try{
            var plan=await Task.Run(()=>new FileTransfer(source,target,token,reserved).Plan(items,folder,policy));
            token.ThrowIfCancellationRequested();
            foreach(var job in plan){
                if(staging)job.Stage=folder;
                job.Direction=staging?"手机  →  Windows 资源管理器":
                    (target==Mobile.Store?"电脑  →  手机":"手机  →  电脑")+"    ·    "+job.Parent;
                jobs.Add(job);
                if(job.Pending)Schedule(job);
            }
            var list=Get<ListBox>("Jobs");
            list.ItemsSource=jobs;list.Items.Refresh();
            if(plan.Count>1||plan.Any(j=>j.Failed))ShowQueue(true);
            Persist();
        }catch(OperationCanceledException){planningError="已取消读取目录。";}
        catch(Exception ex){planningError=ex.GetBaseException().Message;}
        finally{
            planning=false;Update(PC);Update(Mobile);
            Pump();PaintQueue();
        }
    }
    internal void ChangeJob(TransferJob job){
        if(closing||Busy||!jobs.Contains(job))return;
        if(job.ActiveRecord&&!job.Failed){RemovePartial(job);}
        else if(job.CanRetry&&!planning&&job.Status!=JobStatus.Changed){
            if(job.Status==JobStatus.Canceled)job.PartId=Guid.NewGuid().ToString("N");
            Schedule(job);
        }
        Persist();Pump();PaintQueue();
    }
    void CancelAll(){
        if(active!=null){active.Cancel();return;}
        if(batch!=null)batch.Cancel();
        foreach(var job in jobs.Where(j=>j.ActiveRecord).ToArray())RemovePartial(job);
        Persist();Pump();PaintQueue();
    }
    // Only the dispatcher owns the queue and counters. A running job is never
    // interrupted by a limit change; the new limit applies to the next start.
    void Pump(){
        if(batch==null||pumping)return;
        pumping=true;
        try{
            while(!offline&&!closing&&running<Limit&&waiting.Count>0&&!batch.IsCancellationRequested){
                var job=waiting.Dequeue();
                job.Status=JobStatus.Running;
                job.StopAs=JobStatus.Offline;job.Phase="准备校验";
                job.Cancel=CancellationTokenSource.CreateLinkedTokenSource(batch.Token);
                job.Clock.Restart();running++;job.Refresh();RunJob(job);
            }
            if(running!=0||waiting.Count!=0||planning)return;
            timer.Stop();batch.Dispose();batch=null;
            B("Cancel").Visibility=Get<ProgressBar>("Progress").Visibility=Visibility.Collapsed;
            B("Cancel").Content="取消";
            PaintQueue();
            if(exportFrame!=null)exportFrame.Continue=false;
            if(!closing&&!life.IsCancellationRequested&&!staging&&!offline){
                foreach(var pane in new[]{PC,Mobile})
                    if(changed.Contains(pane.Store)&&pane.Ready&&Window.IsLoaded)Load(pane,pane.Folder);
            }
            changed.Clear();
            Update(PC);Update(Mobile);
            if(closing)Window.Close();
        }finally{pumping=false;}
    }
    async void RunJob(TransferJob job){
        var token=job.Cancel.Token;
        try{
            await Task.Run(()=>job.Run(token,null,()=>{
                token.ThrowIfCancellationRequested();
                if(journal!=null)Window.Dispatcher.Invoke((Action)(()=>Persist(true)));
            }));
            job.Status=JobStatus.Done;
        }catch(OperationCanceledException){job.Status=job.StopAs;}
        catch(FileLinkLost){job.Status=JobStatus.Offline;Disconnect();}
        catch(FileChanged ex){job.Status=JobStatus.Changed;job.Error=ex.Message;}
        catch(Exception ex){job.Status=JobStatus.Failed;job.Error=ex.GetBaseException().Message;}
        finally{
            job.Clock.Stop();job.Cancel.Dispose();job.Cancel=null;
            running--;job.Refresh();
            if(job.Status==JobStatus.Removing)RemovePartial(job);
            Persist();Pump();
        }
    }
    internal void PaintQueue(){
        int finished=0,failed=0,skipped=0,canceled=0,paused=0,lost=0;
        double speed=0,total=0,done=0;
        foreach(var job in jobs){
            if(job.Status==JobStatus.Done)finished++;
            if(job.Status==JobStatus.Skipped)skipped++;
            if(job.Status==JobStatus.Canceled)canceled++;
            if(job.Status==JobStatus.Paused)paused++;
            if(job.Status==JobStatus.Offline)lost++;
            if(job.Failed)failed++;
            if(job.Status==JobStatus.Running){speed+=job.Speed;job.Refresh();}
            if(job.ActiveRecord||job.Status==JobStatus.Done){total+=job.Size;done+=job.Done;}
        }
        int count=past?recent.Count:jobs.Count;
        Get<TextBlock>("QueueCount").Text=count+" 项";
        bool canPause=running+waiting.Count+lost>0;
        B("PauseAll").Visibility=!planning&&(canPause||paused>0)?Visibility.Visible:Visibility.Collapsed;
        B("PauseAll").Content=canPause?"全部暂停":"全部继续";
        if(active==null){
            B("Cancel").Content="全部取消";
            B("Cancel").Visibility=planning||jobs.Any(j=>j.ActiveRecord)?Visibility.Visible:Visibility.Collapsed;
        }
        Get<TextBlock>("EmptyQueue").Visibility=count==0?Visibility.Visible:Visibility.Collapsed;
        Get<TextBlock>("EmptyQueue").Text=past?"没有更早的记录，本批次请看「当前任务」。":planning?"正在读取目录…":"暂无传输任务，返回文件后拖到另一栏即可复制。";
        if(!showing)B("QueueButton").Content="传输列表"+(jobs.Count>0?"  "+jobs.Count:"");
        var bar=Get<ProgressBar>("Progress");
        bar.IsIndeterminate=planning&&total==0;
        bar.Value=total>0?100*done/total:0;
        string summary="已完成 "+finished+" / "+jobs.Count+(skipped>0?"    跳过 "+skipped:"")+
            (failed>0?"    失败 "+failed:"")+(canceled>0?"    已取消 "+canceled:"");
        if(paused>0)summary+="    已暂停 "+paused;
        string state=planning?"正在准备文件":offline?"等待原手机重新连接":batch==null?(paused>0?"已暂停":failed>0?"请检查失败项":"传输结束"):batch.IsCancellationRequested?"正在停止":
            "正在传输 "+running+" 项    等待 "+waiting.Count+" 项";
        string detail=planningError??(FileItem.Units(done)+" / "+FileItem.Units(total));
        if(offline)detail+="    连接原手机后将自动续传，手动暂停的文件除外。";
        if(batch!=null&&!planning&&!offline&&!batch.IsCancellationRequested&&planningError==null&&saveError==null){
            Get<TextBlock>("Status").Visibility=Get<TextBlock>("Detail").Visibility=Visibility.Collapsed;
            Get<Grid>("Counts").Visibility=Get<Grid>("Metrics").Visibility=Visibility.Visible;
            Get<TextBlock>("RunningCount").Text="正在传输 "+running+" 项";
            Get<TextBlock>("WaitingCount").Text="等待 "+waiting.Count+" 项";
            var summaryLabel=Get<TextBlock>("Summary");
            summaryLabel.Text=summary;summaryLabel.ToolTip=summary;
            summaryLabel.Foreground=failed>0?System.Windows.Media.Brushes.PeachPuff:System.Windows.Media.Brushes.White;
            Get<TextBlock>("SentBytes").Text=FileItem.Units(done);
            Get<TextBlock>("TotalBytes").Text=FileItem.Units(total);
            Get<TextBlock>("Rate").Text=speed>0?FileItem.Units(speed)+"/s":"—";
            string eta="—";
            if(speed>0&&total>done){
                var duration=TimeSpan.FromSeconds(Math.Min(31536000,Math.Ceiling((total-done)/speed)));
                eta=string.Format("{0:00}:{1:00}:{2:00}",(int)duration.TotalHours,duration.Minutes,duration.Seconds);
            }
            Get<TextBlock>("Eta").Text=eta;
            return;
        }
        Status(state+"     "+summary,saveError??detail,failed>0||planningError!=null||saveError!=null);
    }
}
