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
        B("ClearHistory").Click+=delegate{ClearFinished();};
        B("ClearHistoryQuick").Click+=delegate{ClearFinished();};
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
    static bool CanClear(TransferJob job){
        // A restored Explorer drag may still be the user's only link to the staged copy.
        return !job.ActiveRecord&&job.Status!=JobStatus.Removing&&!(job.Stage!=null&&job.Status==JobStatus.Done);
    }
    void SyncHistoryActions(){
        bool available=active==null&&(jobs.Any(CanClear)||recent.Any(CanClear));
        B("ClearHistory").IsEnabled=B("ClearHistoryQuick").IsEnabled=available;
        B("ClearHistoryQuick").Visibility=showing||batch!=null?Visibility.Collapsed:Visibility.Visible;
    }
    void ClearFinished(){
        if(Busy)return;
        var selected=new HashSet<TransferJob>(jobs.Concat(recent).Where(CanClear));
        if(selected.Count==0)return;
        Prompt(()=>L.F("Ui.TransferQueue.ClearFinishedTransfersFromHistory",selected.Count),
            ()=>L.T("Ui.TransferQueue.OnlyFinishedEntriesWillBeRemoved"),null,"Ui.TransferQueue.Clear",_=>{
                // A transfer may finish or be restarted while the confirmation is open.
                selected.IntersectWith(jobs.Concat(recent).Where(CanClear));
                if(!Persist(exclude:selected)){PaintQueue();return;}
                jobs.RemoveAll(selected.Contains);
                recent.RemoveAll(selected.Contains);
                ViewHistory(false);
                if(jobs.Count==0&&batch==null&&!offline){
                    planningError=null;
                    int count=selected.Count;
                    Func<string> result=()=>L.F("Ui.TransferQueue.Cleared",count);
                    Status(result(),L.T("Ui.TransferQueue.DropMoreFilesOrOpenTransfers"));resultText=result;
                }
            });
    }
    void ModeChanged(){
        Get<TextBlock>("ModeHint").Text=Limit==1?L.T("Ui.FileManager.OneFileAtATimeActive"):L.T("Ui.FileManager.UpTo3FilesAtOnce");
        if(!restoring){Persist();Pump();}
    }
    void ViewHistory(bool value){
        past=value;
        var list=Get<ListBox>("Jobs");
        list.ItemsSource=past?recent:jobs;list.Items.Refresh();
        B("History").Content=past?L.T("Ui.TransferQueue.Current"):L.T("Ui.Files.History");
        Get<TextBlock>("QueueTitle").Text=past?L.T("Ui.Files.History"):L.T("Ui.Files.Transfers");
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
        SyncHistoryActions();
        B("QueueButton").Content=L.T("Ui.Files.Transfers")+(jobs.Count>0?"  "+jobs.Count:"");
        if(!show&&batch==null&&!jobs.Any(j=>j.ActiveRecord))Status(L.T("Ui.FileManager.Ready"),L.T("Ui.TransferQueue.DropMoreFilesOrOpenTransfers"));
    }
    void StartBatch(){
        batch=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        B("Cancel").Content=L.T("Ui.TransferQueue.CancelAll");B("Cancel").Visibility=Visibility.Visible;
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
                job.Direction=staging?L.T("Ui.FileManager.PhoneFileExplorer"):
                    (target==Mobile.Store?L.T("Ui.FileManager.PCPhone"):L.T("Ui.FileManager.PhonePC"))+"    ·    "+job.Parent;
                jobs.Add(job);
                if(job.Pending)Schedule(job);
            }
            var list=Get<ListBox>("Jobs");
            list.ItemsSource=jobs;list.Items.Refresh();
            if(plan.Count>1||plan.Any(j=>j.Failed))ShowQueue(true);
            Persist();
        }catch(OperationCanceledException){planningError=L.T("Ui.TransferQueue.FolderScanCanceled");}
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
                job.StopAs=JobStatus.Offline;job.Phase="Ui.TransferQueue.PreparingChecks";
                job.Cancel=CancellationTokenSource.CreateLinkedTokenSource(batch.Token);
                job.Clock.Restart();running++;job.Refresh();RunJob(job);
            }
            if(running!=0||waiting.Count!=0||planning)return;
            timer.Stop();batch.Dispose();batch=null;
            B("Cancel").Visibility=Get<ProgressBar>("Progress").Visibility=Visibility.Collapsed;
            B("Cancel").Content=L.T("Ui.Tray.Cancel");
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
        SyncHistoryActions();
        int count=past?recent.Count:jobs.Count;
        Get<TextBlock>("QueueCount").Text=L.F("Ui.FileManager.Items",count);
        bool canPause=running+waiting.Count+lost>0;
        B("PauseAll").Visibility=!planning&&(canPause||paused>0)?Visibility.Visible:Visibility.Collapsed;
        B("PauseAll").Content=canPause?L.T("Ui.Files.PauseAll"):L.T("Ui.TransferQueue.ResumeAll");
        if(active==null){
            B("Cancel").Content=L.T("Ui.TransferQueue.CancelAll");
            B("Cancel").Visibility=planning||jobs.Any(j=>j.ActiveRecord)?Visibility.Visible:Visibility.Collapsed;
        }
        Get<TextBlock>("EmptyQueue").Visibility=count==0?Visibility.Visible:Visibility.Collapsed;
        Get<TextBlock>("EmptyQueue").Text=past?L.T("Ui.TransferQueue.NoEarlierHistorySelectCurrentFor"):planning?L.T("Ui.TransferQueue.ReadingFolder"):L.T("Ui.Files.NoTransfersYetGoBackTo");
        if(!showing)B("QueueButton").Content=L.T("Ui.Files.Transfers")+(jobs.Count>0?"  "+jobs.Count:"");
        var bar=Get<ProgressBar>("Progress");
        bar.IsIndeterminate=planning&&total==0;
        bar.Value=total>0?100*done/total:0;
        string summary=L.T("Ui.TransferQueue.Done")+finished+" / "+jobs.Count+(skipped>0?L.T("Ui.TransferQueue.Skipped")+skipped:"")+
            (failed>0?L.T("Ui.TransferQueue.Failed")+failed:"")+(canceled>0?L.T("Ui.TransferQueue.Canceled")+canceled:"");
        if(paused>0)summary+=L.T("Ui.TransferQueue.Paused")+paused;
        string state=planning?L.T("Ui.TransferQueue.PreparingFiles"):offline?L.T("Ui.TransferQueue.WaitingForOriginalPhone"):batch==null?(paused>0?L.T("Ui.FileTransfer.Paused"):failed>0?L.T("Ui.TransferQueue.CheckFailedItems"):L.T("Ui.TransferQueue.TransfersFinished")):batch.IsCancellationRequested?L.T("Ui.FileTransfer.Stopping"):
            L.F("Ui.TransferQueue.Active",running)+"    "+L.F("Ui.TransferQueue.Queued",waiting.Count);
        string detail=planningError??(FileItem.Units(done)+" / "+FileItem.Units(total));
        if(offline)detail+=L.T("Ui.TransferQueue.ReconnectTheSamePhoneToResume");
        if(batch!=null&&!planning&&!offline&&!batch.IsCancellationRequested&&planningError==null&&saveError==null){
            Get<TextBlock>("Status").Visibility=Get<TextBlock>("Detail").Visibility=Visibility.Collapsed;
            Get<Grid>("Counts").Visibility=Get<Grid>("Metrics").Visibility=Visibility.Visible;
            Get<TextBlock>("RunningCount").Text=L.F("Ui.TransferQueue.Active",running);
            Get<TextBlock>("WaitingCount").Text=L.F("Ui.TransferQueue.Queued",waiting.Count);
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
