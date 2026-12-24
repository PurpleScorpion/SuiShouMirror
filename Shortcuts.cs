using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

// Win32 MOD_ALT, MOD_CONTROL and MOD_SHIFT have the same values as ModifierKeys.
internal struct Shortcut {
    internal readonly uint Mods,Vk;
    internal readonly bool Enabled;
    internal static readonly Shortcut HideDefault=new Shortcut(1,0x51);
    internal static readonly Shortcut ImmersiveDefault=new Shortcut(0,0x7A);
    internal Shortcut(uint mods,uint vk,bool enabled=true){Mods=mods;Vk=vk;Enabled=enabled;}
    internal Shortcut Switch(bool on){return new Shortcut(Mods,Vk,on);}
    internal bool Same(Shortcut other){return Mods==other.Mods&&Vk==other.Vk;}
    internal bool Matches(Key key,ModifierKeys mods){
        return Enabled&&(uint)mods==Mods&&(uint)KeyInterop.VirtualKeyFromKey(key)==Vk;
    }
    internal bool Character {get{return (Vk>=65&&Vk<=90)||(Vk>=48&&Vk<=57)||(Vk>=96&&Vk<=105);}}
    internal bool Supported {get{return Mods<8&&(Character||(Vk>=112&&Vk<=122)||Vk==45||Vk==35||Vk==36||Vk==33||Vk==34);}}
    internal bool Reserved {get{
        // F8/F9 control mappings. Alt+F controls the frame. Keep panel power and Alt+F4 intact.
        return Mods==0&&(Vk==119||Vk==120)||
            (Mods&1)!=0&&(Vk==115||Vk==79||Vk==80)||Mods==1&&Vk==70;
    }}
    internal string Text {get{
        string key=Vk>=112?"F"+(Vk-111):Vk>=96?"Num"+(Vk-96):Vk==45?"Ins":Vk==35?"End":Vk==36?"Home":
            Vk==33?"PgUp":Vk==34?"PgDn":((char)Vk).ToString();
        return ((Mods&2)!=0?"Ctrl+":"")+((Mods&1)!=0?"Alt+":"")+((Mods&4)!=0?"Shift+":"")+key;
    }}
    internal string Encode(){return (Enabled?"":"off,")+Mods+","+Vk;}
    static bool Decode(string value,Shortcut fallback,out Shortcut result){
        result=fallback;
        if(value=="off"){result=fallback.Switch(false);return true;}
        bool enabled=!value.StartsWith("off,",StringComparison.Ordinal);
        var parts=(enabled?value:value.Substring(4)).Split(',');
        uint mods,key;
        if(parts.Length!=2||!uint.TryParse(parts[0],NumberStyles.None,CultureInfo.InvariantCulture,out mods)||
            !uint.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out key))return false;
        var chord=new Shortcut(mods,key,enabled);
        if(!chord.Supported||chord.Encode()!=value)return false;
        result=chord;return true;
    }
    internal static bool Read(string[] lines,out Shortcut hide,out Shortcut view){
        hide=HideDefault;view=ImmersiveDefault;
        if(lines.Length<1||lines.Length>2||!Decode(lines[0],HideDefault,out hide))return false;
        if(lines.Length==1)return true; // Through v1.21.6 only the global key was stored.
        const string prefix="immersive=";
        return lines[1].StartsWith(prefix,StringComparison.Ordinal)&&Decode(lines[1].Substring(prefix.Length),ImmersiveDefault,out view);
    }
    internal static bool KnownFile(string[] lines){
        Shortcut hide,view;
        return Read(lines,out hide,out view);
    }
}

internal partial class Wizard {
    Shortcut hideKey=Shortcut.HideDefault,immersiveKey=Shortcut.ImmersiveDefault;
    string HotText {get{return hotId!=0?hideKey.Text:hideKey.Enabled?L.T("Ui.Tray.KeyConflict"):L.T("Ui.Tray.NotSet");}}
    string ImmersiveText {get{return immersiveKey.Enabled?immersiveKey.Text:L.T("Ui.Tray.NotSet");}}
    static string ShortcutFile {get{return Path.Combine(Path.GetDirectoryName(memoryPath),"hotkey.txt");}}
    void ReadKey(){
        try{
            Shortcut hide,view;
            if(!File.Exists(ShortcutFile)||new FileInfo(ShortcutFile).Length>512||
                !Shortcut.Read(File.ReadAllLines(ShortcutFile),out hide,out view))return;
            hideKey=hide;immersiveKey=view;
            // A manually edited file must not steal the phone power or mapping controls.
            if(view.Reserved||hide.Enabled&&view.Same(hide))immersiveKey=view.Switch(false);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void StartShortcuts(){
        ReadKey();
        if(hideKey.Enabled&&!hideKey.Reserved&&RegisterHotKey(ownerHandle,0x5371,hideKey.Mods|0x4000,hideKey.Vk))hotId=0x5371;
    }
    static void WriteShortcuts(Shortcut hide,Shortcut view){
        string path=ShortcutFile;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllLines(temp,new[]{hide.Encode(),"immersive="+view.Encode()});
            if(File.Exists(path)){Profile.Plain(path);File.Replace(temp,path,null);}
            else File.Move(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    bool Available(Shortcut key){
        if(!key.Enabled||hotId!=0&&key.Same(hideKey))return true;
        // A foreground frame already owns this exact chord. Other apps' registrations are never removed.
        if(key.Same(immersiveKey)&&sessions.Values.Any(s=>s.Frame!=null&&s.Frame.OwnsImmersion))return true;
        const int probe=0x5373;
        if(!RegisterHotKey(ownerHandle,probe,key.Mods|0x4000,key.Vk))return false;
        UnregisterHotKey(ownerHandle,probe);
        return true;
    }
    static string MappedShortcut(Shortcut key,GameLayout layout){
        if(!key.Enabled||key.Mods!=0||!key.Character)return null;
        string button=KeyInterop.KeyFromVirtualKey((int)key.Vk).ToString();
        return GameLayout.Options.Contains(button)&&!layout.Free(button)?L.F("Ui.Keys.Mapped",key.Text,layout.DisplayName):null;
    }
    string CheckShortcuts(Shortcut hide,Shortcut view){
        if(hide.Enabled&&view.Enabled&&hide.Same(view))return L.F("Ui.Keys.Duplicate",hide.Text);
        foreach(var key in new[]{hide,view}){
            if(!key.Enabled)continue;
            if(!key.Supported)return L.T("Ui.Keys.Unsupported");
            if(key.Reserved)return L.F("Ui.Keys.Reserved",key.Text);
            foreach(var session in sessions.Values){
                if(session.Game==null)continue;
                var mapped=MappedShortcut(key,session.Game.Layout);
                if(mapped!=null)return mapped;
            }
            if(!Available(key))return L.F("Ui.Keys.Occupied",key.Text);
        }
        return null;
    }
    string SaveShortcuts(Shortcut hide,Shortcut view){
        string issue=CheckShortcuts(hide,view);
        if(issue!=null)return issue;
        bool same=hide.Enabled&&hotId!=0&&hide.Same(hideKey);
        int next=hide.Enabled?(same?hotId:(hotId==0x5371?0x5372:0x5371)):0;
        // Move the active window's shortcut to the global slot during a swap, then rebind on success or failure.
        foreach(var s in sessions.Values)if(s.Frame!=null)s.Frame.PauseShortcuts();
        try{
            if(hide.Enabled&&!same&&!RegisterHotKey(ownerHandle,next,hide.Mods|0x4000,hide.Vk))return L.F("Ui.Keys.Occupied",hide.Text);
            try{WriteShortcuts(hide,view);}
            catch(Exception){
                if(!same&&next!=0)UnregisterHotKey(ownerHandle,next);
                return L.T("Ui.Tray.CouldntSaveChangesThePreviousShortcut");
            }
            if(!same&&hotId!=0)UnregisterHotKey(ownerHandle,hotId);
            hotId=next;hideKey=hide;immersiveKey=view;
            UpdateTray();
            return null;
        }finally{
            foreach(var s in sessions.Values)if(s.Frame!=null)s.Frame.ResumeShortcuts();
        }
    }

    ShortcutEditor keyEditor;
    void KeySettings(){
        if(keyEditor!=null){keyEditor.View.Activate();return;}
        ShortcutDialog().ShowDialog();
    }
    Window ShortcutDialog(){
        keyEditor=new ShortcutEditor(this);
        keyEditor.View.Closed+=delegate{keyEditor=null;};
        return keyEditor.View;
    }
    sealed class ShortcutEditor {
        internal readonly Window View;
        readonly Wizard app;
        readonly Shortcut[] keys;
        readonly Button[] fields;
        readonly ToggleButton[] switches;
        readonly Button save;
        readonly TextBlock feedback;
        int recording=-1;
        T Find<T>(string name)where T:class{return (T)View.FindName(name);}
        internal ShortcutEditor(Wizard owner){
            app=owner;
            using(var stream=Bridge.Resource("shortcuts.xaml"))View=L.Load(stream);
            View.Owner=owner.win;
            View.Resources[typeof(Button)]=owner.win.Resources[typeof(Button)];
            View.MaxHeight=SystemParameters.WorkArea.Height;View.MaxWidth=SystemParameters.WorkArea.Width;
            SetupButtonFocus(View);
            keys=new[]{owner.hideKey,owner.immersiveKey};
            fields=new[]{Find<Button>("HideField"),Find<Button>("ImmersiveField")};
            switches=new[]{Find<ToggleButton>("HideOn"),Find<ToggleButton>("ImmersiveOn")};
            save=Find<Button>("SaveKeys");feedback=Find<TextBlock>("Feedback");
            Find<Grid>("Drag").MouseLeftButtonDown+=delegate{
                if(Mouse.LeftButton==MouseButtonState.Pressed)View.DragMove();
            };
            Find<Button>("CloseKeys").Click+=delegate{View.Close();};
            Find<Button>("CancelKeys").Click+=delegate{View.Close();};
            Find<Button>("DefaultKeys").Click+=delegate{
                keys[0]=Shortcut.HideDefault;keys[1]=Shortcut.ImmersiveDefault;
                recording=-1;Render();
            };
            save.Click+=delegate{
                if(recording>=0)return;
                string problem=app.SaveShortcuts(keys[0],keys[1]);
                if(problem==null)View.Close();
                else Feedback(problem,true);
            };
            for(int i=0;i<keys.Length;i++){
                int index=i;
                fields[i].Click+=delegate{
                    recording=recording==index?-1:index;
                    fields[index].Focus();Render();
                };
                fields[i].LostKeyboardFocus+=delegate{
                    if(recording==index){recording=-1;Render();}
                };
                switches[i].Click+=delegate{
                    keys[index]=keys[index].Switch(switches[index].IsChecked==true);
                    recording=-1;Render();
                };
            }
            View.PreviewKeyDown+=KeyDown;
            // Another window may consume the press for a registered system-wide shortcut.
            // If only the key-up is delivered, probe that chord while recording is armed.
            View.PreviewKeyUp+=delegate(object sender,KeyEventArgs e){
                if(recording<0)return;
                var key=e.Key==Key.System?e.SystemKey:e.Key;
                var released=new Shortcut((uint)Keyboard.Modifiers,(uint)KeyInterop.VirtualKeyFromKey(key));
                if(released.Supported&&!app.Available(released)){e.Handled=true;Record(released);}
            };
            View.Deactivated+=delegate{if(recording>=0){recording=-1;Render();}};
            Render();
        }
        void Feedback(string text,bool warning){
            feedback.Text=text;
            feedback.Foreground=C(warning?"A54722":"416762");
        }
        void Render(){
            for(int i=0;i<keys.Length;i++){
                var key=keys[i];bool active=recording==i;
                string name=L.T(i==0?"Ui.Tray.HideShortcut":"Ui.Keys.Immersive");
                switches[i].IsChecked=key.Enabled;
                AutomationProperties.SetName(switches[i],name);
                string label=active?L.T("Ui.Keys.Listening"):key.Text;
                fields[i].Content=label;
                fields[i].Background=C(active?"08796B":key.Enabled?"E6F5F0":"EEF2F2");
                fields[i].Foreground=C(active?"FFFFFF":key.Enabled?"086659":"6A7D7C");
                AutomationProperties.SetName(fields[i],name+" · "+label);
            }
            string problem=recording<0?app.CheckShortcuts(keys[0],keys[1]):null;
            save.IsEnabled=problem==null&&recording<0;
            if(problem!=null){Feedback(problem,true);return;}
            if(recording>=0){Feedback(L.T("Ui.Keys.Escape"),false);return;}
            if(keys[0].Enabled&&keys[0].Character&&(keys[0].Mods&3)==0){
                Feedback(L.F("Ui.Keys.TypingWarning",keys[0].Text),true);return;
            }
            Feedback(L.T("Ui.Keys.Supported"),false);
        }
        // WM_HOTKEY is delivered to the main window even while a capture field owns focus.
        internal bool AcceptRegistered(){
            if(recording<0||!View.IsActive)return false;
            Record(app.hideKey);return true;
        }
        internal void Record(Shortcut key){
            if(recording<0)return;
            if(!key.Supported){
                Feedback(L.T("Ui.Keys.Unsupported"),true);return;
            }
            keys[recording]=key.Switch(true);
            recording=-1;Render();
        }
        void KeyDown(object sender,KeyEventArgs e){
            var k=e.Key==Key.System?e.SystemKey:e.Key;
            if(k==Key.Escape){
                e.Handled=true;
                if(e.IsRepeat)return;
                if(recording<0)View.Close();else{recording=-1;Render();}
                return;
            }
            if(recording<0||k==Key.Tab)return;
            e.Handled=true;
            if(e.IsRepeat||k==Key.LeftCtrl||k==Key.RightCtrl||k==Key.LeftAlt||k==Key.RightAlt||
                k==Key.LeftShift||k==Key.RightShift||k==Key.LWin||k==Key.RWin)return;
            Record(new Shortcut((uint)Keyboard.Modifiers,(uint)KeyInterop.VirtualKeyFromKey(k)));
        }
    }
}
