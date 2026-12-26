using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal sealed partial class FileManager {
    readonly TransferHistory journal;
    bool offline,restoring;
    string saveError;
    int pendingFileChanges;
    internal bool FileWorkInProgress {
        get{return active!=null||batch!=null||staging||pendingFileChanges!=0||jobs.Any(j=>j.Pending);}
    }
    internal bool NeedsConnection {get{return jobs.Any(j=>j.Status==JobStatus.Offline||j.Status==JobStatus.Removing||j.Pending);}}
    internal string DeviceKey {get{return journal==null?null:journal.Key;}}
    bool Persist(bool required=false,HashSet<TransferJob> exclude=null){
        if(journal==null||restoring)return true;
        try{
            var records=jobs.Concat(recent);
            journal.Save(exclude==null?records:records.Where(j=>!exclude.Contains(j)),Mobile.Store,Limit==3);
            saveError=null;
            return true;
        }catch(Exception e){
            saveError=L.T("Ui.Resume.CouldntSaveTransferHistoryCheckDisk");
            if(required)throw new IOException(saveError,e);
            return false;
        }
    }
    void Restore(){
        if(journal==null)return;
        bool together;
        var restored=journal.Read(PC.Store,Mobile.Store,out together);
        if(restored.Count==0)return;
        restoring=true;
        Get<RadioButton>(together?"Together":"Serial").IsChecked=true;
        jobs.AddRange(restored.Where(j=>!j.Past));
        recent.AddRange(restored.Where(j=>j.Past));
        Get<ListBox>("Jobs").ItemsSource=jobs;
        restoring=false;
        if(jobs.Any(j=>j.ActiveRecord||j.Status==JobStatus.Removing||j.Stage!=null))ShowQueue(true);
        ResumeWaiting();PaintQueue();
    }
    void Schedule(TransferJob job){
        if(offline){job.Status=JobStatus.Offline;job.Refresh();return;}
        if(batch==null)StartBatch();
        job.Status=JobStatus.Waiting;job.Error=null;waiting.Enqueue(job);
        changed.Add(job.Target);job.Refresh();
    }
    void ResumeWaiting(){
        foreach(var job in jobs.ToArray()){
            if(job.Status==JobStatus.Offline||job.Status==JobStatus.Waiting)Schedule(job);
            else if(job.Status==JobStatus.Removing)RemovePartial(job);
        }
        Update(PC);Update(Mobile);Pump();
    }
    void StopJob(TransferJob job,JobStatus state){
        if(job.Status==JobStatus.Running){
            if(job.Cancel.IsCancellationRequested&&state!=JobStatus.Removing)return;
            job.StopAs=state;job.Cancel.Cancel();
        }else{
            if(job.Status==JobStatus.Waiting){
                int n=waiting.Count;
                while(n-->0){var j=waiting.Dequeue();if(j!=job)waiting.Enqueue(j);}
            }
            job.Status=state;
        }
        job.Refresh();
    }
    internal void Disconnect(){
        if(offline||closing)return;
        offline=true;
        foreach(var j in jobs.Where(j=>j.Pending))StopJob(j,JobStatus.Offline);
        Persist();Update(PC);Update(Mobile);Pump();PaintQueue();
        Mobile.View.IsEnabled=false;
        if(staging&&exportFrame!=null)exportFrame.Continue=false;
    }
    internal bool Reconnect(string key,FileStore next,string title){
        if(journal==null||key!=journal.Key||closing||running>0||planning||active!=null||Mobile.Loading)return false;
        var old=Mobile.Store;
        foreach(var j in jobs){
            if(j.Source==old)j.Source=next;
            if(j.Target==old)j.Target=next;
        }
        foreach(var j in recent){
            if(j.Source==old)j.Source=next;
            if(j.Target==old)j.Target=next;
        }
        Mobile.Store=next;offline=false;
        Get<TextBlock>("PhoneName").Text=title;Window.Title=L.T("Ui.FileManager.Files")+title;
        Mobile.View.IsEnabled=true;
        if(Window.IsLoaded)Load(Mobile,Mobile.Folder);
        ResumeWaiting();PaintQueue();
        return true;
    }
    internal bool Offline {get{return offline;}}
    internal void ToggleJob(TransferJob job){
        if(job.Stage!=null&&job.Status==JobStatus.Done){
            try{
                if(!Directory.Exists(job.Stage))throw new IOException(L.T("Ui.Resume.TemporaryFolderClearedDragTheItem"));
                System.Diagnostics.Process.Start("explorer.exe","\""+job.Stage+"\"");
            }catch(Exception ex){Status(L.T("Ui.Resume.CantOpenDestinationFolder"),ex.Message,true);}
            return;
        }
        if(closing||Busy||!jobs.Contains(job))return;
        if(job.Pending||job.Status==JobStatus.Offline)StopJob(job,JobStatus.Paused);
        else if(job.Status==JobStatus.Paused)Schedule(job);
        else if(job.Status==JobStatus.Changed){
            Prompt(()=>L.T("Ui.Resume.RestartThisTransfer"),()=>L.T("Ui.Resume.TheSourceOrPartialCopyChanged")+
                (job.Replace?L.T("Ui.Resume.TheDestinationFileWillBeReplaced"):"")+"\n"+job.Route,null,"Ui.FileTransfer.Restart",_=>Restart(job));
            return;
        }else{ChangeJob(job);return;}
        Persist();Pump();PaintQueue();
    }
    async void Restart(TransferJob job){
        if(offline){Status(L.T("Ui.Resume.ReconnectTheOriginalPhoneFirst"),L.T("Ui.Resume.ConfirmTheSourceFileBeforeRestarting"),true);return;}
        job.Status=JobStatus.Removing;job.Refresh();pendingFileChanges++;
        try{
            long size=await Task.Run(()=>job.Source.Length(job.Item.Path,life.Token));
            if(size<0)throw new IOException(L.T("Ui.Resume.SourceFileNotFound"));
            await Task.Run(()=>job.Target.Delete(job.Part,false,life.Token));
            job.Item.Size=size;job.Done=0;job.PartId=Guid.NewGuid().ToString("N");
            job.Fingerprint=job.PreviousHash=null;
            Schedule(job);
        }catch(Exception ex){job.Status=JobStatus.Changed;job.Error=ex.Message;}
        finally{pendingFileChanges--;}
        job.Refresh();Persist();Pump();PaintQueue();
    }
    async void RemovePartial(TransferJob job){
        if(job.Status==JobStatus.Running){StopJob(job,JobStatus.Removing);return;}
        StopJob(job,JobStatus.Removing);Persist();pendingFileChanges++;
        try{
            if(job.Fingerprint!=null){
                if(job.Target==Mobile.Store&&offline)return;
                await Task.Run(()=>job.Target.Delete(job.Part,false,life.Token));
            }
            job.Fingerprint=job.PreviousHash=null;job.Done=0;job.Error=null;job.Status=JobStatus.Canceled;
        }catch(Exception ex){job.Error=L.T("Ui.Resume.TransferStoppedTemporaryFilesWillBe")+ex.Message;}
        finally{pendingFileChanges--;job.Refresh();Persist();Pump();PaintQueue();}
    }
    void PauseAll(){
        bool pause=jobs.Any(j=>j.Pending||j.Status==JobStatus.Offline);
        foreach(var job in jobs){
            if(pause&&(job.Pending||job.Status==JobStatus.Offline))StopJob(job,JobStatus.Paused);
            else if(!pause&&job.Status==JobStatus.Paused)Schedule(job);
        }
        Persist();Pump();PaintQueue();
    }
    void Suspend(){
        foreach(var job in jobs.Where(j=>j.Pending))StopJob(job,JobStatus.Offline);
        Persist();
        if(active!=null)active.Cancel();
        if(batch!=null)batch.Cancel();
        Pump();
    }
}
