using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Interop;
using System.Windows.Input;

internal partial class Wizard {
    static int TouchX(byte[] b){return b[12]*256+b[13];}
    static int TouchY(byte[] b){return b[16]*256+b[17];}
    static GameLayout FloatingLayout(){
        return new GameLayout{Name="Floating",DynamicStick=true,Radius=.16,Keys={
            new GameKey("WASD",.162,.733),new GameKey("J",.8,.7)}};
    }
    static void DynamicStickTests(){
        var frames=new List<byte[]>();
        var pending=new Queue<Action>();
        var delays=new List<int>();
        var layout=FloatingLayout();
        var pad=new GamePad(layout,2400,1080,frames.Add,(ms,step)=>{delays.Add(ms);pending.Enqueue(step);});
        Action tick=()=>pending.Dequeue()();
        pad.Key("W",true);pad.Key("W",true);
        Assert(frames.Count==1&&frames[0][1]==0&&TouchX(frames[0])==388&&TouchY(frames[0])==791&&pending.Count==1,
            "dynamic stick begins at the configured center exactly once");
        tick();tick();tick();tick();
        Assert(delays.SequenceEqual(new[]{8,12,12,12})&&frames.Select(TouchY).SequenceEqual(new[]{791,790,789,788,618})&&
            frames.Skip(1).All(b=>b[1]==2&&b[9]==0&&TouchX(b)==388)&&pending.Count==0,"anchor within three pixels before full throw at 44 ms");
        pad.Key("D",true);pad.Key("W",false);
        Assert(TouchX(frames[5])==510&&TouchY(frames[5])==669&&TouchX(frames[6])==561&&TouchY(frames[6])==791&&
            pad.Count==1&&frames.Skip(5).All(b=>b[1]==2&&b[9]==0),"W to W+D to D keeps one normalized contact");
        pad.Key("D",false);pad.Key("D",false);
        Assert(frames.Count==8&&frames.Last()[1]==1&&pad.Count==0&&pending.Count==0,"last direction up lifts immediately");

        frames.Clear();pad.Key("A",true);tick();tick();tick();tick();
        Assert(frames.Select(TouchX).SequenceEqual(new[]{388,387,386,385,216}),"left startup uses the same small anchor moves");
        pad.Key("W",true);pad.Key("A",false);
        Assert(TouchX(frames[5])==266&&TouchY(frames[5])==669&&TouchX(frames[6])==388&&TouchY(frames[6])==618,
            "A to A+W to W returns straight up without another startup");
        for(int i=0;i<40;i++){
            string side=i%2==0?"D":"A";
            pad.Key("W",true);pad.Key(side,true);pad.Key(side,false);
            Assert(TouchX(frames.Last())==388&&TouchY(frames.Last())==618,"releasing a side key restores the original W axis");
        }
        Assert(frames.Count==87&&frames.Skip(1).All(b=>b[1]==2&&b[9]==0)&&pending.Count==0,"continuous turns never lift, reschedule or move on key repeat");
        pad.Key("W",false);

        frames.Clear();pad.Key("A",true);pad.Key("A",false);
        Assert(frames.Count==2&&frames.Last()[1]==1&&TouchX(frames.Last())==388,"release before the first move has no minimum hold");
        pad.Key("D",true);tick();
        Assert(frames.Count==3&&frames.Last()[1]==0&&pending.Count==1,"late step cannot move a recycled pointer id");
        pad.Key("W",true);tick();
        Assert(frames.Count==4&&TouchX(frames.Last())==389&&TouchY(frames.Last())==790,"early chord uses the latest direction without skipping the first step");
        pad.Key("J",true);pad.Key("D",false);tick();
        Assert(pad.Count==2&&frames[4][9]==1&&frames.Last()[9]==0&&TouchX(frames.Last())==388&&TouchY(frames.Last())==789,
            "a held action button and a turn during startup stay independent");
        pad.Key("W",false);int count=frames.Count;tick();
        Assert(frames.Count==count&&frames.Last()[1]==1&&frames.Last()[9]==0&&pad.Count==1&&pending.Count==0,"release midway cancels remaining motion and preserves J");
        pad.Key("J",false);
        frames.Clear();pad.Key("W",true);tick();pad.Key("S",true);
        Assert(TouchY(frames.Last())==791&&pad.Count==1,"opposite directions center without lifting");
        pad.Key("W",false);tick();Assert(TouchY(frames.Last())==793,"the remaining key steers the next step");
        pad.Release();pad.Release();count=frames.Count;tick();
        Assert(frames.Count==count&&frames.Count(f=>f[1]==1)==1&&pending.Count==0&&pad.Count==0,"focus loss cancels startup and releases once");

        frames.Clear();layout=FloatingLayout();layout.Portrait=true;
        pad=new GamePad(layout,1080,2400,frames.Add,(ms,step)=>pending.Enqueue(step));
        pad.Key("D",true);tick();tick();tick();tick();pad.Key("D",false);
        Assert(frames.Take(5).Select(TouchX).SequenceEqual(new[]{174,175,176,177,347})&&TouchY(frames[4])==1759&&frames.Last()[1]==1,"portrait uses the short side for stick radius");
        frames.Clear();layout.DynamicStick=false;
        pad=new GamePad(layout,2400,1080,frames.Add);
        pad.Key("W",true);pad.Key("W",false);
        Assert(frames.Select(b=>(int)b[1]).SequenceEqual(new[]{0,2,1})&&TouchY(frames[1])==618,"standard joystick keeps immediate full movement");
    }
    static int MockGameAdb(string[] args,string cmd){
        string root=AppDomain.CurrentDomain.BaseDirectory;
        var port=Path.Combine(root,"fake-port");
        if(cmd.Contains("shell wm size"))Console.WriteLine("Physical size: 1080x2400");
        if(cmd.Contains("dumpsys input"))Console.WriteLine("Viewport INTERNAL orientation="+(File.Exists(Path.Combine(root,"portrait"))?"0":"1"));
        if(cmd.Contains("reverse --no-rebind"))File.WriteAllText(port,args.Last().Substring(4));
        if(cmd.Contains("reverse --remove"))File.Delete(port);
        if(cmd.Contains("app_process")){
            if(!cmd.Contains(" video=false audio=false control=true ")||!cmd.Contains("Server 5.1 scid="))return 1;
            using(var socket=new TcpClient()){
                socket.Connect(IPAddress.Loopback,int.Parse(File.ReadAllText(port)));
                socket.ReceiveTimeout=8000;
                using(var wire=socket.GetStream())using(var stream=File.Create(Path.Combine(root,"events"))){
                    wire.Write(new byte[64],0,64);wire.CopyTo(stream);
                }
            }
        }
        return 0;
    }
    static void GameWireTest(string folder,GameLayout layout){
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        Bridge.Bin=folder;memoryPath=Path.Combine(folder,"last-phone.txt");
        foreach(string file in new[]{"adb.exe","scrcpy.exe"})File.Copy(typeof(Wizard).Assembly.Location,Path.Combine(folder,file));
        var phone=new Phone{Id="fake-layout",Name="Test",Info=new DeviceInfo{Api=35,Brand="Android",Release="15",Hid="rw"}};
        var wizard=new Wizard();wizard.snapshot.Phones.Add(phone);wizard.selected=phone;
        var client=Bridge.Mirror(phone,null,true,"test");
        wizard.RegisterMirror(phone,client,null,true,false);
        wizard.watch.Stop();
        var s=wizard.SessionFor(phone);
        try{
            var channel=GameChannel.Connect(phone);
            Assert(channel.Alive&&channel.Width==2400&&channel.Height==1080&&!File.Exists(Path.Combine(folder,"fake-port")),"reverse handshake and mapping cleanup");
            var h=ProjectionHandle(s);var frame=FrameHandle(s);
            s.Game=new GameInput(wizard,s,h,layout,channel);s.Game.Start();Spin(150);
            Assert(s.Game!=null&&s.Game.OwnedBy(frame),"owned input layer follows mock video client");
            s.Frame.Sync();Spin(130);s.Game.CheckImmersive();
            var moveKey=new Shortcut(0,87);
            Assert(MappedShortcut(moveKey,s.Game.Layout)!=null&&MappedShortcut(moveKey.Switch(false),s.Game.Layout)==null&&
                MappedShortcut(new Shortcut(2,87),s.Game.Layout)==null,"recognize WASD conflicts without blocking modified chords");
            Assert(wizard.CheckShortcuts(moveKey,Shortcut.ImmersiveDefault)!=null&&wizard.CheckShortcuts(Shortcut.HideDefault.Switch(false),moveKey)!=null,
                "busy game key is rejected for either action");
            s.Game.CheckStrip();
            s.Game.Simulate();wizard.ToggleAll();Spin(160);
            Assert(s.Game!=null&&s.Game.Hidden,"boss key releases and hides game layer");
            wizard.ToggleAll();Spin(200);
            Assert(s.Game!=null&&s.Game.OwnedBy(frame),"restored projection restores input surface");
            SetWindowPos(frame,IntPtr.Zero,-10700,-10700,700,390,0x0014);Spin(200);
            Assert(s.Game!=null&&s.Game.MatchesVideo(),"center over resized video including black bars");
            s.Game.PressF9();
            Assert(s.Game!=null,"first F9 after focus loss re-enters camera");
            s.Game.Simulate();s.Game.PressF9();
            Assert(s.Game==null&&!client.HasExited,"second F9 stops mapping and preserves video");
            string events=Path.Combine(folder,"events");
            for(int i=0;i<50&&new FileInfo(events).Length==0;i++)Spin(40);
            byte[] back={0,0,0,0,0,4,0,0,0,0,0,0,0,0, 0,1,0,0,0,4,0,0,0,0,0,0,0,0};
            byte[] wire=File.ReadAllBytes(events);
            Assert(wire.Take(back.Length).SequenceEqual(back),"Esc sends exactly one Android BACK down/up pair");
            var data=wire.Skip(back.Length).ToArray();
            Assert(data.Length==24*32&&Enumerable.Range(0,24).All(i=>data[i*32]==2),"only touch events after Back, no extra key codes");
            int touch=7*32;
            Assert(data[touch+1]==0&&data[touch+12]==2&&data[touch+13]==88,"Alt click uses actual pointer x, not mapped attack");
            Assert(Enumerable.Range(0,24).Count(i=>data[i*32+1]==1)==10,"touches released across Alt, focus loss, hide and F9");
            var dynamicChannel=GameChannel.Connect(phone);
            s.Game=new GameInput(wizard,s,h,FloatingLayout(),dynamicChannel);s.Game.Start();Spin(120);
            s.Game.CheckDynamicStick();
            Assert(s.Game==null&&!client.HasExited,"F9 cancels a pending stick step without closing the mirror");
            for(int i=0;i<50&&new FileInfo(events).Length==0;i++)Spin(40);
            wire=File.ReadAllBytes(events);
            var packets=Enumerable.Range(0,wire.Length/32).Select(i=>wire.Skip(i*32).Take(32).ToArray()).ToArray();
            Assert(wire.Length==16*32&&packets.Select(b=>(int)b[1]).SequenceEqual(new[]{0,2,2,2,2,2,2,0,1,1,0,1,0,1,0,1})&&
                packets.Take(5).Select(TouchY).SequenceEqual(new[]{791,790,789,788,618})&&packets[7][9]==1&&packets[8][9]==0&&packets[9][9]==1,
                "dispatcher sends staged WASD, turns and independent J without late motion after up, focus loss or stop");
            string marker=Path.Combine(folder,"portrait");File.WriteAllText(marker,"");
            SetWindowPos(frame,IntPtr.Zero,-10700,-10700,360,720,0x0014);Spin(120);
            var second=GameChannel.Connect(phone,true);
            var reading=GameBook.Load(Path.Combine(folder,"default-not-created")).Items[2];
            s.Game=new GameInput(wizard,s,h,reading,second);s.Game.Start();Spin(150);
            s.Game.CheckReading();s.Game.PressF9();
            Assert(s.Game==null&&!client.HasExited,"no camera binding: first F9 stops mapping and keeps video");
            for(int i=0;i<50&&new FileInfo(events).Length==0;i++)Spin(40);
            wire=File.ReadAllBytes(events);
            Assert(wire.Take(back.Length).SequenceEqual(back),"portrait Esc sends Android BACK");
            var taps=wire.Skip(back.Length).ToArray();
            Assert(taps.Length==128&&taps[12]==0&&taps[76]==3&&taps[18]==4&&taps[20]==9,"portrait previous and next delivered to mock phone");
            var last=GameChannel.Connect(phone,true);
            s.Game=new GameInput(wizard,s,h,reading,last);s.Game.Start();Spin(150);
            wizard.CloseAllProjections();
            Assert(s.Game==null&&client.WaitForExit(3000),"closing portrait projection ends mapping");
            File.Delete(marker);
        }finally{
            wizard.CloseAllProjections();client.WaitForExit(1800);client.Dispose();
        }
    }
    static void PromptTests(){
        foreach(var kind in new[]{PromptKind.Delete,PromptKind.Unsaved,PromptKind.Overwrite,PromptKind.InUse,PromptKind.Error}){
            var prompt=new AppPrompt(kind,kind==PromptKind.Overwrite?"随手投屏-原神.json":"原神");
            var view=prompt.View;
            view.WindowStartupLocation=WindowStartupLocation.Manual;view.Left=-12000;view.Top=-12000;
            bool safe=false;
            view.ContentRendered+=delegate{
                var content=(FrameworkElement)view.Content;
                content.UpdateLayout();Save(content,"prompt-"+kind);
                var primary=(Button)view.FindName("Accept");
                safe=view.WindowStyle==WindowStyle.None&&(!primary.IsDefault||kind!=PromptKind.Delete&&kind!=PromptKind.Overwrite);
                string button=kind==PromptKind.Unsaved?"Discard":kind==PromptKind.Delete?"Cancel":"Accept";
                ((Button)view.FindName(button)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            var answer=prompt.Show(null);
            Assert(safe&&answer==(kind==PromptKind.Delete?PromptChoice.Cancel:kind==PromptKind.Unsaved?PromptChoice.Discard:PromptChoice.Accept),"custom dialog "+kind);
        }
    }
    static void DialogFlow(string folder){
        var file=Path.Combine(folder,"test-delete.json");
        var book=GameBook.Load(file);
        var editor=new LayoutEditor(book,file,null,null);
        var dialog=editor.Dialog;
        dialog.WindowStartupLocation=WindowStartupLocation.Manual;
        dialog.Left=-12000;dialog.Top=-12000;dialog.ShowActivated=false;
        dialog.Show();Spin(60);
        Action<string> respond=choice=>dialog.Dispatcher.BeginInvoke((Action)delegate{
            var modal=dialog.OwnedWindows.Cast<Window>().Single();
            ((Button)modal.FindName(choice)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        Action<string> click=name=>((Button)dialog.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        respond("Close");click("Delete");
        Assert(book.Items.Count==3&&book.Current.Name=="原神","closing delete prompt cancels");
        respond("Accept");click("Delete");
        Assert(book.Items.Count==2&&book.Items.All(l=>l.Name!="原神"),"confirmation only deletes selected layout");
        click("Preset");Assert(book.Items.Count==3&&book.Current.Keys.Count==18,"recover embedded preset without importing a file");
        book.Current.Radius=.18;
        click("Preset");
        Assert(book.Current.Name!="原神"&&book.Items.Find(l=>l.Name=="原神").Radius==.18,"loading preset keeps existing custom layout");
        respond("Cancel");dialog.Close();
        Assert(dialog.IsVisible&&!File.Exists(file),"cancel unsaved dialog keeps editor open");
        respond("Accept");dialog.Close();
        Assert(!dialog.IsVisible&&GameBook.Load(file).Items.Count==4,"save on close persists layout library");
        File.Delete(file);
    }
    static int LayoutTests(){
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        DynamicStickTests();
        string folder=Path.Combine(dir,"profiles-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,"games.json");
        var book=GameBook.Load(file);
        Assert(book.Items.Count==3&&book.Items[0].Name=="原神"&&book.Items[1].Name=="DNF","game templates");
        string json=book.Items[0].Export();
        var preset=book.Items[0];
        Assert(preset.Keys.Count==18&&preset.Radius==.12&&preset.Speed==.7&&preset.Get("D3")!=null&&preset.Get("R")!=null&&preset.Get("T")!=null,"user Genshin preset with all 18 bindings");
        Assert(preset.Get("T").Scale==.5&&preset.Get("Q").Scale==.65&&preset.Get("MouseLeft").Scale==1.25&&preset.Get("D3").Scale==.65,
            "preserve v2 preset sizes without hard-coded overrides");
        using(var r=new StreamReader(Bridge.Resource("genshin-layout.json")))
            Assert(json==r.ReadToEnd().Trim(),"export exactly matches packaged user layout");
        var previous=GameBook.OldGenshin();
        string migration=Path.Combine(folder,"prior.json");
        File.WriteAllLines(migration,new[]{"0",previous.Export()});
        Assert(GameBook.Load(migration).Current.Export()==json,"replace untouched older example");
        previous.Get("Q").X=.57;
        File.WriteAllLines(migration,new[]{"0",previous.Export()});
        Assert(GameBook.Load(migration).Current.Export()==previous.Export(),"preserve customized old layout");
        using(var r=new StreamReader(Bridge.Resource("genshin-1.13.3.json")))previous=GameLayout.Parse(r.ReadToEnd());
        File.WriteAllLines(migration,new[]{"0",previous.Export()});
        Assert(GameBook.Load(migration).Current.Export()==json,"upgrade v1.13.2 and v1.13.3 unmodified preset");
        previous.Get("T").Scale=.95;
        File.WriteAllLines(migration,new[]{"0",previous.Export()});
        Assert(GameBook.Load(migration).Current.Export()==previous.Export(),"keep v1.13.3 user's individual scale change");
        using(var r=new StreamReader(Bridge.Resource("genshin-1.13.6.json")))previous=GameLayout.Parse(r.ReadToEnd());
        File.WriteAllLines(migration,new[]{"1",book.Items[1].Export(),previous.Export()});
        var upgradedPreset=GameBook.Load(migration);
        Assert(previous.Keys.Count==13&&upgradedPreset.Current.Export()==json&&upgradedPreset.Items[0].Export()==book.Items[1].Export(),
            "upgrade untouched v1.13.4 through v1.13.6 and keep selection and other profiles");
        previous.Get("F").X+=.001;
        File.WriteAllLines(migration,new[]{"0",previous.Export()});
        Assert(GameBook.Load(migration).Current.Export()==previous.Export(),"preserve customized 13-key layout even after a tiny change");
        File.Delete(migration);
        PromptTests();DialogFlow(folder);
        var old=System.Text.RegularExpressions.Regex.Replace(json.Replace("\"Version\":2","\"Version\":1").Replace(",\"Portrait\":false",""),",\"Scale\":[0-9.]+","");
        var oldLayout=GameLayout.Parse(old);
        memoryPath=Path.Combine(folder,"last-phone.txt");
        string legacy=Path.Combine(folder,"game-layouts.v1");File.WriteAllLines(legacy,new[]{"0",old});
        var upgraded=SavedGames();
        Assert(upgraded.Items.Count==2&&upgraded.Items[1].Name=="番茄小说"&&!File.Exists(GameFile),"legacy library picks up reading template without writing");
        upgraded.Save(GameFile);
        Assert(File.ReadAllLines(legacy)[1]==old&&SavedGames().Items.Count==2,"saving the new library preserves v1");
        File.Delete(legacy);File.Delete(GameFile);
        string prior=Path.Combine(folder,"game-layouts.v2");
        File.WriteAllLines(prior,new[]{"1",json,book.Items[1].Export()});
        var migrated=SavedGames();
        Assert(!File.Exists(GameFile)&&migrated.Items.Count==2&&migrated.Current.Name=="DNF"&&
            migrated.Items.All(x=>!x.DynamicStick),"v2 selection and layouts open without rewriting or adding a preset");
        migrated.Current.DynamicStick=true;
        string dynamicJson=migrated.Current.Export();
        Assert(dynamicJson.Contains("\"Version\":3")&&GameLayout.Parse(dynamicJson).DynamicStick&&
            GameLayout.Parse(dynamicJson).Export()==dynamicJson,"dynamic stick round trips in shared v3 layouts");
        migrated.Save(GameFile);
        Assert(SavedGames().Current.DynamicStick&&SavedGames().Items[0].Export()==json&&File.ReadAllLines(prior)[2]==book.Items[1].Export(),
            "new library wins on restart and keeps the old file usable");
        foreach(string bad in new[]{dynamicJson.Replace("true","1"),dynamicJson.Replace("WASD","F"),dynamicJson.Replace("\"Version\":3","\"Version\":2"),
            dynamicJson.Insert(1,"\"Unknown\":1,"),dynamicJson.Replace("\"Version\":3","\"Version\":4")}){
            bool invalid=false;
            try{GameLayout.Parse(bad);}catch(InvalidDataException){invalid=true;}
            Assert(invalid,"reject incompatible or malformed dynamic layout");
        }
        File.Delete(prior);File.Delete(GameFile);
        Assert(oldLayout.Keys.All(k=>k.Scale==1),"v1 layouts open with default size");
        Assert(GameLayout.Parse(json).Get("Q").Scale<book.Current.Get("MouseLeft").Scale,"attack and skill sizes persist independently");
        File.WriteAllText(Path.Combine(dir,"sample-layout.json"),json);
        var copy=book.Import(json);
        Assert(copy.Name!="原神"&&copy.Keys.Count==book.Items[0].Keys.Count,"import duplicate as new layout");
        copy.Keys[0].X=.31;
        book.Save(file);
        book=GameBook.Load(file);
        Assert(book.Current.Keys[0].X==.31&&book.Items[0].Keys[0].X!=.31&&book.Items[0].Export()==json,"persist independent layouts, last selection");
        foreach(var bad in new[]{json.Replace("\"Version\":2","\"Version\":3"),json.Replace("\"Scale\":","\"Scale\":99"),json.Replace("\"X\":0.","\"X\":9."),json.Replace("WASD","cmd.exe"),json.Replace("\"E\"","\"W\""),json.Insert(1,"\"command\":\"run\","),new string('0',66000),"{}","null"}){
            bool reject=false;
            try{book.Import(bad);}catch(InvalidDataException){reject=true;}
            Assert(reject&&book.Items.Count==4,"ignore invalid profile");
        }
        var novel=book.Items[2];
        File.WriteAllText(Path.Combine(dir,"novel-layout.json"),novel.Export());
        Assert(GameLayout.Parse(novel.Export()).Portrait&&novel.Name=="番茄小说","portrait template survives saving and sharing");
        var frames=new List<byte[]>();
        var reader=new GamePad(novel,1080,2400,frames.Add);
        foreach(var k in new[]{"Left","Right","Space"}){reader.Key(k,true);reader.Key(k,false);}
        Assert(frames.Count==6&&frames[0][12]==0&&frames[2][12]>=3&&frames[4][12]>=3&&frames.All(b=>b[18]==4&&b[19]==56&&b[20]==9&&b[21]==96),"left previous, right and space next at portrait coordinates");
        frames.Clear();
        var pad=new GamePad(book.Items[0],2400,1080,frames.Add);
        foreach(var k in new[]{"M","B","C","J","V"}){
            var binding=book.Items[0].Get(k);
            pad.Key(k,true);pad.Key(k,false);
            Assert(frames.Count==2&&frames[0][1]==0&&frames[1][1]==1&&pad.Count==0&&
                frames.All(b=>b[0]==2&&b[12]*256+b[13]==(int)(binding.X*2400)&&b[16]*256+b[17]==(int)(binding.Y*1080)),
                "new Genshin touch at preset position: "+k);
            frames.Clear();
        }
        pad.Key("W",true);pad.Key("D",true);pad.Key("E",true);pad.Key("E",true);pad.Key("MouseLeft",true);
        Assert(pad.Count==3&&frames.Count(b=>b[1]==0)==3&&frames.All(b=>b.Length==32&&b[0]==2&&b[18]==9&&b[19]==96),"simultaneous touches, repeat suppressed");
        pad.Key("E",false);pad.Key("W",false);
        Assert(pad.Count==2&&frames.Last()[1]==2,"move and release independently");
        pad.Release();pad.Release();
        Assert(pad.Count==0&&frames.Count(b=>b[1]==1)==3,"focus loss releases all exactly once");
        var library=GameBook.Load(Path.Combine(folder,"blank.json"));
        var editor=new LayoutEditor(library,file,"当前投屏   ·   Xiaomi 14 Pro",()=>null);
        var root=(FrameworkElement)editor.Dialog.Content;
        editor.Dialog.Content=null;
        var frame=new Border{Background=editor.Dialog.Background,Resources=editor.Dialog.Resources,Child=root};
        System.Windows.Documents.TextElement.SetForeground(frame,editor.Dialog.Foreground);
        System.Windows.Documents.TextElement.SetFontFamily(frame,editor.Dialog.FontFamily);
        System.Windows.Documents.TextElement.SetFontSize(frame,editor.Dialog.FontSize);
        frame.Measure(new Size(1048,660));frame.Arrange(new Rect(0,0,1048,660));frame.UpdateLayout();Save(frame,"layouts");
        Action<string> click=id=>((Button)editor.Dialog.FindName(id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var mode=(CheckBox)editor.Dialog.FindName("DynamicStick");
        Assert(mode.IsChecked==false&&((StackPanel)editor.Dialog.FindName("StickOptions")).Visibility==Visibility.Visible,"WASD starts in standard mode");
        mode.IsChecked=true;frame.UpdateLayout();Save(frame,"dynamic-stick");
        Assert(library.Current.DynamicStick,"editor turns on dynamic stick");
        mode.IsChecked=false;
        Assert(library.Current.Export()==json,"turning off dynamic stick restores the original shared format");
        int count=library.Current.Keys.Count;
        click("Add");
        frame.UpdateLayout();Save(frame,"assign");
        Assert(library.Current.Keys.Count==count&&editor.Recording,"adding waits for an explicit input");
        editor.Record(Key.W);
        Assert(editor.Recording&&library.Current.Keys.Count==count,"WASD conflicts do not change the layout");
        editor.Record(Key.Escape);
        Assert(!editor.Recording&&library.Current.Keys.Count==count,"cancel does not invent a key");
        click("Add");editor.Record(Key.G);
        Assert(!editor.Recording&&library.Current.Get("G")!=null&&((StackPanel)editor.Dialog.FindName("StickOptions")).Visibility==Visibility.Collapsed,
            "direct keyboard capture hides joystick controls");
        click("Change");editor.Record(Key.LeftShift);
        Assert(library.Current.Get("G")==null&&library.Current.Get("LeftShift")!=null,"replace recorded key without a dropdown");
        var scale=(Slider)editor.Dialog.FindName("SizeSlider");
        var key=library.Current.Get("LeftShift");
        double originalX=key.X,originalY=key.Y;
        scale.Value=155;
        Assert(key.Scale==1.55&&key.X==originalX&&key.Y==originalY&&library.Current.Get("WASD").Scale==1,"resize just the chosen key about its center");
        var profiles=(ListBox)editor.Dialog.FindName("Profiles");
        profiles.SelectedIndex=2;frame.UpdateLayout();Save(frame,"reading");
        var canvas=(Canvas)editor.Dialog.FindName("Board");
        Assert(canvas.Width<canvas.Height,"portrait editor");
        click("Rotate");Assert(canvas.Width>canvas.Height,"manual landscape mode");
        click("Rotate");Assert(canvas.Width<canvas.Height,"manual portrait mode");
        frame.Child=null;editor.Dialog.Content=root;
        var list=(ListBox)editor.Dialog.FindName("Profiles");
        list.SelectedIndex=1;
        Assert(((TextBox)editor.Dialog.FindName("ProfileName")).Text=="DNF","switch to DNF");
        mode.IsChecked=true;
        ((Button)editor.Dialog.FindName("Clone")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(mode.IsChecked==true&&library.Current.DynamicStick,"clone copies dynamic stick");
        click("Change");editor.Record(Key.F);
        Assert(!library.Current.DynamicStick&&library.Items[1].DynamicStick,"rebinding the stick clears the flag on the clone only");
        click("Change");
        var special=(System.Windows.Controls.Primitives.UniformGrid)editor.Dialog.FindName("SpecialKeys");
        special.Children.OfType<Button>().Single(b=>(string)b.Tag=="WASD").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(mode.IsChecked==false&&library.Current.Get("WASD")!=null,"a newly bound stick has no stale mode");
        mode.IsChecked=true;
        ((TextBox)editor.Dialog.FindName("ProfileName")).Text="DNF 练习";
        ((Button)editor.Dialog.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(GameBook.Load(file).Current.Name=="DNF 练习"&&GameBook.Load(file).Current.DynamicStick,"clone, rename and persist stick mode in editor");
        string saved=File.ReadAllText(file);
        click("Remove");
        Assert(!library.Current.DynamicStick&&library.Current.Get("WASD")==null,"removing WASD clears its mode");
        list.SelectedIndex=0;scale.Value=65;
        Assert(mode.IsChecked==false,"mode is local to the selected layout");
        mode.IsChecked=true;
        click("Apply");
        Assert(editor.Apply!=null&&editor.Apply.Name=="原神"&&editor.Apply.Get("WASD").Scale==.65&&editor.Apply.DynamicStick&&File.ReadAllText(file)==saved,
            "enable current stick mode without writing saved profiles");
        Assert(editor.HasDraft,"temporary edits remain available in this run");
        pad.Look(.05,.02);pad.Key("MouseLeft",true);pad.Key("W",true);
        Assert(pad.Count==3,"look drag, movement and attack coexist");pad.Release();
        Assert(GameChannel.Size("Physical size: 1440x3200\nOverride size: 1080x2400","orientation=1")[0]==2400,"landscape override size");
        Assert(GameChannel.Size("Physical size: 1080x2400","orientation=0")[0]==1080,"portrait phone");
        Assert(GameChannel.Size("Physical size: 2400x1080","orientation=3")[0]==1080,"rotated landscape-native device");
        Assert(GameChannel.Size("Physical size: 1080x2400","",true)[0]==1080,"layout fallback when orientation unknown");
        Assert(!json.Contains("192.168.")&&!json.Contains("Bitmap")&&!json.Contains(folder),"export data is portable");
        GameWireTest(folder,book.Items[0]);
        // GameChannel.Dispose lets the control process exit in the background.
        Removal.RetryAdbCleanup(()=>File.Delete(Path.Combine(folder,"adb.exe")));
        foreach(string item in new[]{"games.json","events","scrcpy.exe"})File.Delete(Path.Combine(folder,item));
        Directory.Delete(folder);
        return 0;
    }
}
