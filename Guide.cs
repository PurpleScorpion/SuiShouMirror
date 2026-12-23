using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal partial class Wizard {
    enum Guide { Security, Entry, Wireless, Scan, Code }
    static string[] captions {get{return new[]{L.T("Ui.Guide.USBDebuggingSecuritySettings"),L.T("Ui.Wizard.WirelessDebugging"),L.T("Ui.Guide.WirelessDebuggingSwitch"),L.T("Ui.Guide.PairDeviceWithQRCode"),L.T("Ui.Guide.PairDeviceWithPairingCode")};}}
    static string[] hints {get{return new[]{
        L.T("Ui.Guide.InDeveloperOptionsFindTheSwitch"),
        L.T("Ui.Guide.InDeveloperOptionsTapWirelessDebugging"),
        L.T("Ui.Guide.TurnOnTheSwitchOnThe"),
        L.T("Ui.Guide.TapTheHighlightedQROptionThen"),
        L.T("Ui.Guide.TapTheHighlightedPairingCodeOption")
    };}}
    static Border DiagramRow(Guide g,double width,bool selected,bool compact){
        var row=new DockPanel{LastChildFill=true};
        if(g==Guide.Security||g==Guide.Wireless){
            var toggle=new Border{Width=39,Height=22,CornerRadius=new CornerRadius(12),Background=C("357CF1"),
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,0,0),Padding=new Thickness(3),
                Child=new System.Windows.Shapes.Ellipse{Width=16,Height=16,Fill=Brushes.White,HorizontalAlignment=HorizontalAlignment.Right}};
            DockPanel.SetDock(toggle,Dock.Right);row.Children.Add(toggle);
        }else{
            var arrow=Txt("›",22,"6B8582");arrow.Margin=new Thickness(8,0,0,0);
            DockPanel.SetDock(arrow,Dock.Right);row.Children.Add(arrow);
        }
        var text=Txt(g==Guide.Wireless?captions[(int)Guide.Entry]:captions[(int)g],compact?14:17,"182F30",true);
        text.TextWrapping=TextWrapping.Wrap;row.Children.Add(text);
        return new Border{Child=row,Background=C(selected?"EBFAF4":"FFFFFF"),CornerRadius=new CornerRadius(10),
            BorderBrush=C(selected?"00886B":"DCE7E5"),BorderThickness=new Thickness(selected?2:1),
            Width=width,Padding=new Thickness(14,compact?9:15,14,compact?9:15),Margin=new Thickness(0,3,0,3)};
    }
    Button Example(Guide g,double width=328,bool compact=false) {
        var b=Btn("",()=>Enlarge(g));
        b.Background=Brushes.White;b.Padding=new Thickness(0);
        b.Margin=new Thickness(0,6,0,0);b.HorizontalAlignment=HorizontalAlignment.Left;
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        row.Children.Add(DiagramRow(g,width,false,true));
        var icon=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 13,7 A 6,6 0 1 1 1,7 A 6,6 0 1 1 13,7 M 11.4,11.4 L 17,17 M 4,7 L 10,7 M 7,4 L 7,10"),Stroke=C("087469"),StrokeThickness=1.7,Width=19,Height=19,Margin=new Thickness(6,0,compact?8:4,0),VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(icon);
        if(!compact){var more=Txt(L.T("Ui.Guide.Enlarge"),13,"087469",true);more.Margin=new Thickness(0,0,10,0);row.Children.Add(more);}
        b.Content=new Viewbox{Child=row,StretchDirection=StretchDirection.DownOnly,Stretch=Stretch.Uniform};
        b.ToolTip=L.F("Ui.Guide.SeeWhereToFindOnYour",captions[(int)g]);
        System.Windows.Automation.AutomationProperties.SetName(b,L.T("Ui.Guide.EnlargePhoneSettingsExample")+captions[(int)g]);
        return b;
    }
    FrameworkElement Detail(Guide g){
        var stack=new StackPanel{Margin=new Thickness(20,15,20,15)};
        stack.Children.Add(Txt(captions[(int)g],21,"163935",true));
        var h=Txt(hints[(int)g],16);h.TextWrapping=TextWrapping.Wrap;h.Margin=new Thickness(0,4,0,12);stack.Children.Add(h);
        bool developer=g==Guide.Entry||g==Guide.Security;
        var section=new StackPanel();
        var title=Txt(developer?L.T("Ui.Brands.DeveloperOptions"):L.T("Ui.Wizard.WirelessDebugging"),17,"294F4B",true);
        title.Margin=new Thickness(0,0,0,7);section.Children.Add(title);
        var rows=developer?new[]{Guide.Entry,Guide.Security}:new[]{Guide.Wireless,Guide.Scan,Guide.Code};
        foreach(var targetRow in rows)section.Children.Add(DiagramRow(targetRow,475,targetRow==g,false));
        stack.Children.Add(new Viewbox{Child=Box(section),StretchDirection=StretchDirection.DownOnly});
        return stack;
    }
    void Enlarge(Guide g){
        var dialog=new Window{Owner=win,Title=L.T("Ui.Guide.PhoneSettingsExample"),WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=C("FCFDFC"),FontFamily=win.FontFamily,Width=Math.Min(595,SystemParameters.WorkArea.Width),SizeToContent=SizeToContent.Height,MaxHeight=SystemParameters.WorkArea.Height,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false};
        var panel=new DockPanel();
        var close=Btn(g==Guide.Security?L.T("Ui.Guide.BackToAdvanced"):L.T("Ui.Guide.BackToSetup"),()=>dialog.Close(),true);close.IsCancel=true;close.IsDefault=true;
        close.Margin=new Thickness(20,0,20,15);DockPanel.SetDock(close,Dock.Bottom);
        panel.Children.Add(close);panel.Children.Add(new ScrollViewer{Content=Detail(g),VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        dialog.Content=panel;dialog.ShowDialog();
    }
}
