using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Windows.Automation;

internal partial class Wizard {
    sealed class AudioStream:IDisposable {
        internal Phone Phone;
        internal string Address;
        internal SoundRoute Route;
        internal SoundProfile Profile;
        internal readonly SoundMeter Meter=new SoundMeter();
        internal Process Client;
        internal readonly Stopwatch Clock=Stopwatch.StartNew();
        internal volatile bool Ready,Failed;
        internal void Log(object sender,DataReceivedEventArgs line){
            string text=line.Data;
            if(text==null)return;
            Meter.Read(text,Clock.ElapsedMilliseconds);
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
        var health=stream==null?new SoundMeter.Health():stream.Meter.Snapshot(stream.Clock.ElapsedMilliseconds);
        bool warn=health.Frequent;
        button.Background=C(warn?"FFE5B9":stream==null?"FFFFFF":"B7F2DD");
        string label=L.T(stream==null?"Ui.Sound.PhoneLabel":!stream.Ready?"Ui.Sound.Connecting":
            warn?"Ui.Sound.Warning":stream.Route==SoundRoute.Both?"Ui.Sound.BothLabel":"Ui.Sound.PCLabel");
        Find<TextBlock>("SoundState").Text=label;
        button.ToolTip=warn?L.T(Advice(stream)):L.T("Ui.Sound.Hint");
        AutomationProperties.SetName(button,label);
    }
    static string Advice(AudioStream stream){
        var profile=stream.Profile;
        if(profile.Mode==PlaybackMode.LowLatency||profile.Mode==PlaybackMode.Balanced)return "Ui.Sound.TryVideo";
        if(!profile.CanIncrease)return "Ui.Sound.CheckLink";
        return profile.Mode==PlaybackMode.Custom?"Ui.Sound.TryLarger":"Ui.Sound.NextLevel";
    }
    void SoundOptions(){
        if(busy||closed||quit||selected==null||selected.Info.Blocked)return;
        var p=selected;
        var editor=new SoundEditor(this,p);
        if(editor.View.ShowDialog()!=true||closed||quit||Connection(selected)!=Connection(p)||AudioFor(p)!=editor.Initial)return;
        SetSound(p,editor.Route,editor.Choice);
        if(editor.Reopen!=null)ReopenForAudio(p,editor.Reopen,editor.Route);
        else if(sessions.Values.Any(s=>ForDevice(s,p)&&s.VideoDelay!=VideoFor(p))&&(editor.Route==SoundRoute.Phone||AudioFor(p)!=null))
            Note(L.T("Ui.Sound.Pending"),false);
    }
    bool CanReopen(Projection s){
        return s!=null&&!s.Independent&&!s.Returning&&s.Game==null&&s.ScreenOff==false&&!s.SwitchingScreen&&
            !s.WaitingForWindow&&s.Frame!=null&&CurrentSession(s)&&!concealed;
    }
    // scrcpy fixes video buffering on launch. Reopen only an expressly selected
    // physical display, never move a task or take a screen out of power-off mode.
    async void ReopenForAudio(Phone p,Projection original,SoundRoute route){
        if(busy||!CanReopen(original)||SessionFor(p)!=original)return;
        var stream=AudioFor(p);
        if(route!=SoundRoute.Phone&&stream==null)return;
        bool control=original.Control;
        Lock(true);
        try{
            if(stream!=null){
                for(int i=0;i<160&&!stream.Ready&&!stream.Failed&&stream.Client!=null&&!stream.Client.HasExited;i++)
                    await Task.Delay(100);
                if(AudioFor(p)!=stream||!stream.Ready||stream.Failed||stream.Client.HasExited){
                    if(!closed&&!quit)Note(L.T("Ui.Sound.Failed"));
                    return;
                }
            }
            if(!CanReopen(original)||Connection(selected)!=Connection(p)||SessionFor(p)!=original||
                original.VideoDelay==VideoFor(p))return;
            CloseProjection(original.Client);
            for(int i=0;i<40&&CurrentSession(original);i++)await Task.Delay(75);
            if(quit||closed||concealed||removingAdb||Connection(selected)!=Connection(p)||AudioFor(p)!=stream)return;
            if(CurrentSession(original)){Note(L.T("Ui.Sound.NextWindow"));return;}
            PruneSessions();
        }finally{if(!closed&&!quit)Lock(false);}
        if(!closed&&!quit&&SessionFor(p)==null)Open(null,control);
    }
    static string SoundFolder {get{return System.IO.Path.GetDirectoryName(memoryPath);}}
    int VideoFor(Phone p){
        var stream=AudioFor(p);
        return stream==null||stream.Failed||stream.Client.HasExited?0:stream.Profile.Video;
    }
    void SetSound(Phone p,SoundRoute route,SoundProfile profile=null){
        if(p==null||busy||closed||quit||removingAdb||p.Info.Blocked)return;
        var old=AudioFor(p);
        if(profile==null)profile=old==null?SoundProfile.Load(SoundFolder):old.Profile;
        if(route!=SoundRoute.Phone&&!Bridge.CanListen(p,route)){Note(L.T("Ui.Sound.DualLimit"));return;}
        if(old!=null){
            if(!old.Failed&&!old.Client.HasExited&&old.Route==route&&old.Profile.Audio==profile.Audio){
                old.Profile=profile;
                UpdateAudioButton();return;
            }
            audio.Remove(old);old.Dispose();
        }
        if(route==SoundRoute.Phone){
            UpdateAudioButton();UpdateTray();Note(L.T("Ui.Sound.Stopped"),false);return;
        }
        // No stored auto-start preference: reconnecting must never enable capture.
        var stream=new AudioStream{Phone=p,Route=route,Profile=profile,Address=Bridge.Address(p,snapshot)};
        try{
            stream.Client=new Process{StartInfo=Bridge.AudioInfo(p,route,profile.Audio)};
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
        var active=AudioFor(selected);
        if(active!=null&&ShowCurrent&&!busy&&win.IsEnabled){
            long now=active.Clock.ElapsedMilliseconds;
            if(active.Meter.TryNotify(now))
                Note(L.T("Ui.Sound.WarningHint")+" "+L.T(Advice(active)));
            else if(Find<TextBlock>("HomeMessage").Text.StartsWith(L.T("Ui.Sound.WarningHint"),StringComparison.Ordinal)&&
                !active.Meter.Snapshot(now).Frequent)
                Note(L.T(active.Route==SoundRoute.Both?"Ui.Sound.LiveBoth":"Ui.Sound.LivePC"),false);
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
