using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Collections.Generic;

internal sealed class LanguageMenu {
    readonly Button anchor;
    readonly Window owner;
    readonly Action<string> change;
    readonly Popup popup=new Popup{AllowsTransparency=true,StaysOpen=false,Placement=PlacementMode.Bottom};
    readonly TextBlock caption;
    static SolidColorBrush Ink(string color){return (SolidColorBrush)new BrushConverter().ConvertFromString("#"+color);}
    static TextBlock Text(string text,double size,string color,bool bold=false){
        return new TextBlock{Text=text,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            Foreground=Ink(color),VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.NoWrap};
    }
    static System.Windows.Shapes.Path Icon(string data,string color){
        return new System.Windows.Shapes.Path{Data=Geometry.Parse(data),Stroke=Ink(color),StrokeThickness=1.55,
            StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            VerticalAlignment=VerticalAlignment.Center};
    }
    internal LanguageMenu(Window window,string id,Action<string> selected){
        owner=window;change=selected;
        anchor=(Button)window.FindName(id);
        anchor.Background=Ink("CCF4E7");anchor.Foreground=Ink("065D52");
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        row.Children.Add(Icon("M10 1 A9 9 0 1 0 10.01 1 M1 10 H19 M10 1 C5 5 5 15 10 19 C15 15 15 5 10 1","076A5B"));
        caption=Text("",14,"045D51",true);caption.Margin=new Thickness(7,0,9,0);
        row.Children.Add(caption);
        row.Children.Add(Icon("M1 2 L5 6 L9 2","08796B"));
        anchor.Content=row;popup.PlacementTarget=anchor;
        anchor.Click+=delegate{if(popup.IsOpen)popup.IsOpen=false;else Open();};
        anchor.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Down&&!popup.IsOpen){e.Handled=true;Open();}};
        owner.Deactivated+=delegate{popup.IsOpen=false;};
        owner.Closed+=delegate{popup.IsOpen=false;};
        owner.LocationChanged+=delegate{popup.IsOpen=false;};
        Refresh();
    }
    internal void Refresh(){
        caption.Text=L.Short[L.Index];
        anchor.ToolTip=L.T("Ui.LanguageMenu.SwitchLanguage")+"  ·  "+L.Names[L.Index];
        AutomationProperties.SetName(anchor,(string)anchor.ToolTip);
    }
    internal Border Panel(out Button focus){
        focus=null;
        var box=new DockPanel{Width=236};
        var header=Text(L.T("Ui.LanguageMenu.Language"),16,"163E39",true);
        header.Margin=new Thickness(10,6,10,10);
        DockPanel.SetDock(header,Dock.Top);box.Children.Add(header);
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            Focusable=false,MaxHeight=Math.Max(132,Math.Min(460,SystemParameters.WorkArea.Height-170))};
        var stack=new StackPanel();
        var buttons=new List<Button>();
        KeyboardNavigation.SetTabNavigation(stack,KeyboardNavigationMode.Cycle);
        for(int i=-1;i<L.Codes.Length;i++){
            var code=i<0?L.Auto:L.Codes[i];
            string title=i<0?L.T("Ui.LanguageMenu.FollowPCTimeZone"):L.Names[i];
            bool active=L.Choice==code;
            var inner=new Grid();
            inner.ColumnDefinitions.Add(new ColumnDefinition());
            inner.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var text=Text(title,14,active?"046654":"234743",active);
            if(i>=0)text.FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
            inner.Children.Add(text);
            if(active){
                var mark=Icon("M1 7 L6 12 L16 2","08796B");Grid.SetColumn(mark,1);inner.Children.Add(mark);
            }else if(i>=0){
                var abbreviation=Text(code,12,"60817D");Grid.SetColumn(abbreviation,1);inner.Children.Add(abbreviation);
            }
            var button=new Button{Tag=code,Content=inner,Padding=new Thickness(10,5,10,5),MinHeight=35,Height=35,
                Cursor=Cursors.Hand,HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(0,1,0,1)};
            var host=new FrameworkElementFactory(typeof(Border));
            host.SetValue(Border.CornerRadiusProperty,new CornerRadius(7));
            host.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
            host.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
            var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            host.AppendChild(presenter);
            button.Template=new ControlTemplate(typeof(Button)){VisualTree=host};
            Action paint=()=>button.Background=Ink(button.IsMouseOver||button.IsKeyboardFocused?"C9F2E7":active?"E0F6EF":"FFFFFF");
            button.MouseEnter+=delegate{paint();};button.MouseLeave+=delegate{paint();};
            button.IsKeyboardFocusedChanged+=delegate{paint();};paint();
            AutomationProperties.SetName(button,title+(active?L.T("Ui.LanguageMenu.Selected"):""));
            button.Click+=delegate{popup.IsOpen=false;anchor.Focus();change(code);};
            button.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Escape){popup.IsOpen=false;anchor.Focus();e.Handled=true;return;}
                int index=buttons.IndexOf(button);
                if(e.Key==Key.Up)index--;else if(e.Key==Key.Down)index++;
                else if(e.Key==Key.Home)index=0;else if(e.Key==Key.End)index=buttons.Count-1;else return;
                e.Handled=true;buttons[(index+buttons.Count)%buttons.Count].Focus();
            };
            if(active)focus=button;
            stack.Children.Add(button);buttons.Add(button);
            if(i<0)stack.Children.Add(new Border{Height=1,Background=Ink("E0EEEB"),Margin=new Thickness(8,6,8,6)});
        }
        var note=Text(L.T("Ui.LanguageMenu.AutoHint"),12,"4E6E68");
        note.Margin=new Thickness(12,8,12,5);note.TextWrapping=TextWrapping.Wrap;
        note.LineHeight=18;
        stack.Children.Add(note);
        scroll.Content=stack;box.Children.Add(scroll);
        return new Border{Child=box,Background=Brushes.White,CornerRadius=new CornerRadius(14),
            BorderBrush=Ink("CAE0DA"),BorderThickness=new Thickness(1),Padding=new Thickness(8),Margin=new Thickness(9,5,9,11),
            Effect=new System.Windows.Media.Effects.DropShadowEffect{Opacity=.17,BlurRadius=13,ShadowDepth=3}};
    }
    internal void Open(){
        Button focus;
        var panel=Panel(out focus);
        System.Windows.Documents.TextElement.SetFontFamily(panel,L.Font);
        popup.Child=panel;
        popup.HorizontalOffset=anchor.Name=="InstallerLanguage"?anchor.ActualWidth-264:-9;
        popup.IsOpen=true;
        owner.Dispatcher.BeginInvoke(DispatcherPriority.Input,(Action)(()=>{if(popup.IsOpen&&focus!=null)focus.Focus();}));
    }
}
