using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

// Online updates only. The registered executable remains the recovery path until
// the candidate has opened its window and initialized its local components.
internal static class Upgrade {
    internal static string Temp(string id){
        Guid guid;
        if(!Guid.TryParseExact(id,"N",out guid))throw new InvalidDataException();
        return Path.Combine(Path.GetTempPath(),"SuiShouMirror-Update-"+guid.ToString("N")+".exe");
    }
    static string Signal(string id,string step){return Installation.Gate+"-"+id+"-"+step;}
    static bool DeleteVerified(string path,string digest){
        try{
            if(!File.Exists(path))return true;
            Profile.Plain(path);
            if(!Installation.Digest(path).Equals(digest,StringComparison.OrdinalIgnoreCase))return false;
            File.Delete(path);
            return true;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return false;
    }
    internal static bool DeleteTemp(string id,string digest){return DeleteVerified(Temp(id),digest);}
    internal static void CleanupLater(string id,string digest){
        Task.Run(delegate{
            for(int i=0;i<30;i++){
                Thread.Sleep(400);
                if(DeleteTemp(id,digest))break;
            }
        });
    }
    static Process Start(string path,string args){
        var child=Process.Start(new ProcessStartInfo(path,args){
            WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=true});
        if(child==null)throw new IOException(L.T("Ui.Upgrade.CouldntStartTheUpdater"));
        return child;
    }
    internal static string Previous(Version next,string hash){
        var prior=Installation.Active;
        Version previous;
        if(!Version.TryParse(Installation.Get("DisplayVersion"),out previous)||previous>=next||
           !Profile.Same(prior,Path.Combine(Profile.Normalize(Installation.Root),"随手投屏 v"+previous.ToString(3)+".exe"))||
           !File.Exists(prior)||Installation.Get("File:"+Path.GetFileName(prior))!=hash)
            throw new InvalidDataException(L.T("Ui.Upgrade.TheInstallationRecordChangedCheckFor"));
        Profile.Plain(prior);
        if(Installation.Digest(prior)!=hash)throw new InvalidDataException(L.T("Ui.Upgrade.TheOriginalExecutableFailedVerification"));
        return prior;
    }
    internal static void Launch(string id,Version version){
        string hash=Installation.Digest(Installation.Self);
        if(!Profile.Same(Previous(version,hash),Installation.Self))
            throw new InvalidDataException(L.T("Ui.Upgrade.StartTheUpdateFromTheCurrently"));
        using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(id,"setup")))
        using(var proceed=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(id,"exit")))
        using(var installer=Start(Temp(id),"--upgrade "+id+" "+hash)){
            for(int i=0;i<100&&!installer.HasExited;i++){
                if(ready.WaitOne(100)){proceed.Set();return;}
            }
            throw new InvalidOperationException(L.T("Ui.Upgrade.InstallerUnresponsiveKeepingTheCurrentVersion"));
        }
    }
    static bool Acquire(Mutex gate){
        try{return gate.WaitOne(30000);}catch(AbandonedMutexException){return true;}
    }
    // The installer accepts no paths from the command line. Only an already
    // running installed copy can authorize this handoff.
    internal static int Run(string id,string oldHash,Version version,Func<Stream> payload){
        if(!Profile.Same(Installation.Self,Temp(id)))return 1;
        string old=Previous(version,oldHash),setupHash=Installation.Digest(Installation.Self);
        using(var ready=EventWaitHandle.OpenExisting(Signal(id,"setup")))
        using(var proceed=EventWaitHandle.OpenExisting(Signal(id,"exit"))){
            ready.Set();
            if(!proceed.WaitOne(15000))return 1;
        }
        using(var gate=new Mutex(false,Installation.Gate))
        using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(id,"ready")))
        using(var done=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(id,"done"))){
            if(!Acquire(gate))return 1;
            bool owner=true,created=false;
            string next=null,hash=null;
            try{
                if(!Profile.Same(Previous(version,oldHash),old))return 1;
                Installation.Validate(Installation.Root,version);
                using(var app=payload()){
                    hash=Installation.Digest(app);app.Position=0;
                    next=Installation.Stage(app,Installation.Root,version,out created);
                }
                using(var file=File.OpenRead(next)){
                    if(Installation.Digest(file)!=hash)throw new InvalidDataException();
                    using(var candidate=Start(next,"--finish-upgrade "+id+" "+setupHash)){
                        gate.ReleaseMutex();owner=false;
                        // Candidate owns the application mutex while waiting for commit.
                        try{
                            for(int i=0;i<900&&!candidate.HasExited;i++){
                                if(!ready.WaitOne(100))continue;
                                Commit(next,version,old,oldHash);
                                done.Set();
                                return 0;
                            }
                        }finally{done.Set();}
                    }
                }
            }catch(Exception){
                // A failed stage, launch or commit must leave the prior installation usable.
                done.Set();
            }finally{
                if(owner)gate.ReleaseMutex();
            }
            if(!Acquire(gate))return 1;
            try{
                if(!Profile.Same(Previous(version,oldHash),old))return 1;
                if(created&&next!=null)DeleteVerified(next,hash);
                using(Start(old,"--upgrade-failed "+id+" "+setupHash)){}
            }finally{gate.ReleaseMutex();}
            return 1;
        }
    }
    internal static void Commit(string next,Version version,string old,string oldHash){
        if(!Profile.Same(Previous(version,oldHash),old)||
           !Profile.Same(next,Path.Combine(Installation.Root,"随手投屏 v"+version.ToString(3)+".exe")))
            throw new InvalidDataException();
        Installation.Activate(next,version,Installation.Owned(Installation.Link(Installation.Desktop)),
            Installation.Owned(Installation.Link(Installation.Menu)));
        // Only the superseded, registered program is eligible, never user downloads.
        try{
            if(DeleteVerified(old,oldHash)){
                using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Installation.Key,true))
                    key.DeleteValue("File:"+Path.GetFileName(old),false);
            }
        }catch(Exception){}
    }
    internal static bool Confirm(string id){
        using(var ready=EventWaitHandle.OpenExisting(Signal(id,"ready")))
        using(var done=EventWaitHandle.OpenExisting(Signal(id,"done"))){
            ready.Set();
            done.WaitOne(30000);
            return Profile.Same(Installation.Self,Installation.Active);
        }
    }
}
