using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Automation;

internal partial class Wizard {
    // Recheck the actual display when Back is pressed. Never send a stale
    // request to a different window after an app or page transition.
    async Task<bool> NavigateDisplay(Projection session,IntPtr owner,int key,Func<bool> cancelled,bool protectedPage){
        if(session.Navigating||!CurrentSession(session)||session.Game!=null||session.Returning||concealed||
            !session.Control||!Array.Exists(Navigation.Keys(session.Independent),k=>k==key)||
            (session.Independent&&session.DisplayId<=0))return false;
        session.Navigating=true;
        try{
            if(session.Independent){
                var focus=await Task.Run(()=>Foreground.Read(session.Device,protectedPage));
                var main=focus.At(0);
                var target=focus.At(session.DisplayId);
                if(target==null||target.Policy!=DetachPolicy.Allowed||(main!=null&&main.Package==session.Detached.Package))return false;
                if(protectedPage&&(!focus.Protected(session.DisplayId)||!session.Detached.Same(target)))return false;
            }
            if(cancelled()||quit||closed||concealed||!CurrentSession(session)||session.Returning||session.Game!=null||
                session.Protected!=protectedPage||!Belongs(owner,session.Client.Id))return false;
            return await Task.Run(()=>Bridge.ForPhone(session.Device,"input -d "+session.DisplayId+" keyevent "+key).Length==0);
        }catch(Exception){return false;}
        finally{session.Navigating=false;}
    }
    static class Navigation {
        internal static int[] Keys(bool detached){return detached?new[]{4}:new[]{187,3,4};}
        internal static string KeyLabel(int key){
            return L.T(key==187?"Ui.Nav.Recents":key==3?"Ui.Nav.Home":"Ui.Nav.Back");
        }
    }

    sealed partial class MirrorWindow {
        internal readonly UniformGrid Buttons;
        bool navigating;
        internal bool HasDock {get{return !session.Independent&&session.Control&&session.Game==null&&showNav;}}
        internal bool BackInTitle {get{return session.Independent&&Buttons.Visibility==Visibility.Visible;}}
        internal void SetNavigation(bool enabled){
            if(disposed||session.Independent||!session.Control)return;
            showNav=enabled;Sync();
        }
        void CreateNavigation(){
            if(!session.Control)return;
            if(session.Independent)Buttons.Visibility=Visibility.Visible;
            foreach(int code in Navigation.Keys(session.Independent)){
                int key=code;
                var icon=new Path{StrokeThickness=1.55,Data=Geometry.Parse(
                    key==187?"M1 2 H14 M1 7 H14 M1 12 H14":key==3?"M7 1 A6 6 0 1 1 6.99 1 Z":"M10 1 L4 7 L10 13")};
                var button=new Button{Tag=key,Content=icon,Margin=new Thickness(2,1,2,1),
                    HorizontalContentAlignment=HorizontalAlignment.Center};
                button.Click+=delegate{Invoke(key);};
                Buttons.Children.Add(button);
            }
        }
        void LabelNavigation(){
            foreach(Button button in Buttons.Children){
                string label=Navigation.KeyLabel((int)button.Tag);
                AutomationProperties.SetName(button,label);
                button.ToolTip=label;
            }
        }
        async void Invoke(int key){
            if(disposed||navigating||session.Navigating||!app.CurrentSession(session))return;
            navigating=true;
            bool ok=await app.NavigateDisplay(session,video,key,()=>disposed,session.Protected);
            navigating=false;
            if(disposed)return;
            if(!ok){
                ShowHint(L.T("Ui.Nav.Blocked"));
                if(!app.busy&&app.page==3)app.Note(L.T("Ui.Dock.Permission"));
            }
            app.CheckForeground();
        }
    }
}
