using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

internal partial class Wizard {
    sealed partial class MirrorWindow {
        int theme; // per window: system, light, dark
        bool dark;
        string heading,model;
        DateTime closedOnMore;
        readonly Button[] themeButtons=new Button[3];
        Button immersion,pin,power,navigation;
        internal bool MenuOpen {get{return options.IsOpen;}}
        void BuildTools(){
            var caption=Part<Grid>("Caption");
            caption.SizeChanged+=delegate{
                bool compact=caption.ActualWidth<87;
                Part<Border>("Badge").Visibility=compact?Visibility.Collapsed:Visibility.Visible;
                Part<TextBlock>("Heading").MaxWidth=Math.Max(1,caption.ActualWidth-(compact?2:27));
            };
            if(session.Independent){
                caption.Margin=new Thickness(3,0,0,0);
                var link=AppLink.All.FirstOrDefault(item=>item.Package==session.Detached.Package);
                if(link!=null){
                    string icon=link.Key=="Genshin"?(link.Package=="com.miHoYo.GenshinImpact"?"genshin":"genshin-cn"):link.Key.ToLowerInvariant();
                    var badge=Part<Border>("Badge");
                    badge.Child=null;window.Icon=app.View(icon);
                    badge.Background=new ImageBrush(window.Icon){Stretch=Stretch.Uniform};
                }
            }
            var actions=Part<StackPanel>("Actions");
            head.SizeChanged+=delegate{
                double width=head.ActualWidth<320?26:32;
                foreach(Button button in actions.Children)button.Width=width;
            };
            pin=Part<Button>("Pin");
            pin.Click+=delegate{
                DismissMenu();
                if(!disposed)app.SetPin(session,session.PhoneId);
                FocusVideoSoon();
            };
            var more=Part<Button>("More");
            // Let Alt+F4 and the native caption buttons close only this host.
            Part<Button>("Dismiss").Click+=delegate{RequestClose();};
            Part<Button>("Min").Click+=delegate{window.WindowState=WindowState.Minimized;};
            Part<Button>("Max").Click+=delegate{ToggleZoom();};
            more.Click+=delegate{
                if(MenuOpen||DateTime.UtcNow<closedOnMore){DismissMenu();return;}
                OpenMenu();
            };
            options.CustomPopupPlacementCallback=delegate(Size menu,Size target,Point offset){
                return new[]{new CustomPopupPlacement(new Point(target.Width-menu.Width+4,target.Height-3),PopupPrimaryAxis.Horizontal)};
            };
            options.Closed+=delegate{
                if(more.IsMouseOver)closedOnMore=DateTime.UtcNow.AddMilliseconds(170);
                more.Background=Brushes.Transparent;
                if(!disposed){Sync();FocusVideoSoon();}
            };
            options.Opened+=delegate{more.Background=Paint("FrameHover");};
            var choices=Part<StackPanel>("Choices");
            choices.PreviewKeyDown+=OnKey;
            immersion=Choice("M2 7 V2 H7 M11 2 H16 V7 M16 11 V16 H11 M7 16 H2 V11",ToggleImmersive);
            if(session.Control&&!session.Independent){
                power=Choice("M5 1 H13 Q15 1 15 3 V15 Q15 17 13 17 H5 Q3 17 3 15 V3 Q3 1 5 1 M8 14 H10 M9 4 A4 4 0 0 0 12 10 A3.4 3.4 0 1 1 9 4",()=>app.SwitchScreen(session));
                navigation=Choice("M2 4 H16 M2 9 H16 M2 14 H16",()=>SetNavigation(!showNav));
            }
            var divider=new Border{Height=1,Margin=new Thickness(7,4,7,7)};
            divider.SetResourceReference(Border.BackgroundProperty,"FrameLine");
            choices.Children.Add(divider);
            var row=new UniformGrid{Rows=1,Margin=new Thickness(2,0,2,2)};
            for(int index=0;index<themeButtons.Length;index++){
                int value=index;
                var button=new Button{Height=29,FontSize=11.5,Margin=new Thickness(1,0,1,0),Focusable=true,
                    HorizontalContentAlignment=HorizontalAlignment.Center};
                button.Click+=delegate{theme=value;ApplyTheme();DismissMenu();};
                themeButtons[index]=button;
                row.Children.Add(button);
            }
            choices.Children.Add(row);
        }
        void OpenMenu(){
            if(disposed||app.concealed||!Connected)return;
            if(immersive){peekTop=true;keepTop=DateTime.UtcNow.AddMilliseconds(320);}
            ClearHint();Sync();UpdateMenu();options.IsOpen=true;
        }
        internal void DismissMenu(){if(options.IsOpen)options.IsOpen=false;}
        Button Choice(string data,Action click){
            var grid=new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(25)});
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var path=new Path{Data=Geometry.Parse(data),HorizontalAlignment=HorizontalAlignment.Left,StrokeThickness=1.4,Margin=new Thickness(2,0,0,0)};
            var text=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            var status=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,0,0),FontSize=12,FontWeight=FontWeights.SemiBold};
            Grid.SetColumn(text,1);Grid.SetColumn(status,2);
            grid.Children.Add(path);grid.Children.Add(text);grid.Children.Add(status);
            var b=new Button{Content=grid,Height=35,Padding=new Thickness(9,0,10,0),FontSize=13,Focusable=true,
                HorizontalContentAlignment=HorizontalAlignment.Stretch};
            b.Click+=delegate{DismissMenu();if(!disposed&&app.CurrentSession(session)&&!session.Returning)click();};
            Part<StackPanel>("Choices").Children.Add(b);
            return b;
        }
        void ChoiceText(Button button,string text,bool check,string key=null){
            var grid=(Grid)button.Content;
            ((TextBlock)grid.Children[1]).Text=text;
            var mark=(TextBlock)grid.Children[2];
            mark.Text=key??(check?"✓":"");
            mark.Foreground=Paint(key==null?"FrameAccent":"FrameMuted");
            AutomationProperties.SetName(button,text);
            AutomationProperties.SetItemStatus(button,check?L.T("Ui.Frame.Checked"):"");
        }
        internal void RefreshPin(){
            if(disposed||pin==null)return;
            bool on=IsPinned(hwnd);
            var label=L.T(on?"Ui.Frame.Unpin":"Ui.Frame.Pin");
            pin.ToolTip=label;
            AutomationProperties.SetName(pin,label);
            AutomationProperties.SetItemStatus(pin,on?L.T("Ui.Sessions.OnTop"):"");
            var mark=Part<Path>("PinMark");
            mark.RenderTransform=new RotateTransform(on?0:35);
            mark.Fill=on?Paint("FrameAccent"):Brushes.Transparent;
            pin.Foreground=Paint(on?"FrameAccent":"FrameInk");
            pin.Background=on?Paint("FrameSelected"):Brushes.Transparent;
        }
        string ImmersionHint {get{return app.immersiveKey.Enabled&&!immersionConflict?
            L.F("Ui.Frame.ExitHint",app.immersiveKey.Text):L.T("Ui.Keys.ExitByMenu");}}
        void RefreshShortcutLabels(){
            var more=Part<Button>("More");
            string label=L.F("Ui.Frame.Menu",immersionConflict?L.T("Ui.Tray.KeyConflict"):app.ImmersiveText);
            more.ToolTip=label;
            AutomationProperties.SetName(more,label);
            if(hintText!=null){hintText=ImmersionHint;DrawTitle();}
            if(MenuOpen)UpdateMenu();
        }
        void UpdateMenu(){
            string accelerator=immersionConflict?L.T("Ui.Tray.KeyConflict"):app.immersiveKey.Enabled?app.immersiveKey.Text:"";
            double width=app.immersiveKey.Enabled?Math.Max(218,(L.Chinese?170:209)+accelerator.Length*7.8):218;
            Part<Border>("MenuSurface").Width=width;
            ChoiceText(immersion,L.T(immersive?"Ui.Frame.Leave":"Ui.Frame.Enter"),immersive,accelerator);
            AutomationProperties.SetAcceleratorKey(immersion,immersionConflict?"":accelerator);
            if(power!=null){
                power.IsEnabled=app.CanPower(session)&&!session.SwitchingScreen;
                string key=session.SwitchingScreen?"Ui.ScreenPower.WaitingForPhone":
                    session.ScreenOff==null?"Ui.Frame.Recover":session.ScreenOff.Value?"Ui.Frame.Wake":"Ui.Wizard.ScreenOff";
                ChoiceText(power,L.T(key),false);
                ChoiceText(navigation,L.T("Ui.Frame.ShowBar"),showNav);
                navigation.IsEnabled=session.Game==null;
            }
            var labels=new[]{L.T("Ui.Frame.System"),L.T("Ui.Frame.Light"),L.T("Ui.Frame.Dark")};
            for(int i=0;i<themeButtons.Length;i++){
                var b=themeButtons[i];
                b.Content=labels[i];
                b.Foreground=Paint(theme==i?"FrameAccent":"FrameMuted");
                b.Background=theme==i?Paint("FrameSelected"):Brushes.Transparent;
                b.FontWeight=theme==i?FontWeights.SemiBold:FontWeights.Normal;
                AutomationProperties.SetName(b,L.T("Ui.Frame.Theme")+" · "+labels[i]);
                AutomationProperties.SetItemStatus(b,theme==i?L.T("Ui.Frame.Checked"):"");
            }
        }
        static bool SystemDark(){
            try{
                const string key=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
                return object.Equals(Registry.GetValue(key,"AppsUseLightTheme",1),0);
            }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(System.IO.IOException){}
            return false;
        }
        Brush Paint(string resource){return (Brush)window.Resources[resource];}
        void ApplyTheme(){
            dark=theme==0?SystemDark():theme==2;
            var r=window.Resources;
            r["FrameSurface"]=C(dark?"232A30":"F2F6F7");
            r["FrameMenu"]=C(dark?"293137":"FFFFFF");
            r["FrameInk"]=C(dark?"E2ECEE":"1B2F35");
            r["FrameMuted"]=C(dark?"ABBDC2":"546D75");
            r["FrameHover"]=C(dark?"3C464C":"DFE8EB");
            r["FrameLine"]=C(dark?"434E54":"D8E3E6");
            r["FrameAccent"]=C(dark?"8AF3D5":"076C5F");
            r["FrameSelected"]=C(dark?"244C46":"DFF3EE");
            if(hwnd!=IntPtr.Zero){
                int value=dark?1:0;
                DwmSetWindowAttribute(hwnd,20,ref value,4);
            }
            DrawTitle();RefreshPin();
            if(MenuOpen)UpdateMenu();
        }
        void ToggleZoom(){
            DismissMenu();
            window.WindowState=IsZoomed(hwnd)?WindowState.Normal:WindowState.Maximized;
        }
        bool? zoomed;
        void RefreshZoom(){
            bool max=IsZoomed(hwnd);
            if(zoomed==max)return;
            zoomed=max;
            var button=Part<Button>("Max");
            var label=L.T(max?"Ui.Frame.Restore":"Ui.Frame.Maximize");
            button.ToolTip=label;
            AutomationProperties.SetName(button,label);
            Part<Path>("ZoomMark").Data=Geometry.Parse(max?"M3 2 V0 H11 V8 H9 M0 3 H8 V11 H0 Z":"M1 0 H8 Q9 0 9 1 V8 Q9 9 8 9 H1 Q0 9 0 8 V1 Q0 0 1 0 Z");
        }
        internal void SetTitle(string label,string device){
            heading=label;model=device;
            window.Title=heading+" · "+model;
            DrawTitle();
        }
        void DrawTitle(){
            var title=Part<TextBlock>("Heading");
            title.Text=hintText??heading;
            title.Foreground=Paint(hintText==null?"FrameInk":"FrameAccent");
            Part<TextBlock>("Model").Text=session.Independent||hintText!=null?"":model;
            Part<Grid>("Caption").ToolTip=window.Title;
        }
        internal void Relabel(){
            zoomed=null;RefreshZoom();RefreshPin();LabelNavigation();
            RefreshShortcutLabels();
        }
        internal void PowerChanged(){if(!disposed&&MenuOpen)UpdateMenu();}
    }
}
