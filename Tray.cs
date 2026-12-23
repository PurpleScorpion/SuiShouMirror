using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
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
    uint hotMods=1,hotVk=0x51;
    bool configured=true;
    static string ShortcutFile { get{return Path.Combine(Path.GetDirectoryName(memoryPath),"hotkey.txt");} }
    readonly Dictionary<IntPtr,int> hidden=new Dictionary<IntPtr,int>();
    Process otherReader;
    Process startingMirror;
    DispatcherTimer hideGuard=new DispatcherTimer();
    string HotText {get{return hotId!=0?FormatKey(hotMods,hotVk):configured?L.T("Ui.Tray.KeyConflict"):L.T("Ui.Tray.NotSet");}}
    static string FormatKey(uint m,uint vk){
        return ((m&2)!=0?"Ctrl+":"")+((m&1)!=0?"Alt+":"")+((m&4)!=0?"Shift+":"")+
            (vk>=0x70?"F"+(vk-0x6F):((char)vk).ToString());
    }
    static bool Allowed(uint m,uint k){
        return m<8&&(m&3)!=0&&((k>=65&&k<=90)||(k>=48&&k<=57)||(k>=112&&k<=122)) &&
            !(k==115 && (m&1)!=0);
    }
    void ReadKey(){
        try{
            string entry=File.ReadAllText(ShortcutFile).Trim();
            if(entry=="off"){configured=false;return;}
            var parts=entry.Split(',');uint m,k;
            if(parts.Length==2&&uint.TryParse(parts[0],out m)&&uint.TryParse(parts[1],out k)&&Allowed(m,k)){hotMods=m;hotVk=k;}
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    bool ApplyKey(uint mods,uint key,bool enabled,bool persist){
        bool same=enabled&&hotId!=0&&mods==hotMods&&key==hotVk;
        int newId=enabled?(same?hotId:(hotId==0x5371?0x5372:0x5371)):0;
        if(enabled&&!same&&(!Allowed(mods,key)||!RegisterHotKey(ownerHandle,newId,mods|0x4000,key)))return false;
        if(persist){
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(ShortcutFile));
                File.WriteAllText(ShortcutFile,enabled?mods+","+key:"off");
            }catch{
                if(!same&&newId!=0)UnregisterHotKey(ownerHandle,newId);
                throw;
            }
        }
        if(!same&&hotId!=0)UnregisterHotKey(ownerHandle,hotId);
        hotId=newId;hotMods=mods;hotVk=key;configured=enabled;UpdateTray();return true;
    }
    IntPtr ReceiveHotKey(IntPtr h,int msg,IntPtr param,IntPtr data,ref bool handled){
        if(msg==HotMessage&&hotId!=0&&param.ToInt32()==hotId&&!quit){
            handled=true;
            if(shortcutInput!=null&&shortcutInput.IsKeyboardFocused&&useExistingKey!=null)useExistingKey();
            else ToggleAll();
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
        trayMenu.Items.Add("",null,delegate{ShowMain();if(win.IsEnabled&&win.OwnedWindows.Count==0)KeySettings();});
        trayMenu.Items.Add(new Forms.ToolStripSeparator());
        trayMenu.Items.Add("",null,delegate{ExitTray();});
    }
    void InitTrayMenu(){
        CreateTrayMenu();
        appIcon=System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
        tray=new Forms.NotifyIcon{Icon=appIcon,Text=L.T("Ui.Wizard.ProductName"),ContextMenuStrip=trayMenu,Visible=true};
        tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)ShowMain();};
        ReadKey();ApplyKey(hotMods,hotVk,configured,false);UpdateTray();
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
        trayMenu.Items[5].Text=L.T("Ui.Tray.QuitApp");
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
        if(startingMirror!=null)CloseProjection(startingMirror);
        foreach(var session in sessions.Values){EndGame(session);CloseProjection(session.Client);}
    }
    void CloseProjection(Process p){
        try{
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
        foreach(var s in sessions.Values){if(s.Game!=null)s.Game.Hide();HideProjection(s.Client);}
        HideProjection(startingMirror);HideProjection(otherReader);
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
        if(started&&!inTray&&!quit&&!closed){poll.Start();if(focus)Refresh();}
    }
    void ToggleAll(){
        if(concealed){Uncover(true);return;}
        previousFocus=GetForegroundWindow();HideVisible();
        if(hidden.Count==0 && startingMirror==null && !busy){ShowMain();return;}
        concealed=true;hideGuard.Start();if(!busy&&!TransferPolling)poll.Stop();UpdateTray();
    }
    void MirrorStarting(Process p){
        win.Dispatcher.Invoke((Action)delegate{startingMirror=p;if(concealed)HideProjection(p);});
    }
    void TrackMirror(Process p){
        startingMirror=null;
        if(concealed)HideProjection(p);else {p.Refresh();FocusWindow(p);}
    }
    TextBox shortcutInput;
    Action useExistingKey;
    void KeySettings(){
        if(shortcutInput!=null)return;
        var dlg=ShortcutDialog();
        try{dlg.ShowDialog();}finally{shortcutInput=null;useExistingKey=null;}
    }
    Window ShortcutDialog(){
        var dlg=new Window{Owner=win,Title=L.T("Ui.Tray.AppHideShortcut2"),Width=500,MaxHeight=SystemParameters.WorkArea.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,Background=Brushes.White,FontFamily=win.FontFamily,ShowInTaskbar=false};
        var s=new StackPanel{Margin=new Thickness(25,21,25,21)};
        s.Resources[typeof(Button)]=win.Resources[typeof(Button)];
        SetupButtonFocus(dlg);
        s.Children.Add(Txt(L.T("Ui.Tray.HideShortcut"),23,"143936",true));
        Action<string> hint=msg=>{var t=Txt(msg,14,"405F5B");t.TextWrapping=TextWrapping.Wrap;t.Margin=new Thickness(0,7,0,10);s.Children.Add(t);};
        hint(L.T("Ui.Tray.PressOnceToHideTheApp"));
        uint mods=hotMods,key=hotVk;
        var field=new TextBox{Text=FormatKey(mods,key),IsReadOnly=true,IsReadOnlyCaretVisible=false,FontSize=22,FontWeight=FontWeights.Bold,Foreground=C("066F62"),Background=C("EFF8F5"),HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,BorderBrush=C("69BDAF"),Height=62};
        shortcutInput=field;
        System.Windows.Automation.AutomationProperties.SetName(field,L.T("Ui.Tray.PressANewKeyCombination"));
        s.Children.Add(field);
        hint(L.T("Ui.Tray.ClickTheBoxAbovePressCtrl"));
        var feedback=Txt(configured&&hotId==0?L.T("Ui.Tray.ThePreviousShortcutIsInUse"):L.T("Ui.Tray.ClosingTheMainWindowSendsIt"),13,configured&&hotId==0?"AD4221":"45655E");
        feedback.TextWrapping=TextWrapping.Wrap;feedback.Margin=new Thickness(0,2,0,17);s.Children.Add(feedback);
        useExistingKey=delegate{mods=hotMods;key=hotVk;field.Text=FormatKey(mods,key);feedback.Text=L.T("Ui.Tray.ShortcutActive");};
        field.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            var k=e.Key==Key.System?e.SystemKey:e.Key;
            if(k==Key.Tab||k==Key.Escape||k==Key.Return)return;
            e.Handled=true;
            if(k==Key.LeftCtrl||k==Key.RightCtrl||k==Key.LeftAlt||k==Key.RightAlt||k==Key.LeftShift||k==Key.RightShift)return;
            uint m=(uint)Keyboard.Modifiers,v=(uint)KeyInterop.VirtualKeyFromKey(k);
            if(!Allowed(m,v)){feedback.Text=L.T("Ui.Tray.UseCtrlOrAltWithA");return;}
            mods=m;key=v;field.Text=FormatKey(m,v);feedback.Text=L.T("Ui.Tray.ChangesTakeEffectWhenYouSave");
        };
        var actions=new DockPanel();
        Action<bool> save=enable=>{
            try{
                if(!ApplyKey(mods,key,enable,true)){feedback.Foreground=C("A64521");feedback.Text=L.T("Ui.Tray.ShortcutInUseTheOldSetting");return;}
                dlg.Close();
            }catch(Exception){feedback.Text=L.T("Ui.Tray.CouldntSaveChangesThePreviousShortcut");}
        };
        actions.Children.Add(Btn(L.T("Ui.Tray.DisableShortcut"),()=>save(false)));
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var cancel=Btn(L.T("Ui.Tray.Cancel"),()=>dlg.Close());cancel.IsCancel=true;cancel.Margin=new Thickness(0,0,10,0);row.Children.Add(cancel);
        var ok=Btn(L.T("Ui.Tray.Save"),()=>save(true),true);ok.IsDefault=true;row.Children.Add(ok);
        actions.Children.Add(row);s.Children.Add(actions);
        dlg.Content=new ScrollViewer{Content=s,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        dlg.ContentRendered+=delegate{field.Focus();};
        return dlg;
    }
}
