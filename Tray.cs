using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

internal partial class Wizard {
#if TEST
    const string WakeName=@"Local\SuiShouMirror-TestShow-v14";
#else
    const string WakeName=@"Local\SuiShouMirror-Show-v14";
#endif
    static readonly int LocalPid=Process.GetCurrentProcess().Id;
    const int HotMessage=0x0312;
    [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint tid,EnumCallback callback,IntPtr data);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    delegate bool EnumCallback(IntPtr h,IntPtr data);
    static readonly string RemoveName=Installation.Gate+"-RequestUninstall";
    static bool WakeOther(string name=WakeName){
        try{using(var signal=EventWaitHandle.OpenExisting(name)){return signal.Set();}}
        catch(WaitHandleCannotBeOpenedException){return false;}
    }
    Forms.NotifyIcon tray;
    Forms.ContextMenuStrip trayMenu;
    Forms.ToolStripMenuItem toggleItem;
    System.Drawing.Icon appIcon;
    HwndSource source;
    EventWaitHandle wake,removeRequest;
    RegisteredWaitHandle listener,removeListener;
    bool quit,inTray,concealed,sessionEnding;
    IntPtr ownerHandle,previousFocus;
    int hotId;
    readonly Dictionary<IntPtr,int> hidden=new Dictionary<IntPtr,int>();
    Process otherReader;
    Process startingMirror;
    DispatcherTimer hideGuard=new DispatcherTimer();
    IntPtr ReceiveHotKey(IntPtr h,int msg,IntPtr param,IntPtr data,ref bool handled){
        if(msg==HotMessage&&hotId!=0&&param.ToInt32()==hotId&&!quit){
            handled=true;
            if(keyEditor==null||!keyEditor.AcceptRegistered())ToggleAll();
        }
        return IntPtr.Zero;
    }
    void TraySetup(){
        ownerHandle=new WindowInteropHelper(win).Handle;
        source=HwndSource.FromHwnd(ownerHandle);source.AddHook(ReceiveHotKey);
        wake=new EventWaitHandle(false,EventResetMode.AutoReset,WakeName);
        listener=ThreadPool.RegisterWaitForSingleObject(wake,delegate(object o,bool timeout){
            if(!closed)win.Dispatcher.BeginInvoke((Action)ShowMain);
        },null,Timeout.Infinite,false);
        WatchUninstall();
        InitTrayMenu();
    }
    void WatchUninstall(){
        if(removeRequest==null&&Profile.Same(Installation.Active,Installation.Self)){
            // Only the registered installation handles Control Panel requests. Always ask in the UI.
            removeRequest=new EventWaitHandle(false,EventResetMode.AutoReset,RemoveName);
            removeListener=ThreadPool.RegisterWaitForSingleObject(removeRequest,delegate(object o,bool timeout){
                if(!closed)win.Dispatcher.BeginInvoke((Action)delegate{
                    if(closed||quit||removalOpen)return;
                    ShowMain();RequestRemoval();
                });
            },null,Timeout.Infinite,false);
        }
    }
    void CreateTrayMenu(){
        trayMenu=new Forms.ContextMenuStrip();
        trayMenu.Items.Add("",null,delegate{ShowMain();});
        toggleItem=new Forms.ToolStripMenuItem(L.T("Ui.Tray.HideWindows"));
        toggleItem.Click+=delegate{ToggleAll();};trayMenu.Items.Add(toggleItem);
        trayMenu.Items.Add("",null,delegate{ShowMain();ManualUpdate(true);});
        trayMenu.Items.Add("",null,delegate{ShowMain();if(CanOpenMainDialog())KeySettings();});
        trayMenu.Items.Add(new Forms.ToolStripSeparator());
        trayMenu.Items.Add("",null,delegate{StopAllAudio();SyncTools();});
        trayMenu.Items.Add("",null,delegate{ExitTray();});
    }
    void InitTrayMenu(){
        CreateTrayMenu();
        appIcon=System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
        tray=new Forms.NotifyIcon{Icon=appIcon,Text=L.T("Ui.Wizard.ProductName"),ContextMenuStrip=trayMenu,Visible=true};
        tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)ShowMain();};
        StartShortcuts();UpdateTray();
        hideGuard.Interval=TimeSpan.FromMilliseconds(120);
        hideGuard.Tick+=delegate{if(concealed)HideVisible();};
        win.Closing+=OnClosing;
        Application.Current.SessionEnding+=delegate{sessionEnding=true;};
        win.Closed+=delegate{DisposeTray();};
    }
    void DisposeTray(){
        if(hidden.Count!=0)Uncover(false);
        if(hotId!=0){UnregisterHotKey(ownerHandle,hotId);hotId=0;}
        if(source!=null)source.RemoveHook(ReceiveHotKey);
        if(listener!=null)listener.Unregister(null);
        if(wake!=null)wake.Dispose();
        if(removeListener!=null)removeListener.Unregister(null);
        if(removeRequest!=null)removeRequest.Dispose();
        hideGuard.Stop();
        if(tray!=null){tray.Visible=false;tray.Dispose();}
        if(trayMenu!=null)trayMenu.Dispose();
        if(appIcon!=null)appIcon.Dispose();
    }
    void UpdateTray(){
        if(tray==null)return;
        trayMenu.Items[0].Text=L.T("Ui.Tray.OpenApp");
        trayMenu.Items[2].Text=L.T("Ui.Tray.CheckForUpdates");
        trayMenu.Items[3].Text=L.T("Ui.Tray.SetHideShortcut");
        trayMenu.Items[5].Text=L.T("Ui.Sound.StopAll");
        trayMenu.Items[5].Visible=audio.Count>0;
        trayMenu.Items[6].Text=L.T("Ui.Tray.QuitApp");
        tray.Text=L.T("Ui.Tray.AppHideShortcut")+HotText;
        toggleItem.Text=(concealed?L.T("Ui.Tray.RestoreWindows"):L.T("Ui.Tray.HideWindows"))+(hotId==0?"":"     "+HotText);
    }
    void OnClosing(object sender,CancelEventArgs e){
        if(quit||sessionEnding||tray==null||!tray.Visible)return;
        if(removingAdb){e.Cancel=true;return;}
        e.Cancel=true;
        win.Dispatcher.BeginInvoke((Action)delegate{
            if(closed||quit)return;
            inTray=true;win.Hide();
            if(!busy&&!TransferPolling)poll.Stop();
        });
    }
    void ShowMain(){
        if(closed||quit)return;
        if(concealed)Uncover(true);
        bool minimized=win.WindowState==WindowState.Minimized;
        inTray=false;
        if(!win.IsVisible)win.Show();
        if(minimized)win.WindowState=WindowState.Normal;
        if(started&&!removingAdb){poll.Start();Refresh();}
        var dialog=win.OwnedWindows.Cast<Window>().LastOrDefault(w=>w.IsVisible);
        if(dialog!=null)dialog.Activate();else win.Activate();
    }
    void ExitTray(){
        if(quit||removingAdb)return;
        quit=true;
        CloseAllProjections();
        if(concealed)Uncover(false);
        Application.Current.Shutdown();
    }
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr wparam,IntPtr lparam);
    void CloseAllProjections(){
        StopAllAudio();
        if(startingMirror!=null)CloseProjection(startingMirror);
        foreach(var session in sessions.Values.ToArray())CloseProjection(session.Client);
    }
    void CloseProjection(Process p){
        try{
            var s=sessions.Values.FirstOrDefault(item=>item.Client==p);
            if(s!=null){
                s.Returning=true;
                EndGame(s);
                ReleaseFrame(s);
                if(p.HasExited)return;
                if(Belongs(s.Video,p.Id)&&PostMessage(s.Video,0x10,IntPtr.Zero,IntPtr.Zero))return;
            }
            if(p.HasExited)return;
            var h=hidden.FirstOrDefault(pair=>pair.Value==p.Id&&Belongs(pair.Key,p.Id)).Key;
            if(h!=IntPtr.Zero&&PostMessage(h,0x10,IntPtr.Zero,IntPtr.Zero)){hidden.Remove(h);return;}
            p.Refresh();p.CloseMainWindow();
        }catch(InvalidOperationException){}
    }
    static bool Belongs(IntPtr h,int pid){int actual;return h!=IntPtr.Zero&&GetWindowThreadProcessId(h,out actual)!=0&&actual==pid;}
    void Stash(IntPtr h,int pid){
        if(!Belongs(h,pid)||!IsWindowVisible(h)||IsIconic(h))return;
        hidden[h]=pid;
        if(pid==LocalPid)ShowWindow(h,0);else ShowWindowAsync(h,0);
    }
    void HideProjection(Process p){
        if(p==null)return;
        try{if(!p.HasExited&&!hidden.ContainsValue(p.Id)){p.Refresh();Stash(p.MainWindowHandle,p.Id);}}catch(InvalidOperationException){}
    }
    void HideVisible(){
        foreach(var s in sessions.Values){
            s.ReleasePointer();
            if(s.Game!=null)s.Game.Hide();
            if(s.Frame!=null){
                s.Frame.DismissMenu();
                Stash(s.Frame.Handle,LocalPid);
            }else HideProjection(s.Client);
        }
        // A starting SDL window is already off-screen. Hiding it here
        // would make Process.MainWindowHandle unavailable for attachment.
        HideProjection(otherReader);
        int pid=LocalPid;
        var dialogs=new List<IntPtr>();
        EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr h,IntPtr user){
            if(h!=ownerHandle&&IsWindowVisible(h)&&!IsIconic(h)){
                for(var parent=GetWindow(h,4);parent!=IntPtr.Zero;parent=GetWindow(parent,4)){
                    if(parent==ownerHandle){dialogs.Add(h);break;}
                    if(!Belongs(parent,pid))break;
                }
            }
            return true;
        },IntPtr.Zero);
        foreach(var d in dialogs)Stash(d,pid);
        if(!inTray)Stash(ownerHandle,pid);
    }
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr hwnd,uint command);
    void Uncover(bool focus){
        hideGuard.Stop();concealed=false;
        if(!quit&&hidden.ContainsKey(ownerHandle)&&!inTray&&Belongs(ownerHandle,hidden[ownerHandle]))ShowWindow(ownerHandle,8);
        var target=IntPtr.Zero;
        foreach(var pair in hidden){
            if(!Belongs(pair.Key,pair.Value))continue;
            if(pair.Key!=ownerHandle&&(!quit||pair.Value!=LocalPid))ShowWindowAsync(pair.Key,8);
            if(pair.Key==previousFocus)target=pair.Key;
        }
        hidden.Clear();UpdateTray();
        if(focus&&target!=IntPtr.Zero)SetForegroundWindow(target);
        if(started&&!inTray&&!quit&&!closed){poll.Start();SyncTools();CheckForeground();if(focus)Refresh();}
    }
    void ToggleAll(){
        if(concealed){Uncover(true);return;}
        previousFocus=GetForegroundWindow();HideVisible();
        if(hidden.Count==0 && startingMirror==null && !busy){ShowMain();return;}
        concealed=true;ClearTask();hideGuard.Start();if(!busy&&!TransferPolling)poll.Stop();UpdateTray();
    }
    void MirrorStarting(Process p){
        win.Dispatcher.Invoke((Action)delegate{startingMirror=p;});
    }
    void TrackMirror(Process p){
        startingMirror=null;
        var s=sessions.Values.FirstOrDefault(item=>item.Client==p);
        if(s!=null&&s.Returning)return;
        if(s!=null&&s.Frame!=null){
            if(concealed)Stash(s.Frame.Handle,LocalPid);
            else s.Frame.Activate();
        }else if(concealed)HideProjection(p);
        else {p.Refresh();FocusWindow(p);}
    }
}
