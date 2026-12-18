using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal partial class Wizard {
    enum Guide { Security, Entry, Wireless, Scan, Code }
    readonly Dictionary<string,BitmapSource> views=new Dictionary<string,BitmapSource>();
    static readonly string[] captions={"USB 调试（安全设置）","无线调试","无线调试开关","扫描二维码配对设备","输入配对码配对设备"};
    static readonly string[] hints={
        "在开发者选项里向下找带括号的开关。首次开启后，请重启手机。",
        "在开发者选项里，点「无线调试」这一行进入详情。",
        "进入无线调试后，打开右侧开关。蓝色表示已开启。",
        "点绿框内的第一行，返回向导后用手机扫描电脑上的二维码。",
        "点绿色框内的第二行。将手机弹窗里的地址、端口和六位码填入电脑。"
    };
    BitmapSource View(string name) {
        if(views.Count==0){
            using(var data=Bridge.Resource("guide.views"))
            using(var r=new BinaryReader(data)){
                while(data.Position<data.Length){
                    string id=r.ReadString();
                    using(var bytes=new MemoryStream(r.ReadBytes(r.ReadInt32()))){
                        var img=BitmapFrame.Create(bytes,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                        img.Freeze();views[id]=img;
                    }
                }
            }
        }
        return views[name];
    }
    static string SourceKey(Guide g){return g<=Guide.Entry?"dev":g==Guide.Wireless?"wifi":"pair";}
    static Int32Rect Region(Guide g) {
        switch(g){
            case Guide.Security:return new Int32Rect(48,989,984,159);
            case Guide.Entry:return new Int32Rect(48,292,984,173);
            case Guide.Wireless:return new Int32Rect(48,25,984,152);
            case Guide.Scan:return new Int32Rect(48,22,984,158);
            default:return new Int32Rect(48,214,984,160);
        }
    }
    Image Photo(Guide g,double width){
        var source=new CroppedBitmap(View(SourceKey(g)),Region(g));
        source.Freeze();
        var i=new Image{Source=source,Width=width,Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Center};
        RenderOptions.SetBitmapScalingMode(i,BitmapScalingMode.HighQuality);
        return i;
    }
    Button Example(Guide g,double width=328,bool compact=false) {
        var b=Btn("",()=>Enlarge(g));
        b.Background=Brushes.White;b.Padding=new Thickness(0);
        b.Margin=new Thickness(0,6,0,0);b.HorizontalAlignment=HorizontalAlignment.Left;
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        row.Children.Add(Photo(g,width));
        var icon=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 13,7 A 6,6 0 1 1 1,7 A 6,6 0 1 1 13,7 M 11.4,11.4 L 17,17 M 4,7 L 10,7 M 7,4 L 7,10"),Stroke=C("087469"),StrokeThickness=1.7,Width=19,Height=19,Margin=new Thickness(6,0,compact?8:4,0),VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(icon);
        if(!compact){var more=Txt("放大",13,"087469",true);more.Margin=new Thickness(0,0,10,0);row.Children.Add(more);}
        b.Content=new Viewbox{Child=row,StretchDirection=StretchDirection.DownOnly,Stretch=Stretch.Uniform};
        b.ToolTip="点击放大，查看「"+captions[(int)g]+"」在手机设置里的位置";
        System.Windows.Automation.AutomationProperties.SetName(b,"放大手机示意图 · "+captions[(int)g]);
        return b;
    }
    FrameworkElement Detail(Guide g){
        var stack=new StackPanel{Margin=new Thickness(20,15,20,15)};
        stack.Children.Add(Txt(captions[(int)g],21,"163935",true));
        var h=Txt(hints[(int)g],16);h.TextWrapping=TextWrapping.Wrap;h.Margin=new Thickness(0,4,0,12);stack.Children.Add(h);
        var canvas=new Canvas{Width=1080,Background=C("F4F4F4")};
        int y=0;
        foreach(string name in g<=Guide.Entry?new[]{"dev"}:new[]{"wifi","pair"}){
            BitmapSource src=View(name);
            if(g==Guide.Entry)src=new CroppedBitmap(src,new Int32Rect(0,268,1080,219));
            var view=new Image{Source=src,Width=1080,Height=src.PixelHeight};
            RenderOptions.SetBitmapScalingMode(view,BitmapScalingMode.HighQuality);
            Canvas.SetTop(view,y);canvas.Children.Add(view);y+=src.PixelHeight;
        }
        canvas.Height=y;
        var target=Region(g);
        if(g==Guide.Entry)target.Y-=268;
        var highlight=new Border{Width=target.Width+18,Height=target.Height+8,BorderBrush=C("00886B"),BorderThickness=new Thickness(9),CornerRadius=new CornerRadius(28),Background=new SolidColorBrush(Color.FromArgb(17,0,164,120))};
        Canvas.SetLeft(highlight,target.X-9);Canvas.SetTop(highlight,target.Y-4+(g>=Guide.Scan?View("wifi").PixelHeight:0));
        canvas.Children.Add(highlight);
        var image=new Viewbox{Child=canvas,Stretch=Stretch.Uniform,MaxHeight=Math.Min(508,SystemParameters.WorkArea.Height-210)};
        stack.Children.Add(image);
        return stack;
    }
    void Enlarge(Guide g){
        var dialog=new Window{Owner=win,Title="手机设置示意图",WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=C("FCFDFC"),FontFamily=win.FontFamily,Width=Math.Min(595,SystemParameters.WorkArea.Width),SizeToContent=SizeToContent.Height,MaxHeight=SystemParameters.WorkArea.Height,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false};
        var panel=new DockPanel();
        var close=Btn(g==Guide.Security?"返回高级设置":"返回向导",()=>dialog.Close(),true);close.IsCancel=true;close.IsDefault=true;
        close.Margin=new Thickness(20,0,20,15);DockPanel.SetDock(close,Dock.Bottom);
        panel.Children.Add(close);panel.Children.Add(new ScrollViewer{Content=Detail(g),VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        dialog.Content=panel;dialog.ShowDialog();
    }
}
