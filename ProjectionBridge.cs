using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

internal enum SoundRoute { Phone,PC,Both }

internal static partial class Bridge {
    internal static string SelectPhone(Phone p){
        if(p==null||string.IsNullOrEmpty(p.Id)||!Regex.IsMatch(p.Id,@"\A[a-zA-Z0-9][a-zA-Z0-9_.:-]{0,200}\z"))
            throw new IOException(L.T("Ui.GameChannel.DeviceAddressUnavailable"));
        return Regex.IsMatch(p.Transport??"",@"^[1-9]\d{0,18}$")?"-t "+p.Transport+" ":"-s "+p.Id+" ";
    }
    internal static string ForPhone(Phone p,string query){
        return Run(SelectPhone(p)+"shell "+query,null,3500);
    }
    static ProcessStartInfo ClientInfo(Phone p,string arguments,bool smooth=false){
        SelectPhone(p);
        var info=new ProcessStartInfo(smooth?SmoothExe:Path.Combine(ClientBin,"scrcpy.exe"),"--serial="+p.Id+" "+arguments){
            WorkingDirectory=ClientBin,CreateNoWindow=true,UseShellExecute=false
        };
        info.EnvironmentVariables["ADB"]=Adb;
        info.EnvironmentVariables["SCRCPY_SERVER_PATH"]=Path.Combine(ClientBin,"scrcpy-server");
        info.EnvironmentVariables.Remove("SSM_LOCAL_TOUCH");
        if(!arguments.Contains("--no-window"))info.EnvironmentVariables["SDL_WINDOW_ACTIVATE_WHEN_SHOWN"]="0";
        return Server.Bind(info);
    }
    // Keep the raw SDL window off the desktop until its host is ready.
    // Match the foreground shortcut guard in MirrorWindow (no second Win modifier).
    const string WindowOptions="--window-borderless --window-x=-30000 --window-y=-30000 --shortcut-mod=lalt ";
    internal static ProcessStartInfo IndependentInfo(Phone p,string title,int videoDelay=0){
        // A blank virtual display must not auto-start a launcher or a package.
        // SDK input is bound to that display; a UHID mouse might control display 0.
        var info=ClientInfo(p,WindowOptions+SoundProfile.VideoArgument(videoDelay)+"--new-display --no-vd-system-decorations --no-vd-destroy-content --display-ime-policy=local "+
            "--no-power-on --no-audio --no-clipboard-autosync --mouse=sdk --no-mouse-hover --keyboard=sdk "+
            "--max-size=1440 --max-fps=60 --video-bit-rate=6M --window-title=\""+title.Replace("\"","").Replace("\\","")+"\"");
        info.RedirectStandardOutput=true;
        return info;
    }
    internal static bool CanListen(Phone p,SoundRoute route){
        return p!=null&&!p.Info.Blocked&&(route==SoundRoute.PC||route==SoundRoute.Both&&p.Info.Api>=33);
    }
    internal static ProcessStartInfo AudioInfo(Phone p,SoundRoute route,int buffer=120){
        if(buffer<SoundProfile.MinAudio||buffer>SoundProfile.MaxBuffer)throw new ArgumentOutOfRangeException("buffer");
        if(!CanListen(p,route))throw new IOException(L.T("Ui.Sound.DualLimit"));
        // PCM avoids depending on a phone-specific Opus encoder. One explicitly
        // requested media stream per phone, independent of any video windows.
        var info=ClientInfo(p,"--no-window --no-video --no-control --require-audio --audio-codec=raw --audio-buffer="+buffer.ToString(System.Globalization.CultureInfo.InvariantCulture)+" --verbosity=verbose "+
            (route==SoundRoute.Both?"--audio-source=playback --audio-dup":"--audio-source=output"));
        info.RedirectStandardOutput=info.RedirectStandardError=true;
        return info;
    }
    // This method is only ever passed a Process instance we created.
    internal static void StopClient(Process client){
        if(client==null)return;
        try{
            if(!client.HasExited){
                if(!client.CloseMainWindow()||!client.WaitForExit(650))client.Kill();
                client.WaitForExit(1200);
            }
        }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
    }
    internal static Process Detach(Phone p,PhoneTask task,string title,Action<Process> starting,out int display,int videoDelay=0){
        if(task==null)throw new IOException(L.T("Ui.Dock.Changed"));
        task.RequireAllowed();
        Foreground.RequireCurrent(task,Foreground.Read(p));
        if(!Control(p))throw new IOException(L.T("Ui.Dock.Permission"));
        int id=0;
        var proc=new Process{StartInfo=IndependentInfo(p,title,videoDelay)};
        proc.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs line){
            int found=Foreground.NewDisplay(line.Data);
            if(found>0)Interlocked.CompareExchange(ref id,found,0);
        };
        try{
            proc.Start();
            proc.BeginOutputReadLine();
            starting(proc);
            // A blank display may not render its first frame until the task moves.
            var clock=Stopwatch.StartNew();
            while(Volatile.Read(ref id)==0&&clock.ElapsedMilliseconds<10000&&!proc.WaitForExit(40)){}
            display=Volatile.Read(ref id);
            Foreground.Move(p,task,display,proc);
            clock.Restart();
            do{
                if(proc.WaitForExit(80))break;
                proc.Refresh();
                if(proc.MainWindowHandle!=IntPtr.Zero)return proc;
            }while(clock.ElapsedMilliseconds<6000);
            throw new IOException(L.T("Ui.Dock.WindowFailed"));
        }catch{StopClient(proc);proc.Dispose();throw;}
    }
}
