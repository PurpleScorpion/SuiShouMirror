using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Shapes;

internal partial class Wizard {
    // Shared picker for sound routing and for targeting a particular window.
    Window ToolSheet(string title,string subtitle,out StackPanel items){
        var dialog=new Window{Owner=win,Title=title,Width=510,MaxWidth=SystemParameters.WorkArea.Width,
            MaxHeight=SystemParameters.WorkArea.Height,SizeToContent=SizeToContent.Height,ShowInTaskbar=false,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            AllowsTransparency=true,Background=Brushes.Transparent,FontFamily=win.FontFamily,UseLayoutRounding=true};
        dialog.Resources[typeof(Button)]=win.Resources[typeof(Button)];
        SetupButtonFocus(dialog);
        var shell=new DockPanel{Margin=new Thickness(24,21,24,18)};
        var header=new DockPanel{Margin=new Thickness(0,0,0,6)};
        var close=Btn("×",()=>dialog.Close());
        close.MinHeight=32;close.Width=32;close.FontSize=18;close.Padding=new Thickness(0);close.IsCancel=true;
        AutomationProperties.SetName(close,L.T("Ui.Nav.Close"));
        DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
        header.Children.Add(Txt(title,21,"123E39",true));
        header.MouseLeftButtonDown+=delegate{if(Mouse.LeftButton==MouseButtonState.Pressed)dialog.DragMove();};
        DockPanel.SetDock(header,Dock.Top);shell.Children.Add(header);
        var hint=Txt(subtitle,13,"4D6966");hint.TextWrapping=TextWrapping.Wrap;hint.Margin=new Thickness(0,0,0,12);
        DockPanel.SetDock(hint,Dock.Top);shell.Children.Add(hint);
        items=new StackPanel();
        shell.Children.Add(new ScrollViewer{Content=items,Focusable=false,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        dialog.Content=new Border{Background=Brushes.White,Child=shell,CornerRadius=new CornerRadius(16),Margin=new Thickness(9),BorderThickness=new Thickness(1),BorderBrush=C("B9D5CE"),
            Effect=new System.Windows.Media.Effects.DropShadowEffect{ShadowDepth=1,BlurRadius=14,Opacity=.18}};
        return dialog;
    }
    Button ToolOption(string name,string description,bool current,Action click){
        var row=new DockPanel{Width=382};
        var symbol=new Path{Stroke=C(current?"08796B":"527873"),StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            StrokeLineJoin=PenLineJoin.Round,Data=Geometry.Parse(current?"M2 8 L7 13 L17 2":"M6 2 L12 8 L6 14"),Width=20,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,0,0)};
        DockPanel.SetDock(symbol,Dock.Right);row.Children.Add(symbol);
        var text=new StackPanel();
        var label=Txt(name,15,"12473F",true);label.TextWrapping=TextWrapping.Wrap;text.Children.Add(label);
        var desc=Txt(description,13,"496762");desc.TextWrapping=TextWrapping.Wrap;desc.Margin=new Thickness(0,3,0,0);text.Children.Add(desc);
        row.Children.Add(text);
        var b=Btn("",click);b.Content=row;b.Margin=new Thickness(0,0,0,8);
        b.Background=C(current?"D9F3EA":"F1F6F5");b.Padding=new Thickness(10,10,10,10);
        AutomationProperties.SetName(b,name+" "+description);
        return b;
    }
    sealed class AudioStream:IDisposable {
        internal Phone Phone;
        internal string Address;
        internal SoundRoute Route;
        internal Process Client;
        internal readonly Stopwatch Clock=Stopwatch.StartNew();
        internal volatile bool Ready,Failed;
        internal void Log(object sender,DataReceivedEventArgs line){
            string text=line.Data;
            if(text==null)return;
            if(text.Contains("Decoder 'audio':"))Ready=true;
            if(text.Contains("Could not open audio device")||text.Contains("Could not resume audio device")||text.Contains("Audio stream error"))Failed=true;
        }
        public void Dispose(){
            if(Client==null)return;
            Bridge.StopClient(Client);
            Client.Dispose();Client=null;
        }
    }
    readonly List<AudioStream> audio=new List<AudioStream>();
    AudioStream AudioFor(Phone p){
        if(p==null)return null;
        var ep=Bridge.Address(p,snapshot);
        return audio.FirstOrDefault(item=>item.Phone.Id==p.Id||ep!=null&&item.Address==ep);
    }
    void UpdateAudioButton(){
        var button=Find<Button>("SoundButton");
        var stream=AudioFor(selected);
        button.IsEnabled=selected!=null&&!selected.Info.Blocked;
        button.Background=C(stream==null?"FFFFFF":"B7F2DD");
        string label=L.T(stream==null?"Ui.Sound.PhoneLabel":!stream.Ready?"Ui.Sound.Connecting":
            stream.Route==SoundRoute.Both?"Ui.Sound.BothLabel":"Ui.Sound.PCLabel");
        Find<TextBlock>("SoundState").Text=label;
        AutomationProperties.SetName(button,label);
    }
    void SoundOptions(){
        if(busy||closed||selected==null||selected.Info.Blocked)return;
        var p=selected;
        SoundRoute choice;
        var dialog=BuildSoundDialog(p,out choice);
        if(dialog.ShowDialog()==true&&Connection(selected)==Connection(p)&&!closed&&!quit)SetSound(p,(SoundRoute)dialog.Tag);
    }
    Window BuildSoundDialog(Phone phone,out SoundRoute current){
        var stream=AudioFor(phone);
        current=stream==null?SoundRoute.Phone:stream.Route;
        StackPanel list;
        var dialog=ToolSheet(L.T("Ui.Sound.Title"),L.F("Ui.Sound.AllAudio",Model(phone)),out list);
        var active=current;
        Action<SoundRoute,string,string> option=(route,label,detail)=>{
            var b=ToolOption(L.T(label),L.T(detail),active==route,delegate{dialog.Tag=route;dialog.DialogResult=true;});
            b.IsEnabled=route==SoundRoute.Phone||Bridge.CanListen(phone,route);
            list.Children.Add(b);
        };
        option(SoundRoute.Phone,"Ui.Sound.Phone","Ui.Sound.PhoneHelp");
        option(SoundRoute.PC,"Ui.Sound.PC","Ui.Sound.PCHelp");
        option(SoundRoute.Both,"Ui.Sound.Both",phone.Info.Api>=33?"Ui.Sound.BothHelp":"Ui.Sound.DualLimit");
        var help=Txt(L.T("Ui.Sound.Reminder"),12,"516F68");help.TextWrapping=TextWrapping.Wrap;
        help.Margin=new Thickness(2,4,2,1);list.Children.Add(help);
        return dialog;
    }
    void SetSound(Phone p,SoundRoute route){
        if(p==null||busy||closed||quit||removingAdb||p.Info.Blocked)return;
        var old=AudioFor(p);
        if(route!=SoundRoute.Phone&&!Bridge.CanListen(p,route)){Note(L.T("Ui.Sound.DualLimit"));return;}
        if(old!=null){
            if(!old.Client.HasExited&&old.Route==route)return;
            audio.Remove(old);old.Dispose();
        }
        if(route==SoundRoute.Phone){
            UpdateAudioButton();UpdateTray();Note(L.T("Ui.Sound.Stopped"),false);return;
        }
        // No stored auto-start preference: reconnecting must never enable capture.
        var stream=new AudioStream{Phone=p,Route=route,Address=Bridge.Address(p,snapshot)};
        try{
            stream.Client=new Process{StartInfo=Bridge.AudioInfo(p,route)};
            stream.Client.OutputDataReceived+=stream.Log;stream.Client.ErrorDataReceived+=stream.Log;
            stream.Client.Start();stream.Client.BeginOutputReadLine();stream.Client.BeginErrorReadLine();
            audio.Add(stream);watch.Start();
            Note(L.T("Ui.Sound.Starting"),false);
        }catch(Exception){stream.Dispose();Note(L.T("Ui.Sound.Failed"));}
        UpdateAudioButton();UpdateTray();
    }
    void CheckAudioDevices(){
        foreach(var stream in audio.ToArray()){
            if(snapshot.Phones.Any(p=>Connection(p)==Connection(stream.Phone)))continue;
            audio.Remove(stream);stream.Dispose();
        }
        UpdateAudioButton();UpdateTray();
    }
    void PruneAudio(){
        foreach(var stream in audio.ToArray()){
            if(!stream.Failed&&!stream.Client.HasExited&&(stream.Ready||stream.Clock.ElapsedMilliseconds<16000))continue;
            audio.Remove(stream);stream.Dispose();
            if(!busy&&page==3&&Connection(selected)==Connection(stream.Phone))Note(L.T("Ui.Sound.Failed"));
            UpdateTray();
        }
        if(!busy&&page==3&&Find<TextBlock>("HomeMessage").Text==L.T("Ui.Sound.Starting")){
            var current=AudioFor(selected);
            if(current!=null&&current.Ready)Note(L.T(current.Route==SoundRoute.Both?"Ui.Sound.LiveBoth":"Ui.Sound.LivePC"),false);
        }
        UpdateAudioButton();
        if(audio.Count==0&&sessions.Count==0)watch.Stop();
    }
    void StopAllAudio(){
        foreach(var stream in audio)stream.Dispose();
        audio.Clear();
        if(!closed&&!quit){
            UpdateTray();UpdateAudioButton();
            if(page==3)Note(L.T("Ui.Sound.Stopped"),false);
        }
    }
}
