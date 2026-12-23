using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

internal static partial class PlatformTools {
    internal static string Export(string folder,CancellationToken cancel,Package zip){
        // Preserve both the original ZIP bytes and the URL that supplied them.
        cancel.ThrowIfCancellationRequested();
        var path=Path.Combine(folder,ArchiveName);
        if(File.Exists(path)){
            Profile.Plain(path);
            if(Installation.Digest(path).Equals(GoogleHash,StringComparison.OrdinalIgnoreCase))return path;
            throw new IOException(L.T("Ui.Tools.ZipExists"));
        }
        string tmp=Path.Combine(folder,".adb-"+Guid.NewGuid().ToString("N")+".part");
        bool created=false;
        try{
            using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;
                file.Write(zip.Bytes,0,zip.Bytes.Length);
            }
            MirrorRelease.MarkDownload(tmp,zip.Source);
            cancel.ThrowIfCancellationRequested();
            File.Move(tmp,path);
            created=false;
            return path;
        }finally{if(created)File.Delete(tmp);}
    }
}

// A portable launch asks before contacting Google. Closing this window starts neither
// the tray icon nor the ADB server. Help can also open it just to save a ZIP.
internal sealed class ToolsDialog {
    internal readonly Window View;
    internal readonly LanguageMenu Language;
    internal readonly AdbSourcePicker Source=new AdbSourcePicker();
    readonly bool exportOnly;
    CancellationTokenSource pending;
    bool closed,ready;
    string savedPath;
    internal bool Busy {get{return pending!=null;}}
    internal T Get<T>(string name) where T:FrameworkElement{return (T)View.FindName(name);}
    internal static bool EnsurePortable(){
        if(PlatformTools.Ready)return true;
        var app=Application.Current;
        var previous=app.ShutdownMode;
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try{
            var dialog=new ToolsDialog(false);
            dialog.View.ShowDialog();
            return dialog.ready;
        }finally{app.ShutdownMode=previous;}
    }
    internal ToolsDialog(bool saveOnly){
        exportOnly=saveOnly;
        using(var data=Bridge.Resource("tools.xaml"))View=L.Load(data);
        View.MaxWidth=SystemParameters.WorkArea.Width;
        View.MaxHeight=SystemParameters.WorkArea.Height;
        Get<StackPanel>("SourceRow").Children.Add(Source.View);
        Source.Changed+=delegate{if(!Busy)Status("",false);};
        Language=new LanguageMenu(View,"ToolLanguage",SelectLanguage);
        Get<Button>("ToolLanguage").Visibility=saveOnly?Visibility.Collapsed:Visibility.Visible;
        Get<Grid>("Actions").Visibility=saveOnly?Visibility.Collapsed:Visibility.Visible;
        Get<TextBlock>("Archives").Visibility=saveOnly?Visibility.Collapsed:Visibility.Visible;
        Get<Border>("SaveArea").Visibility=saveOnly?Visibility.Visible:Visibility.Collapsed;
        Get<Button>("SaveLink").Visibility=saveOnly?Visibility.Collapsed:Visibility.Visible;
        Get<Button>("Fetch").Click+=delegate{Acquire(null,null);};
        Get<Button>("Import").Click+=delegate{
            var choose=new Microsoft.Win32.OpenFileDialog{Filter="ZIP (*.zip)|*.zip",CheckFileExists=true};
            if(choose.ShowDialog(View)==true)Acquire(choose.FileName,null);
        };
        Get<Button>("SaveLink").Click+=delegate{PickExportFolder();};
        Get<Button>("SaveZip").Click+=delegate{PickExportFolder();};
        Get<Button>("Terms").Click+=delegate{
            try{Process.Start(new ProcessStartInfo(PlatformTools.Terms){UseShellExecute=true});}
            catch{Status(L.T("Ui.Tools.OpenFailed"),true);}
        };
        Get<Button>("Dismiss").Click+=delegate{View.Close();};
        Get<Button>("Stop").Click+=delegate{if(pending!=null)pending.Cancel();};
        Get<Grid>("Drag").MouseLeftButtonDown+=delegate{if(Mouse.LeftButton==MouseButtonState.Pressed)View.DragMove();};
        View.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;if(Busy)pending.Cancel();else View.Close();}};
        View.Closed+=delegate{closed=true;if(Busy)pending.Cancel();};
        Refresh();
    }
    void SelectLanguage(string choice){
        if(Busy||exportOnly)return;
        try{L.Save(Profile.Portable,choice);}
        catch(Exception e){Status(L.T("Ui.Wizard.CouldntSaveYourLanguagePreference")+e.Message,true);return;}
        L.Select(choice);Refresh();
    }
    void Refresh(){
        Language.Refresh();
        View.Title=L.T("Ui.Wizard.ProductName")+" · "+L.T(exportOnly?"Ui.Tools.Save":"Ui.Tools.Title");
        Get<TextBlock>("Heading").Text=L.T(exportOnly?"Ui.Tools.Save":"Ui.Tools.Title");
        Get<TextBlock>("Intro").Text=L.T(exportOnly?"Ui.Tools.SaveDetail":"Ui.Tools.Intro");
        Status(savedPath==null?"":L.F("Ui.Tools.Saved",savedPath),false);
    }
    void PickExportFolder(){
        if(Busy)return;
        try{
            var folder=Profile.Pick(View,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),L.T("Ui.Tools.SaveFolder"));
            if(folder!=null)Acquire(null,folder);
        }catch{Status(L.T("Ui.Tools.FolderError"),true);}
    }
    void Status(string text,bool error){
        var message=Get<TextBlock>("Status");
        message.Text=text;
        message.Foreground=(Brush)new BrushConverter().ConvertFromString(error?"#A63D1C":"#07695C");
        message.Visibility=text==""?Visibility.Collapsed:Visibility.Visible;
    }
    void Working(bool active){
        foreach(var name in new[]{"Actions","SaveArea","SaveLink","ToolLanguage"})Get<FrameworkElement>(name).IsEnabled=!active;
        Get<Grid>("ProgressRow").Visibility=active?Visibility.Visible:Visibility.Collapsed;
    }
    internal async void Acquire(string file,string exportFolder){
        if(Busy||closed)return;
        var op=pending=new CancellationTokenSource();
        var progress=Get<ProgressBar>("Progress");
        progress.Value=0;progress.IsIndeterminate=true;
        Working(true);
        Status(file==null?"":L.T("Ui.Tools.Checking"),false);
        var stop=Get<Button>("Stop");
        stop.Visibility=file==null?Visibility.Visible:Visibility.Collapsed;
        Action<PlatformTools.DownloadProgress> report=value=>{
            if(closed||pending!=op||op.IsCancellationRequested)return;
            progress.IsIndeterminate=value.Percent<0;progress.Value=Math.Max(0,value.Percent);
            if(value.Percent==100)stop.Visibility=Visibility.Collapsed;
            Status(value.Message,false);
        };
        try{
            if(exportFolder!=null){
                await Source.Acquire(null,op.Token,report,zip=>savedPath=PlatformTools.Export(exportFolder,op.Token,zip));
                if(!closed)Status(L.F("Ui.Tools.Saved",savedPath),false);
            }else{
                await Source.Acquire(file,op.Token,report);
                if(!closed){ready=true;View.Close();}
            }
        }catch(Exception e){
            if(!closed){
                string message=PlatformTools.Error(e,Source.Mode);
                if(op.IsCancellationRequested)message=L.T("Ui.Tools.Cancelled");
                else if(e.Message==L.T("Ui.Tools.ZipExists"))message=e.Message;
                else if(exportOnly&&Source.Mode==AdbSource.Auto&&e is System.Net.WebException)message=L.T("Ui.Tools.ExportError");
                Status(message,!op.IsCancellationRequested);
            }
        }finally{
            pending=null;op.Dispose();
            if(!closed)Working(false);
        }
    }
}
