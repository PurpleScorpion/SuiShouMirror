using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Threading;

internal partial class Wizard {
    readonly DispatcherTimer activityTick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1400)};
    readonly HashSet<string> readingFocus=new HashSet<string>();
    string activePhone;
    PhoneTask activeTask;
    bool navigationEnabled=true,unknownFocus;
    static string Connection(Phone p){return p==null?null:p.Id+"#"+p.Transport;}
    bool ForDevice(Projection s,Phone p){
        if(p==null||s==null||s.Client.HasExited||s.Returning)return false;
        if(s.PhoneId==p.Id)return true;
        var endpoint=Bridge.Address(p,snapshot);
        return endpoint!=null&&endpoint==s.Address;
    }
    void SetupProjectionTools(){
        Find<Button>("DetachTask").Click+=delegate{DetachCurrent();};
        Find<Button>("SoundButton").Click+=delegate{SoundOptions();};
        activityTick.Tick+=delegate{CheckForeground();};
        win.IsVisibleChanged+=delegate{if(win.IsVisible)CheckForeground();else ClearTask();};
        win.StateChanged+=delegate{if(win.WindowState==WindowState.Minimized)ClearTask();else CheckForeground();};
        win.Closed+=delegate{
            activityTick.Stop();
            foreach(var s in sessions.Values.ToArray())CloseProjection(s.Client);
        };
        SyncTools();
    }
    void ClearTask(){
        activePhone=null;activeTask=null;unknownFocus=false;
        ShowTask();
    }
    bool ShowCurrent {
        get{return started&&!closed&&!quit&&!inTray&&!concealed&&!removingAdb&&page==3&&win.IsVisible&&
            win.WindowState!=WindowState.Minimized&&selected!=null&&!selected.Info.Blocked;}
    }
    void SyncTools(){
        if(Connection(selected)!=activePhone||selected==null||selected.Info.Blocked){
            activeTask=null;unknownFocus=false;activePhone=Connection(selected);
            if(ShowCurrent)CheckForeground();
        }
        ShowTask();
        UpdateAudioButton();
        if(!closed&&!quit&&(ShowCurrent||sessions.Values.Any(s=>s.Independent)))activityTick.Start();
        else activityTick.Stop();
    }
    void ShowTask(){
        var item=Find<TextBlock>("CurrentApp");
        var action=Find<Button>("DetachTask");
        bool online=selected!=null&&!selected.Info.Blocked;
        var task=online&&Connection(selected)==activePhone?activeTask:null;
        item.Text=task==null?(online?L.T(unknownFocus?"Ui.Dock.CannotRead":"Ui.Dock.OpenFirst"):L.T("Ui.Apps.Offline")):task.Caption;
        string reason=task==null?null:task.Restriction;
        Find<TextBlock>("DetachReason").Text=reason??"";
        item.ToolTip=task==null?null:task.Package;
        item.Foreground=C(task!=null?"133C35":"527068");
        item.FontWeight=task==null?FontWeights.Normal:FontWeights.SemiBold;
        item.FontSize=task==null?13:14;
        bool running=task!=null&&sessions.Values.Any(s=>s.Independent&&ForDevice(s,selected)&&s.Detached.Package==task.Package);
        var normal=SessionFor(selected);
        bool playing=normal!=null&&normal.Game!=null;
        action.IsEnabled=task!=null&&reason==null&&!running&&!playing;
        action.ToolTip=reason!=null?task.RestrictionHint:playing?L.T("Ui.Dock.EndGame"):task==null?L.T("Ui.Dock.OnlyActive"):L.F("Ui.Dock.MoveHint",task.Caption);
        AutomationProperties.SetHelpText(action,(string)action.ToolTip);
        AutomationProperties.SetName(action,L.T("Ui.Dock.Detach")+" "+(task==null?"":task.Caption));
    }
    void CheckForeground(){
        // A slow operation on the main window must not suspend policy checks
        // on detached displays that are already running.
        if(closed||quit||removingAdb)return;
        var devices=sessions.Values.Where(s=>s.Independent&&!s.Client.HasExited&&!s.Returning).Select(s=>s.Device).ToList();
        if(!busy&&ShowCurrent)devices.Add(selected);
        if(busy&&devices.Count==0)return;
        if(devices.Count==0){activityTick.Stop();return;}
        activityTick.Start();
        foreach(var p in devices.GroupBy(Connection).Select(g=>g.First()))ProbeDevice(p);
    }
    async void ProbeDevice(Phone p){
        var key=Connection(p);
        if(!readingFocus.Add(key))return;
        // Results may only act on the sessions that existed when this sample started.
        var live=sessions.Values.Where(s=>s.Independent&&Connection(s.Device)==key&&!s.Returning).ToArray();
        bool visible=!busy&&ShowCurrent&&Connection(selected)==key;
        var previous=visible&&activePhone==key?activeTask:null;
        try{
            string home=p.Info.Launcher;
            var sample=await Task.Run(()=>Foreground.Read(p,live.Length>0));
            if(closed||quit||removingAdb)return;
            // Classify all displays first. An optional label lookup for an
            // unrelated unknown phone app must never delay closing a window.
            foreach(var session in live)if(CurrentSession(session)&&!session.Returning)Observe(session,sample);
            if(!visible||busy||!ShowCurrent||Connection(selected)!=key)return;
            if(home==null)home=await Task.Run(()=>Foreground.Launcher(p));
            var found=sample.Current(home);
            if(previous!=null&&previous.Same(found))found.Label=previous.Label;
            if(!busy&&ShowCurrent&&Connection(selected)==key){
                p.Info.Launcher=home;
                activePhone=key;activeTask=found;unknownFocus=!sample.Locked&&!sample.Seen(0);ShowTask();
                if(found!=null&&found.Policy==DetachPolicy.Unlisted&&(previous==null||!previous.Same(found))){
                    await Task.Run(()=>Foreground.ResolveName(p,found));
                    if(!busy&&ShowCurrent&&Connection(selected)==key&&activeTask==found)ShowTask();
                }
            }
        }catch(Exception){
            if(visible&&key==Connection(selected)&&!closed&&!busy){activeTask=null;unknownFocus=true;ShowTask();}
        }finally{readingFocus.Remove(key);}
    }
    async void Observe(Projection session,Foreground state){
        if(!session.Independent||session.Returning)return;
        var target=state.At(session.DisplayId);
        // Check only this detached display. A restricted app on the phone must
        // not end an unrelated reader, another device, or the normal mirror.
        if(target!=null&&target.Policy!=DetachPolicy.Allowed){
            EndDetached(session,L.F("Ui.Dock.RestrictedWindow",target.Restriction));
            return;
        }
        if(busy)return;
        UpdateScreenNotice(session,state);
        if(state.Locked||!state.Seen(0))return;
        var phone=state.At(0);
        bool returned=phone!=null&&phone.Package==session.Detached.Package&&phone.User==session.Detached.User;
        // Two empty observations avoid closing the window during activity transitions.
        if(state.At(session.DisplayId)!=null)session.EmptySamples=0;
        else if(state.Empty(session.DisplayId))session.EmptySamples++;
        else session.EmptySamples=0;
        if(!returned){
            if(session.EmptySamples<2||session.CheckingEmpty)return;
            session.CheckingEmpty=true;
            try{
                if(!await Task.Run(()=>Foreground.Gone(session.Device,session.Detached,session.DisplayId))||
                    !CurrentSession(session)||session.Returning||session.EmptySamples<2||busy)return;
            }catch(Exception){return;}
            finally{session.CheckingEmpty=false;}
        }
        EndDetached(session,L.F(returned?"Ui.Dock.Returned":"Ui.Dock.Finished",session.Detached.Caption));
    }
    // Respect the image supplied by Android. A display flag is not proof
    // that every visible pixel is blank. Never cover a usable app window.
    void UpdateScreenNotice(Projection session,Foreground state){
        if(!session.Independent||state.Locked||state.Started<session.ProtectedAt)return;
        bool restricted=state.Protected(session.DisplayId);
        if(!restricted&&!state.Clear(session.DisplayId))return;
        session.ProtectedAt=state.Started;
        if(session.Protected==restricted)return;
        session.Protected=restricted;
        RefreshProjectionTitle(session);
    }
    void EndDetached(Projection session,string message){
        session.Returning=true;
        CloseProjection(session.Client);
        if(!busy&&page==3&&Connection(selected)==Connection(session.Device))
            Note(message,false);
    }
    async void DetachCurrent(){
        var device=selected;
        var task=activeTask;
        if(busy||quit||closed||concealed||device==null||device.Info.Blocked||task==null||
            activePhone!=Connection(device)||task.Policy!=DetachPolicy.Allowed||!Find<Button>("DetachTask").IsEnabled)return;
        var normal=SessionFor(device);
        if(normal!=null&&normal.Game!=null){Note(L.T("Ui.Dock.EndGame"));return;}
        Lock(true);Note(L.F("Ui.Dock.Moving",task.Caption),false);
        try{
            PruneSessions();
            if(sessions.Values.Any(s=>s.Independent&&(s.PhoneId==device.Id||ForDevice(s,device))&&s.Detached.Package==task.Package)){
                Note(L.T("Ui.Dock.Changed"));return;
            }
            string title=ProjectionTitle(device,task.Caption);
            int display=0;
            int delay=VideoFor(device);
            var client=await Task.Run(()=>Bridge.Detach(device,task,title,MirrorStarting,out display,delay));
            if(quit||closed){Bridge.StopClient(client);client.Dispose();return;}
            RegisterMirror(device,client,null,true,false,task,display,delay);
            TrackMirror(client);
            Note(L.F("Ui.Dock.Detached",task.Caption),false);
        }catch(Exception e){if(!quit&&!closed)Note(e.GetBaseException().Message);}
        finally{
            startingMirror=null;activeTask=null;
            if(!closed&&!quit){Lock(false);SyncTools();CheckForeground();}
        }
    }
    void AttachFrame(Projection session,IntPtr video){
        if(session.Frame!=null||video==IntPtr.Zero||session.Returning)return;
        try{
            session.Frame=new MirrorWindow(this,session,video);
            session.Frame.Open();
        }catch(Exception e){
#if TEST
            Console.WriteLine(e);
#else
            System.Diagnostics.Debug.WriteLine(e.GetType().Name);
#endif
            // Never leave an unguarded detached scrcpy window on the desktop.
            CloseProjection(session.Client);
            if(!closed&&!quit)Note(L.T("Ui.Nav.Unavailable"));
        }
    }
    void ReleaseFrame(Projection s){
        if(s.Frame==null)return;
        hidden.Remove(s.Frame.Handle);
        s.Frame.Dispose();s.Frame=null;
    }
    void ShowNavigation(bool enabled){
        navigationEnabled=enabled;
        foreach(var session in sessions.Values)if(session.Frame!=null)session.Frame.SetNavigation(enabled);
    }
}
