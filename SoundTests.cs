using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

internal partial class Wizard {
    // Stereo s16le, 48 kHz, 20 ms per packet. Silence does not itself signal an underrun.
    // Pause the sender and catch up to simulate a delayed burst over Wi-Fi.
    static void SendSilentAudio(Stream wire){
        var clock=Stopwatch.StartNew();
        var packet=new byte[12+960*4];packet[10]=15;
        for(int i=0;i<210;i++){
            int due=i*20;
            if(i>=75&&i<91)due=1820;
            int wait=due-(int)clock.ElapsedMilliseconds;
            if(wait>0)Thread.Sleep(wait);
            int stamp=i*20000;
            for(int b=0;b<4;b++)packet[7-b]=(byte)(stamp>>(8*b));
            wire.Write(packet,0,packet.Length);
        }
    }
    static int NativeSoundTests(){
        var device=new Phone{Id="192.0.2.16:40400",Info=new DeviceInfo{Api=33}};
        Bridge.Bin=Path.Combine(dir,"native-"+Guid.NewGuid().ToString("N"));
        Bridge.PrepareFiles();
        var standin=Path.Combine(Bridge.Bin,"adb.exe");
        File.Copy(typeof(Wizard).Assembly.Location,standin);
        File.WriteAllText(Path.Combine(Bridge.Bin,"native-fixture"),"sound");
        foreach(int ms in new[]{65,120,200,500,1000}){
            var info=Bridge.AudioInfo(device,SoundRoute.PC,ms);
            info.EnvironmentVariables["SDL_AUDIO_DRIVER"]="dummy";
            info.EnvironmentVariables["ADB_SERVER_SOCKET"]="tcp:127.0.0.1:1";
            Assert(info.EnvironmentVariables["ADB"]==standin,"audio uses isolated mock ADB");
            using(var proc=new Process{StartInfo=info}){
                var output=new List<string>();
                var clock=Stopwatch.StartNew();
                var meter=new SoundMeter();
                long firstReport=-1;
                DataReceivedEventHandler trace=delegate(object sender,DataReceivedEventArgs e){
                    if(e.Data==null)return;
                    lock(output){
                        output.Add(e.Data);
                        long now=clock.ElapsedMilliseconds;
                        meter.Read(e.Data,now);
                        if(firstReport<0&&meter.Snapshot(now).Reporting)firstReport=now;
                    }
                };
                proc.OutputDataReceived+=trace;proc.ErrorDataReceived+=trace;
                proc.Start();proc.BeginOutputReadLine();proc.BeginErrorReadLine();
                if(!proc.WaitForExit(15000))Bridge.StopClient(proc);
                proc.WaitForExit();
                var reports=output.Where(s=>s.Contains("[Audio] Buffering:")).ToArray();
                Assert(firstReport>=0&&firstReport<clock.ElapsedMilliseconds-1200,"live statistics arrive before exit");
                if(reports.Length==0)foreach(var line in output.Take(24))Console.WriteLine(line);
                var health=meter.Snapshot(clock.ElapsedMilliseconds);
                Console.WriteLine("Buffer {0} ms, inserted {1} ms, periods {2}",ms,health.MissingMs,health.Periods);
                Assert(output.Any(s=>s.Contains("Decoder 'audio':")),"real raw decoder started");
                Assert(reports.Length>=3&&reports.All(r=>r.Contains("target="+ms*48+" "))&&health.Reporting,"real client accepts and reports buffer target "+ms);
                if(ms==65)Assert(health.Frequent,"the injected gap triggers a warning");
                if(ms>=500)Assert(!health.Frequent,"large buffer absorbs the burst without warning");
            }
        }
        return 0;
    }
    static string Sample(int missing){
        return "VERBOSE: [Audio] Buffering: target=5760 avg=2831.552490 cur=5833 compensation=-10 (underflow="+missing+")";
    }
    static Button SoundTile(Window view,string name,int index){
        return (Button)((UniformGrid)view.FindName(name)).Children[index];
    }
    static bool CommitSound(Window view,string button){
        view.WindowStartupLocation=WindowStartupLocation.Manual;
        view.Left=view.Top=-14000;view.ShowActivated=false;
        view.ContentRendered+=delegate{
            LocaleClick((Button)view.FindName(button));
            if(view.IsVisible)view.Close();
        };
        return view.ShowDialog()==true;
    }
    static void SoundSheetTest(Wizard app,Phone phone,string suffix){
        var edit=new SoundEditor(app,phone);
        var view=edit.View;
        Assert(edit.Route==SoundRoute.Phone&&edit.Choice.Mode==PlaybackMode.Balanced,"safe defaults on first visit");
        SheetShot(view,"phone-audio"+suffix);
        // Exercise a live WPF window at a small logical display height, with validation visible.
        view.MaxHeight=510;
        Offscreen(view);LocaleClick(SoundTile(view,"Modes",4));
        ((TextBox)view.FindName("AudioMs")).Text="0";
        view.UpdateLayout();Spin(65);
        var apply=(Button)view.FindName("ApplySound");
        var scroll=Visuals<ScrollViewer>(view).First();
        Assert(scroll.ScrollableHeight>0&&scroll.ScrollableWidth==0&&
            apply.TranslatePoint(new Point(0,apply.ActualHeight),view).Y<=view.ActualHeight&&
            ((Button)view.FindName("CancelSound")).IsVisible,"small-window footer remains visible "+L.Code);
        view.Close();
        edit=new SoundEditor(app,phone);view=edit.View;
        LocaleClick(SoundTile(view,"Routes",1));
        LocaleClick(SoundTile(view,"Modes",4));
        var a=(TextBox)view.FindName("AudioMs");
        var v=(TextBox)view.FindName("VideoMs");
        var ok=(Button)view.FindName("ApplySound");
        Assert(edit.Route==SoundRoute.PC&&edit.Choice.Mode==PlaybackMode.Custom&&((Border)view.FindName("Adjust")).Visibility==Visibility.Visible,"route and mode selected separately");
        a.Text="29";Assert(!ok.IsEnabled,"too little audio buffering rejected");
        a.Text="1000";LocaleClick((Button)view.FindName("AudioUp"));
        Assert(a.Text=="1000"&&ok.IsEnabled,"maximum audio adjustment");
        a.Text="300";v.Text="-1";Assert(!ok.IsEnabled,"negative video delay rejected");
        a.Text="210";LocaleClick((Button)view.FindName("Align"));
        Assert(v.Text=="145"&&ok.IsEnabled,"suggestion uses current audio even after invalid video");
        a.Text="300";v.Text="0";LocaleClick((Button)view.FindName("VideoDown"));Assert(v.Text=="0","no negative video delay");
        LocaleClick((Button)view.FindName("Align"));LocaleClick((Button)view.FindName("VideoUp"));
        Assert(ok.IsEnabled&&edit.Choice.Video==245,"use relative suggestion then trim by ten");
        LocaleClick(SoundTile(view,"Modes",2));LocaleClick(SoundTile(view,"Modes",4));
        Assert(edit.Choice.Audio==300&&edit.Choice.Video==245,"custom adjustments survive preset switch");
        SheetShot(view,"phone-audio-custom"+suffix);
        if(suffix.Length!=0){
            LocaleClick((Button)view.FindName("CancelSound"));
            Assert(SoundProfile.Load(SoundFolder).Mode==PlaybackMode.Balanced,"cancel does not save");
            return;
        }
        Assert(CommitSound(view,"ApplySound"),"save playback preference");
        var restored=new SoundEditor(app,phone);
        Assert(restored.Route==SoundRoute.Phone&&restored.Choice.Audio==300&&restored.Choice.Video==245,"reopening remembers tuning but does not start forwarding");
        restored.View.Close();
        SoundProfile.Default.Save(SoundFolder);
    }
    static void CheckDropout(Wizard app,Phone phone){
        var stream=app.audio.Single();
        var dialog=new SoundEditor(app,phone);
        stream.Meter.Read(Sample(6000),stream.Clock.ElapsedMilliseconds);
        dialog.RefreshHealth();app.PruneAudio();
        Assert(((TextBlock)dialog.View.FindName("Health")).Text==L.T("Ui.Sound.Unstable")&&
            ((TextBlock)dialog.View.FindName("Details")).Text.Contains("125"),"dropout monitor updates live");
        Assert(app.Find<TextBlock>("SoundState").Text==L.T("Ui.Sound.Warning")&&app.audio.Single()==stream,"dropout signal, no auto restart");
        SheetShot(dialog.View,"phone-audio-warning");dialog.View.Close();
    }
    static void CheckSoundReopen(Wizard app,Phone phone){
        var view=app.SessionFor(phone);
        var detached=app.sessions.Values.Single(s=>s.Independent);
        var stream=app.AudioFor(phone);
        Assert(!app.CanReopen(detached)&&app.CanReopen(view),"only ordinary mirrors may reopen");
        view.ScreenOff=true;
        Assert(!app.CanReopen(view),"no audio re-open with display off");
        view.ScreenOff=false;
        var dialog=new SoundEditor(app,phone);
        var hint=(TextBlock)dialog.View.FindName("SyncHint");
        Assert(hint.Text.Contains(L.T("Ui.Sound.NextDetached"))&&hint.Text.Contains(L.T("Ui.Sound.ReopenHint")),"separate timing hints for both window types");
        SheetShot(dialog.View,"phone-audio-reopen");
        Assert(CommitSound(dialog.View,"Reopen")&&dialog.Reopen==view,"explicit video re-open consent");
        app.ReopenForAudio(phone,dialog.Reopen,dialog.Route);
        AwaitTool(()=>!app.busy&&app.SessionFor(phone)!=null&&app.SessionFor(phone)!=view,"reopen view-only to apply timing");
        var after=app.SessionFor(phone);
        Assert(after.VideoDelay==0&&!after.Control&&app.audio.Single()==stream&&app.sessions.Count==2&&app.CurrentSession(detached)&&detached.VideoDelay==55,"only selected video restarts, mode and other clients intact");
        SoundProfile.Default.Save(SoundFolder);
    }
    static int SoundTests(){
        var home=Path.Combine(dir,"sound-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);memoryPath=Path.Combine(home,"last-phone.txt");
        string file=Path.Combine(home,SoundProfile.FileName);
        var saved=SoundProfile.Load(home);
        Assert(saved.Mode==PlaybackMode.Balanced,"default balanced, no auto-start");
        var phone=new Phone{Id="fixture",Info=new DeviceInfo{Api=35}};
        var audioMs=new[]{65,120,200,500,300};
        var videoMs=new[]{0,55,135,0,252};
        for(int i=0;i<5;i++){
            var p=new SoundProfile((PlaybackMode)i,300,252);
            Assert(p.Audio==audioMs[i]&&p.Video==videoMs[i],"profile "+p.Mode);
            string flag="--video-buffer="+videoMs[i];
            foreach(var info in new[]{Bridge.MirrorInfo(phone,null,true,"A",true,1,true,p.Video),
                Bridge.MirrorInfo(phone,null,false,"B",false,1,false,p.Video),Bridge.IndependentInfo(phone,"C",p.Video)}){
                var args=info.Arguments.Split(' ');
                Assert(args.Contains("--no-audio")&&(p.Video!=0?args.Contains(flag):!args.Any(x=>x.StartsWith("--video-buffer="))),"video only, explicit timing for "+p.Mode);
            }
            foreach(var output in new[]{SoundRoute.PC,SoundRoute.Both}){
                var args=Bridge.AudioInfo(phone,output,p.Audio).Arguments.Split(' ');
                Assert(args.Contains("--no-video")&&args.Contains("--verbosity=verbose")&&args.Contains("--audio-buffer="+audioMs[i])&&
                    args.Contains("--audio-dup")==(output==SoundRoute.Both),"audio buffer for "+output);
            }
            p.Save(home);
            var copy=SoundProfile.Load(home);
            Assert(copy.Mode==p.Mode&&copy.CustomAudio==300&&copy.CustomVideo==252&&
                !File.ReadAllText(file).Contains("fixture"),"save only the tuning and last custom values");
        }
        Assert(Profile.Files.Contains(SoundProfile.FileName),"portable and installed migration include sound");
        foreach(string invalid in new[]{"","-1","2000","10a0","1.0"," 300","1001"}){
            SoundProfile bad;
            Assert(!SoundProfile.Parse(new[]{SoundProfile.Magic,"Custom",invalid,"0"},out bad),"invalid sound file rejected");
        }
        File.WriteAllText(file,"personal data");
        Assert(SoundProfile.Load(home).Mode==PlaybackMode.Balanced,"unknown file ignored");
        bool refused=false;try{saved.Save(home);}catch(IOException){refused=true;}
        Assert(refused&&File.ReadAllText(file)=="personal data","never overwrite an unrelated file");
        var meter=new SoundMeter();
        foreach(var line in new[]{null,"","DEBUG: Decoder 'audio': pcm_s16le","[server] underflow=9999",
            "DEBUG: [Audio] Buffering threshold exceeded, skipping 1000 samples",Sample(-50),Sample(123).Replace("123)","99999999999999)")})
            meter.Read(line,0);
        Assert(!meter.Snapshot(100).Reporting,"no invented sample, overflows or false alarms");
        meter.Read(Sample(0),1000);
        Assert(meter.Snapshot(1200).Reporting&&!meter.Snapshot(1200).Frequent,"normal packet stats");
        meter.Read(Sample(480),2000);meter.Read(Sample(960),3000);
        Assert(meter.Snapshot(3000).MissingMs==30&&!meter.Snapshot(3000).Frequent,"minor deficits only shown as statistics");
        meter.Read(Sample(480),4000);
        Assert(meter.Snapshot(4000).Frequent&&meter.Snapshot(4000).Periods==3,"repeated buffer underruns detected");
        Assert(!meter.Snapshot(20001).Reporting&&meter.Snapshot(20001).Periods==0,"expire old reports and stale health");
        Assert(meter.Snapshot(20001).SessionMs==40&&new SoundMeter().Snapshot(20001).SessionMs==0,"only the current session retains the cumulative gap");
        meter.Read(Sample(5760),21000);
        Assert(meter.Snapshot(21000).Frequent&&meter.Snapshot(21000).MissingMs==120,"one large deficit detected");
        Assert(meter.TryNotify(21000)&&!meter.TryNotify(21005),"warning cooldown");
        meter.Read(Sample(5800),91000);
        Assert(meter.TryNotify(91000),"can report a later recurrence");
        return 0;
    }
}
