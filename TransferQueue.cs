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
        B("QueueButton").Click+=delegate{ShowQueue(!showing);};
        B("BackFiles").Click+=delegate{ShowQueue(false);};
        Get<RadioButton>("Together").Checked+=delegate{ModeChanged();};
        Get<RadioButton>("Serial").Checked+=delegate{ModeChanged();};
        Get<ListBox>("Jobs").AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
            var button=e.OriginalSource as Button;
            var job=button==null?null:button.DataContext as TransferJob;
            if(job!=null)ChangeJob(job);
        }));
        ModeChanged();
    }
    void ModeChanged(){
        Get<TextBlock>("ModeHint").Text=Limit==1?"每次传 1 个，切换后已开始的文件会继续传完。":"最多同时传 3 个文件，其余自动排队。";
        Pump();
    }
    void ShowQueue(bool show){
        showing=show;
        Get<Grid>("Browser").Visibility=show?Visibility.Hidden:Visibility.Visible;
        Get<Border>("QueueView").Visibility=show?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("PolicyGroup").Visibility=show?Visibility.Collapsed:Visibility.Visible;
        B("QueueButton").Visibility=show?Visibility.Collapsed:Visibility.Visible;
        B("QueueButton").Content="传输列表"+(jobs.Count>0?"  "+jobs.Count:"");
        if(!show&&batch==null)Status("已就绪","可继续拖入文件，或打开传输列表查看上次结果。");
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
            jobs.Clear();waiting.Clear();exportOnly=staging;planningError=null;
            Get<ListBox>("Jobs").ItemsSource=null;
            StartBatch();
        }
        planning=true;
        changed.Add(target);
        Update(PC);Update(Mobile);
        var token=batch.Token;
        var reserved=jobs.Where(j=>j.Target==target&&(j.Pending||j.CanRetry)).Select(j=>j.Destination).ToList();
        PaintQueue();
        try{
            var plan=await Task.Run(()=>new FileTransfer(source,target,token,reserved).Plan(items,folder,policy));
            token.ThrowIfCancellationRequested();
            foreach(var job in plan){
                if(staging)job.NoRetry=true;
                job.Direction=staging?"手机  →  Windows 资源管理器":
                    (target==Mobile.Store?"电脑  →  手机":"手机  →  电脑")+"    ·    "+job.Parent;
                jobs.Add(job);
                if(job.Pending)waiting.Enqueue(job);
            }
            var list=Get<ListBox>("Jobs");
            list.ItemsSource=jobs;list.Items.Refresh();
            if(plan.Count>1)ShowQueue(true);
        }catch(OperationCanceledException){planningError="已取消读取目录。";}
        catch(Exception ex){planningError=ex.GetBaseException().Message;}
        finally{
            planning=false;Update(PC);Update(Mobile);
            Pump();PaintQueue();
        }
    }
    internal void ChangeJob(TransferJob job){
        if(closing||Busy||!jobs.Contains(job))return;
        if(job.Status==JobStatus.Running)job.Cancel.Cancel();
        else if(job.Status==JobStatus.Waiting){
            job.Status=JobStatus.Canceled;
            // Drop the old queue entry so retry goes to the back.
            int n=waiting.Count;
            while(n-->0){var j=waiting.Dequeue();if(j!=job)waiting.Enqueue(j);}
        }else if(job.CanRetry&&!exportOnly&&!planning){
            if(batch==null)StartBatch();
            if(batch.IsCancellationRequested)return;
            job.Status=JobStatus.Waiting;job.Done=0;job.Error=null;
            changed.Add(job.Target);waiting.Enqueue(job);
            Update(PC);Update(Mobile);
        }
        job.Refresh();Pump();PaintQueue();
    }
    void CancelAll(){
        if(active!=null){active.Cancel();return;}
        if(batch==null)return;
        batch.Cancel();
        while(waiting.Count>0){
            var job=waiting.Dequeue();job.Status=JobStatus.Canceled;job.Refresh();
        }
        Pump();PaintQueue();
    }
    // Only the dispatcher owns the queue and counters. A running job is never
    // interrupted by a limit change; the new limit applies to the next start.
    void Pump(){
        if(batch==null||pumping)return;
        pumping=true;
        try{
            while(running<Limit&&waiting.Count>0&&!batch.IsCancellationRequested){
                var job=waiting.Dequeue();
                job.Status=JobStatus.Running;
                job.Cancel=CancellationTokenSource.CreateLinkedTokenSource(batch.Token);
                job.Clock.Restart();running++;job.Refresh();RunJob(job);
            }
            if(running!=0||waiting.Count!=0||planning)return;
            timer.Stop();batch.Dispose();batch=null;
            B("Cancel").Visibility=Get<ProgressBar>("Progress").Visibility=Visibility.Collapsed;
            B("Cancel").Content="取消";
            PaintQueue();
            if(exportFrame!=null)exportFrame.Continue=false;
            if(!closing&&!life.IsCancellationRequested&&!staging){
                foreach(var pane in new[]{PC,Mobile})
                    if(changed.Contains(pane.Store)&&pane.Ready)Load(pane,pane.Folder);
            }
            changed.Clear();
            Update(PC);Update(Mobile);
            if(closing)Window.Close();
        }finally{pumping=false;}
    }
    async void RunJob(TransferJob job){
        var token=job.Cancel.Token;
        try{
            await Task.Run(()=>job.Run(token,null));
            job.Status=JobStatus.Done;
        }catch(OperationCanceledException){job.Status=JobStatus.Canceled;}
        catch(Exception ex){job.Status=JobStatus.Failed;job.Error=ex.GetBaseException().Message;}
        finally{
            job.Clock.Stop();job.Cancel.Dispose();job.Cancel=null;
            if(exportOnly&&job.Failed)job.Error="请重新拖到资源管理器。"+job.Error;
            job.Refresh();running--;Pump();
        }
    }
    internal void PaintQueue(){
        int finished=0,failed=0,skipped=0,canceled=0;
        double speed=0,total=0,done=0;
        foreach(var job in jobs){
            if(job.Status==JobStatus.Done)finished++;
            if(job.Status==JobStatus.Skipped)skipped++;
            if(job.Status==JobStatus.Canceled)canceled++;
            if(job.Failed)failed++;
            if(job.Status==JobStatus.Running){speed+=job.Speed;job.Refresh();}
            if(job.Pending||job.Status==JobStatus.Done){total+=job.Size;done+=job.Done;}
        }
        Get<TextBlock>("QueueCount").Text=jobs.Count+" 项";
        Get<TextBlock>("EmptyQueue").Visibility=jobs.Count==0?Visibility.Visible:Visibility.Collapsed;
        Get<TextBlock>("EmptyQueue").Text=planning?"正在读取目录…":"暂无传输任务，返回文件后拖到另一栏即可复制。";
        if(!showing)B("QueueButton").Content="传输列表"+(jobs.Count>0?"  "+jobs.Count:"");
        var bar=Get<ProgressBar>("Progress");
        bar.IsIndeterminate=planning&&total==0;
        bar.Value=total>0?100*done/total:0;
        string summary="已完成 "+finished+" / "+jobs.Count+(skipped>0?"    跳过 "+skipped:"")+
            (failed>0?"    失败 "+failed:"")+(canceled>0?"    已取消 "+canceled:"");
        string state=planning?"正在准备文件":batch==null?"传输结束":batch.IsCancellationRequested?"正在取消":
            "正在传输 "+running+" 项    等待 "+waiting.Count+" 项";
        string detail=FileItem.Units(done)+" / "+FileItem.Units(total);
        if(batch!=null&&speed>0){
            var duration=TimeSpan.FromSeconds(Math.Min(31536000,Math.Ceiling((total-done)/speed)));
            detail+="     "+FileItem.Units(speed)+"/s    预计还需 "+(duration.TotalHours>=1?(int)duration.TotalHours+" 小时 ":"")+
                (duration.TotalMinutes>=1?duration.Minutes+" 分 ":"")+duration.Seconds+" 秒";
        }
        if(planningError!=null)detail=planningError;
        Status(state+"     "+summary,detail,failed>0||planningError!=null);
    }
}
