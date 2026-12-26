using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

internal enum PromptKind { Delete, Unsaved, Overwrite, InUse, Error, Migrate, Cleanup, Uninstall, RemovalInfo, RemovalError, Removed, FolderError, UpdateFailed,
    RemoveAdb, AdbBusy, AdbRemoved, AdbFailed, TransferBusy }
internal enum PromptChoice { Cancel, Accept, Discard }

// The close button, Escape and Alt+F4 never commit a destructive action.
internal sealed class AppPrompt {
    public readonly Window View;
    readonly bool removal;
    internal bool Purge {get{return Get<CheckBox>("Purge").IsChecked==true;}}
    PromptChoice result=PromptChoice.Cancel;
    T Get<T>(string id) where T:FrameworkElement {return (T)View.FindName(id);}
    static Brush Ink(string hex){return (Brush)new BrushConverter().ConvertFromString("#"+hex);}
    public AppPrompt(PromptKind kind,string argument){
        removal=kind==PromptKind.Removed||kind==PromptKind.RemovalInfo||kind==PromptKind.RemovalError||kind==PromptKind.Uninstall;
        using(var s=Bridge.Resource("prompt.xaml"))View=L.Load(s);
        var accept=Get<Button>("Accept");
        var cancel=Get<Button>("Cancel");
        var discard=Get<Button>("Discard");
        string title,body,icon;
        bool destructive=kind==PromptKind.Delete||kind==PromptKind.Overwrite||kind==PromptKind.Cleanup||kind==PromptKind.Uninstall||kind==PromptKind.Migrate||kind==PromptKind.RemoveAdb;
        bool notice=kind==PromptKind.FolderError||kind==PromptKind.InUse||kind==PromptKind.Error||kind==PromptKind.RemovalInfo||
            kind==PromptKind.RemovalError||kind==PromptKind.Removed||kind==PromptKind.UpdateFailed||
            kind==PromptKind.AdbBusy||kind==PromptKind.AdbRemoved||kind==PromptKind.AdbFailed||kind==PromptKind.TransferBusy;
        switch(kind){
            case PromptKind.TransferBusy:
                title=L.T("Ui.Help.CheckForUpdates");
                body=L.T("Ui.UpdatePanel.TransferBusy");
                icon="M3 7 H21 L16 2 M21 17 H3 L8 22";
                accept.Content=L.T("Ui.UpdatePanel.OK");
                break;
            case PromptKind.RemoveAdb:
                title=L.T("Ui.Adb.Confirm");
                body=argument;
                icon="M2 6 H22 M9 6 V3 H15 V6 M5 6 L6 21 H18 L19 6 M10 10 V17 M14 10 V17";
                accept.Content=L.T("Ui.Adb.RemoveExit");
                break;
            case PromptKind.AdbBusy:
            case PromptKind.AdbFailed:
            case PromptKind.AdbRemoved:
                title=L.T(kind==PromptKind.AdbRemoved?"Ui.Adb.Removed":kind==PromptKind.AdbBusy?"Ui.Adb.Busy":"Ui.Adb.Failed");
                body=argument;
                icon=kind==PromptKind.AdbRemoved?"M3 12 L9 18 L21 5":"M12 2 A10 10 0 1 1 11.99 2 M12 7 V8 M12 11 V17";
                accept.Content=L.T(kind==PromptKind.AdbBusy?"Ui.UpdatePanel.OK":"Ui.AppPrompt.Finish");
                if(kind==PromptKind.AdbRemoved)CloseAfterSuccess(3);
                break;
            case PromptKind.Migrate:
                title=L.T("Ui.AppPrompt.SettingsFoundInDestination");
                body=L.T("Ui.AppPrompt.ExistingSettingsWillBeBackedUp")+argument;
                icon="M3 6 H10 L12 9 H21 V20 H3 Z M8 14 H16 M13 11 L16 14 13 17";
                accept.Content=L.T("Ui.AppPrompt.BackUpAndMove");
                break;
            case PromptKind.Cleanup:
                title=L.T("Ui.AppPrompt.MoveToRecycleBin");
                body=L.F("Ui.AppPrompt.OnlyTheWillBeMovedThe",argument);
                icon="M2 6 H22 M9 6 V3 H15 V6 M5 6 L6 21 H18 L19 6 M10 10 V17 M14 10 V17";
                accept.Content=L.T("Ui.Storage.MoveToRecycleBin");
                break;
            case PromptKind.UpdateFailed:
            case PromptKind.FolderError:
                title=kind==PromptKind.UpdateFailed?L.T("Ui.AppPrompt.PreviousVersionRestored"):L.T("Ui.AppPrompt.CouldntOpenConfigFolder");body=argument;
                icon="M3 6 H10 L12 9 H21 V20 H3 Z";accept.Content=L.T("Ui.Help.Close");
                break;
            case PromptKind.RemovalInfo:
            case PromptKind.RemovalError:
            case PromptKind.Removed:
                title=kind==PromptKind.Removed?L.T("Ui.AppPrompt.AppUninstalled"):kind==PromptKind.RemovalError?L.T("Ui.AppPrompt.UninstallIncomplete"):L.T("Ui.AppPrompt.UninstallInformation");
                body=argument;
                icon=kind==PromptKind.Removed?"M3 12 L9 18 L21 5":"M12 2 A10 10 0 1 1 11.99 2 M12 7 V8 M12 11 V17";
                accept.Content=kind==PromptKind.Removed?L.T("Ui.AppPrompt.Finish"):L.T("Ui.UpdatePanel.OK");
                if(kind==PromptKind.Removed){
                    // Multiline results list paths the user may want to inspect.
                    if(!argument.Contains("\n"))CloseAfterSuccess();
                    body+=L.T("Ui.AppPrompt.YouCanNowReinstallApp");
                }
                break;
            case PromptKind.Uninstall:
                title=L.T("Ui.AppPrompt.UninstallApp");
                body=L.T("Ui.AppPrompt.RemoveTheInstalledAppShortcutsMirror")+argument;
                Get<Border>("RemoveOptions").Visibility=Visibility.Visible;
                var purge=Get<CheckBox>("Purge");
                Action updateLabel=()=>accept.Content=Purge?L.T("Ui.AppPrompt.RemoveAll"):L.T("Ui.AppPrompt.KeepSettingsAndUninstall");
                purge.Checked+=delegate{updateLabel();};purge.Unchecked+=delegate{updateLabel();};
                updateLabel();
                icon="M2 6 H22 M9 6 V3 H15 V6 M5 6 L6 21 H18 L19 6 M10 10 V17 M14 10 V17";
                break;
            case PromptKind.Delete:
                title=L.T("Ui.AppPrompt.DeleteLayout");
                body=L.F("Ui.AppPrompt.WillBeDeletedOtherLayoutsAnd",argument);
                icon="M2 6 H22 M9 6 V3 H15 V6 M5 6 L6 21 H18 L19 6 M10 10 V17 M14 10 V17";
                accept.Content=L.T("Ui.AppPrompt.DeleteLayout2");
                break;
            case PromptKind.Unsaved:
                title=L.T("Ui.AppPrompt.SaveLayoutChanges");
                body=L.T("Ui.AppPrompt.SaveBeforeClosingToKeepYour");
                icon="M3 3 H17 L21 7 V21 H3 Z M8 3 V10 H16 V3 M8 21 V14 H16 V21";
                accept.Content=L.T("Ui.Layouts.SaveLayout");discard.Visibility=Visibility.Visible;
                break;
            case PromptKind.Overwrite:
                title=L.T("Ui.AppPrompt.ReplaceExistingFile");
                body=L.F("Ui.AppPrompt.AlreadyExistsReplacingItWillOverwrite",argument);
                icon="M4 8 V3 H18 L21 6 V17 H16 M3 8 H16 V21 H3 Z M7 14.5 H12 M9.5 12 L12 14.5 L9.5 17";
                accept.Content=L.T("Ui.AppPrompt.ReplaceFile");
                break;
            case PromptKind.InUse:
                title=L.T("Ui.AppPrompt.AppIsRunning");
                body=L.T("Ui.AppPrompt.SwitchToTheOpenWindowOr");
                icon="M2 4 H22 V17 H2 Z M12 17 V21 M7 21 H17";
                accept.Content=L.T("Ui.UpdatePanel.OK");
                break;
            default:
                title=L.T("Ui.AppPrompt.AppFailedToStart");
                body=L.T("Ui.AppPrompt.CheckThatAllAppFilesAre")+(string.IsNullOrEmpty(argument)?"":"\n"+argument);
                icon="M12 2 L23 21 H1 Z M12 9 V14 M12 17 V17.3";
                accept.Content=L.T("Ui.Help.Close");
                break;
        }
        View.Title=title;
        Get<TextBlock>("Heading").Text=title;
        Get<TextBlock>("Detail").Text=body;
        var glyph=Get<System.Windows.Shapes.Path>("Icon");glyph.Data=Geometry.Parse(icon);
        if(destructive||kind==PromptKind.Error||kind==PromptKind.RemovalError||kind==PromptKind.AdbFailed){
            Get<Border>("IconBox").Background=Ink("FFECE8");glyph.Stroke=Ink("C83D36");
            if(destructive)accept.Background=Ink("C63F37");
        }
        if(notice)cancel.Visibility=Visibility.Collapsed;
        Get<Grid>("DragArea").MouseLeftButtonDown+=(sender,e)=>{if(e.LeftButton==MouseButtonState.Pressed)View.DragMove();};
        cancel.Click+=delegate{View.Close();};
        Get<Button>("Close").Click+=delegate{View.Close();};
        accept.Click+=delegate{result=PromptChoice.Accept;View.Close();};
        discard.Click+=delegate{result=PromptChoice.Discard;View.Close();};
        View.PreviewKeyDown+=(sender,e)=>{if(e.Key==Key.Escape){e.Handled=true;View.Close();}};
        View.Loaded+=delegate{(destructive?cancel:accept).Focus();};
    }
    void CloseAfterSuccess(int seconds=10){
        var label=Get<TextBlock>("Countdown");
        label.Visibility=Visibility.Visible;
        label.Text=L.F("Ui.AppPrompt.ClosesInS",seconds);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=delegate{
            if(--seconds==0){timer.Stop();View.Close();return;}
            label.Text=L.F("Ui.AppPrompt.ClosesInS",seconds);
        };
        View.ContentRendered+=delegate{timer.Start();};
        View.Closed+=delegate{timer.Stop();};
    }
    void ShowStandaloneRemoval(){
        View.ShowInTaskbar=true;
        View.ShowActivated=true;
        using(var icon=System.Drawing.Icon.ExtractAssociatedIcon(Installation.Self)){
            if(icon!=null)View.Icon=System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        }
#if TEST
        View.WindowStartupLocation=WindowStartupLocation.Manual;
        View.Left=-14000;View.Top=-14000;
#endif
        // The worker is a separate process with no tray icon or visible owner.
        // Bring it forward once, then allow normal stacking with other windows.
        View.Topmost=true;
        View.ContentRendered+=delegate{
            View.Activate();
            View.Topmost=false;
        };
    }
    public PromptChoice Show(Window owner){
        if(owner!=null&&owner.IsVisible)View.Owner=owner;
        else{
            if(View.WindowStartupLocation!=WindowStartupLocation.Manual)View.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            if(removal)ShowStandaloneRemoval();
        }
        View.ShowDialog();
        return result;
    }
}
