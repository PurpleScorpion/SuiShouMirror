using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.IO;
using System.Linq;

internal partial class Wizard {
    static int ShortcutCheck(){
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        var folder=Path.Combine(dir,"keys-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        memoryPath=Path.Combine(folder,"last-phone.txt");
        var w=new Wizard();Offscreen(w.win);
        w.ownerHandle=new WindowInteropHelper(w.win).Handle;
        const int other=0x5895;
        var global=new Shortcut(3,0x75); // Ctrl+Alt+F6
        var local=new Shortcut(0,0x76); // F7
        try{
            Assert(w.hideKey.Text=="Alt+Q"&&w.immersiveKey.Text=="F11","two defaults");
            foreach(var key in new[]{new Shortcut(0,65),new Shortcut(0,48),new Shortcut(0,112),new Shortcut(0,122),new Shortcut(0,101),
                new Shortcut(1,68),new Shortcut(4,114),new Shortcut(7,0x49),new Shortcut(6,0x24)}){
                Assert(key.Supported&&!key.Reserved&&key.Matches(KeyInterop.KeyFromVirtualKey((int)key.Vk),(ModifierKeys)key.Mods)&&
                    !key.Matches(KeyInterop.KeyFromVirtualKey((int)key.Vk),(ModifierKeys)(key.Mods^1)),"exact shortcut "+key.Text);
            }
            foreach(var bad in new[]{new Shortcut(0,119),new Shortcut(0,120),new Shortcut(1,115),new Shortcut(1,70),new Shortcut(1,79),
                new Shortcut(5,79),new Shortcut(1,80),new Shortcut(0,123),new Shortcut(0,27),new Shortcut(8,65),new Shortcut(0,16)})
                Assert(w.CheckShortcuts(bad,local)!=null&&w.CheckShortcuts(global,bad)!=null,"cannot override reserved keys "+bad.Vk);
            Assert(!Shortcut.KnownFile(new[]{"off","other data"})&&!Shortcut.KnownFile(new[]{"1,81","immersive=0,88","x"})&&
                Shortcut.KnownFile(new[]{"off"})&&Shortcut.KnownFile(new[]{"1,68"}),"uninstaller recognizes old profiles and rejects unrelated files");
            File.WriteAllText(ShortcutFile,"off");w.ReadKey();
            Assert(!w.hideKey.Enabled&&w.immersiveKey.Enabled&&w.immersiveKey.Text=="F11","legacy off only disables hide");
            File.WriteAllText(ShortcutFile,"1,68");w.ReadKey();
            Assert(w.hideKey.Text=="Alt+D"&&w.hideKey.Enabled&&w.immersiveKey.Text=="F11","legacy custom key migration");
            Assert(w.SaveShortcuts(global,local)==null&&w.hotId!=0,"save a combo and a single key together");
            Assert(!RegisterHotKey(w.ownerHandle,other,global.Mods|0x4000,global.Vk),"global shortcut stays registered");
            Assert(RegisterHotKey(w.ownerHandle,other,local.Mods|0x4000,local.Vk),"inactive mirror key is free for other applications");
            var previous=File.ReadAllText(ShortcutFile);
            Assert(w.SaveShortcuts(global,local)!=null&&File.ReadAllText(ShortcutFile)==previous,"external collision on local shortcut");
            Assert(w.SaveShortcuts(local,global)!=null&&File.ReadAllText(ShortcutFile)==previous,"external collision on global shortcut");
            UnregisterHotKey(w.ownerHandle,other);
            Assert(w.SaveShortcuts(global,global)!=null&&File.ReadAllText(ShortcutFile)==previous,"two identical enabled shortcuts rejected");
            Assert(w.SaveShortcuts(local,global)==null&&w.hideKey.Same(local)&&w.immersiveKey.Same(global),"swap keys directly");
            var restored=new Wizard();restored.ReadKey();
            Assert(restored.hideKey.Same(local)&&restored.immersiveKey.Same(global)&&Shortcut.KnownFile(File.ReadAllLines(ShortcutFile)),"restart and uninstall understand the dual settings");
            using(var locked=new FileStream(ShortcutFile,FileMode.Open,FileAccess.Read,FileShare.Read)){
                Assert(w.SaveShortcuts(global,local)!=null&&w.hideKey.Same(local)&&w.immersiveKey.Same(global),"write failure does not change either setting");
            }
            Assert(!RegisterHotKey(w.ownerHandle,other,0x4000,local.Vk),"previous registration survives write error");
            Assert(RegisterHotKey(w.ownerHandle,other,0x4000|global.Mods,global.Vk),"unsaved registration released");
            UnregisterHotKey(w.ownerHandle,other);
            Assert(Directory.GetFiles(folder).Length==1,"failed save leaves no staging file");
            var d=w.ShortcutDialog();Offscreen(d);
            Func<string,Button> button=name=>(Button)d.FindName(name);
            Action<string> click=name=>LocaleClick(button(name));
            Action<Key> press=k=>{
                var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(d),Environment.TickCount,k){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                d.RaiseEvent(e);
            };
            click("ImmersiveField");press(Key.F7);d.UpdateLayout();
            Assert(!button("SaveKeys").IsEnabled&&((TextBlock)d.FindName("Feedback")).Text.Contains("F7"),"duplicate explained before saving");
            Save((FrameworkElement)d.Content,"shortcut-conflict");
            click("ImmersiveField");press(Key.Escape);
            Assert(d.IsVisible&&!button("SaveKeys").IsEnabled,"Escape cancels recording without closing settings");
            click("ImmersiveField");press(Key.F8);
            Assert(!button("SaveKeys").IsEnabled,"protected mapping shortcut blocks save");
            click("ImmersiveField");press(Key.F6);
            Assert(button("SaveKeys").IsEnabled&&button("ImmersiveField").Content.ToString()=="F6","replacement resolves conflict");
            click("HideField");press(Key.D);
            Assert(((TextBlock)d.FindName("Feedback")).Text.Contains("D"),"single global letter shows typing warning");
            click("DefaultKeys");
            Assert(button("HideField").Content.ToString()=="Alt+Q"&&button("ImmersiveField").Content.ToString()=="F11"&&
                w.hideKey.Same(local)&&w.immersiveKey.Same(global),"reset previews both defaults before commit");
            click("CancelKeys");restored.ReadKey();
            Assert(!d.IsVisible&&w.keyEditor==null&&restored.hideKey.Same(local)&&restored.immersiveKey.Same(global),"Cancel after reset leaves previous preferences");
            d=w.ShortcutDialog();Offscreen(d);
            var disable=(ToggleButton)d.FindName("HideOn");
            disable.IsChecked=false;disable.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            click("ImmersiveField");press(Key.F7);click("SaveKeys");restored.ReadKey();
            Assert(!w.hideKey.Enabled&&w.hotId==0&&!restored.hideKey.Enabled&&restored.immersiveKey.Same(local)&&restored.immersiveKey.Enabled,
                "disabled action may share a key without stealing the active key");
            Assert(w.SaveShortcuts(global,local.Switch(false))==null,"independently disable immersive shortcut");
            restored.ReadKey();Assert(restored.hideKey.Enabled&&!restored.immersiveKey.Enabled&&restored.immersiveKey.Text=="F7","remember disabled immersive key");
            d=w.ShortcutDialog();Offscreen(d);click("DefaultKeys");
            if(button("SaveKeys").IsEnabled){
                click("SaveKeys");restored.ReadKey();
                Assert(restored.hideKey.Text=="Alt+Q"&&restored.hideKey.Enabled&&restored.immersiveKey.Text=="F11"&&restored.immersiveKey.Enabled,"restore defaults re-enables both and persists");
            }else{
                Assert(w.CheckShortcuts(Shortcut.HideDefault,Shortcut.ImmersiveDefault)!=null,"another running copy keeps its default shortcut");
                d.Close();
            }
            w.DisposeTray();w.hotId=1;w.hideKey=Shortcut.HideDefault;w.immersiveKey=Shortcut.ImmersiveDefault;
            foreach(string code in new[]{"zh-CN","en"}){
                L.Select(code);
                d=w.ShortcutDialog();Offscreen(d);
                Assert(d.WindowStyle==WindowStyle.None&&((ScrollViewer)d.FindName("SettingsScroll")).ScrollableHeight==0,code+" shortcut dialog fits");
                Save((FrameworkElement)d.Content,"shortcuts-"+code);
                click("ImmersiveField");w.keyEditor.Record(new Shortcut(7,0x22));d.UpdateLayout();
                Assert(button("ImmersiveField").Content.ToString()=="Ctrl+Alt+Shift+PgDn",code+" long combination");
                Save((FrameworkElement)d.Content,"shortcut-long-"+code);
                d.Close();
            }
            w.hotId=0;
            return 0;
        }finally{
            UnregisterHotKey(w.ownerHandle,other);
            if(w.hotId!=0)UnregisterHotKey(w.ownerHandle,w.hotId);
            w.win.Close();
        }
    }
}
