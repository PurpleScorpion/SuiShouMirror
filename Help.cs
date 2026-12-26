using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

internal partial class Wizard {
    void Help(){
        Action next=null;
        var dialog=HelpDialog(action=>next=action);
        if(dialog.ShowDialog()==true&&next!=null)next();
    }
    Window HelpDialog(Action<Action> select){
        Window dialog;
        using(var stream=Bridge.Resource("help.xaml"))dialog=L.Load(stream);
        dialog.Owner=win;
        dialog.MaxHeight=SystemParameters.WorkArea.Height;
        dialog.MaxWidth=SystemParameters.WorkArea.Width;
        dialog.Resources[typeof(Button)]=win.Resources[typeof(Button)];
        SetupButtonFocus(dialog);
        foreach(string name in new[]{"TitleDrag","HelpDrag"})
            ((UIElement)dialog.FindName(name)).MouseLeftButtonDown+=delegate{
                if(Mouse.LeftButton==MouseButtonState.Pressed)dialog.DragMove();
            };
        var shortcutSummary=(TextBlock)dialog.FindName("HelpHotkey");
        shortcutSummary.Text=HotText+" · "+ImmersiveText;
        if(shortcutSummary.Text.Length>17||!hideKey.Enabled||!immersiveKey.Enabled||hotId==0)
            ((Border)shortcutSummary.Parent).Visibility=Visibility.Collapsed;
        ((Button)dialog.FindName("HelpBoss")).ToolTip=L.T("Ui.Tray.HideShortcut")+"  "+HotText+"    ·    "+L.T("Ui.Keys.Immersive")+"  "+ImmersiveText;
        ((Button)dialog.FindName("HelpBoss")).Click+=delegate{select(KeySettings);dialog.DialogResult=true;};
        ((Button)dialog.FindName("HelpUpdate")).Click+=delegate{select(()=>ManualUpdate(true));dialog.DialogResult=true;};
        var remove=(Button)dialog.FindName("HelpUninstall");
        Action removeAction=RequestRemoval;
        if(!Installation.Installed){
            ((TextBlock)dialog.FindName("RemovalLabel")).SetResourceReference(TextBlock.TextProperty,"Ui.Adb.Remove");
            remove.SetResourceReference(System.Windows.Automation.AutomationProperties.NameProperty,"Ui.Adb.Remove");
            remove.SetResourceReference(FrameworkElement.ToolTipProperty,"Ui.Adb.PortableHint");
            removeAction=RequestAdbRemoval;
        }
        remove.Click+=delegate{select(removeAction);dialog.DialogResult=true;};
        ((Button)dialog.FindName("HelpFolder")).Click+=delegate{
            try{OpenProfileFolder();}
            catch(Exception e){new AppPrompt(PromptKind.FolderError,e.Message).Show(dialog);}
        };
        ((Button)dialog.FindName("HelpCleanup")).Click+=delegate{CleanupDialog(null,dialog).ShowDialog();};
        var saveAdb=(Button)dialog.FindName("HelpAdb");
        saveAdb.Click+=delegate{
            var box=new ToolsDialog(true);
            box.View.Owner=dialog;
            box.View.WindowStartupLocation=WindowStartupLocation.CenterOwner;
            box.View.ShowDialog();
        };
        var topics=(StackPanel)dialog.FindName("Topics");
        var sections=(StackPanel)dialog.FindName("TopicBody");
        Action<bool> active=null;
        var notices=new NoticePage(dialog,openRepository);
        Action<string,string,string,string,Action> topic=(name,caption,path,tip,render)=>{
            var icon=new Path{Data=Geometry.Parse(path),StrokeThickness=1.6,StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,VerticalAlignment=VerticalAlignment.Center,Width=23};
            var row=new StackPanel{Orientation=Orientation.Horizontal,Width=L.Chinese?120:143};
            row.Children.Add(icon);
            row.Children.Add(new Viewbox{StretchDirection=StretchDirection.DownOnly,MaxWidth=row.Width-31,Margin=new Thickness(8,0,0,0),
                Child=new TextBlock{Text=caption,VerticalAlignment=VerticalAlignment.Center}});
            var button=new Button{Content=row,Padding=new Thickness(4),Margin=new Thickness(0,0,0,3),MinHeight=37};
            System.Windows.Automation.AutomationProperties.SetName(button,name);
            if(caption!=name)button.ToolTip=name;
            Action<bool> highlight=selected=>{
                button.Foreground=icon.Stroke=C(selected?"FFFFFF":"305650");
                button.Background=selected?C("08796B"):Brushes.Transparent;
            };
            highlight(false);
            Action show=()=>{
                if(active!=null)active(false);
                active=highlight;highlight(true);
                saveAdb.Visibility=name==L.T("Ui.Home.Connect")?Visibility.Visible:Visibility.Collapsed;
                ((TextBlock)dialog.FindName("TopicTitle")).Text=name;
                ((TextBlock)dialog.FindName("TopicTip")).Text=tip;
                notices.CloseText();
                sections.Children.Clear();
                render();
                ((ScrollViewer)dialog.FindName("TopicScroll")).ScrollToTop();
            };
            button.Click+=delegate{show();};
            topics.Children.Add(button);
            if(active==null)show();
        };
        Action<string,string,string,string[],bool> add=(name,path,tip,items,keys)=>{
            topic(name,name,path,tip,delegate{
                if(name==L.T("Ui.Help.SettingsCleanup"))sections.Children.Add(ConfigCard(dialog));
                bool compact=!keys&&(items.Length>6||name==L.T("Ui.Dock.Tools"));
                for(int i=0;i<items.Length;i+=2){
                    var line=new DockPanel{Margin=new Thickness(0,0,0,keys?11:compact?10:18)};
                    var label=Txt(keys?items[i]:(i/2+1).ToString(),13,"076D5F",true);
                    label.HorizontalAlignment=HorizontalAlignment.Center;
                    var chip=Box(keys?(UIElement)new Viewbox{Child=label,StretchDirection=StretchDirection.DownOnly,Margin=new Thickness(5,0,5,0)}:label,
                        keys?"F3F7F7":"E1F3ED",0);
                    chip.Width=keys?(L.Chinese?120:135):26;chip.Height=keys?33:26;
                    chip.CornerRadius=new CornerRadius(keys?7:9);
                    chip.Margin=new Thickness(0,0,13,0);
                    chip.VerticalAlignment=VerticalAlignment.Top;
                    if(keys){chip.BorderBrush=C("DCE7E4");chip.BorderThickness=new Thickness(1,1,1,2);}
                    line.Children.Add(chip);
                    var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                    if(!keys)text.Children.Add(Txt(items[i],16,"183D38",true));
                    var detail=Txt(items[i+1],compact?13:14,"47615F");
                    detail.TextWrapping=TextWrapping.Wrap;detail.LineHeight=compact?21:23;
                    detail.Margin=new Thickness(0,keys?0:4,0,0);
                    text.Children.Add(detail);line.Children.Add(text);sections.Children.Add(line);
                }
            });
        };
        add(L.T("Ui.Home.Connect"),"M5 1 H15 Q17 1 17 3 V18 Q17 20 15 20 H5 Q3 20 3 18 V3 Q3 1 5 1 Z M8 17 H12",
            L.T("Ui.Help.PairAgainOnEachNewPC"),new[]{
            L.T("Ui.Help.ConnectBothDevicesToTheSame"),L.T("Ui.Help.UseTrustedWiFiOnThe"),
            L.T("Ui.Help.EnableWirelessDebuggingOnThePhone"),L.T("Ui.Help.SelectPairPhoneOnTheHome"),
            L.T("Ui.Help.PairWithTheScannerInWireless"),L.T("Ui.Help.OnThePhoneTapPairDevice")
        },false);
        add(L.T("Ui.Help.Mirroring"),"M1 3 H19 V15 H1 Z M10 15 V19 M6 19 H14",
            L.T("Ui.Help.OpenFilesToDragFilesAnd"),new[]{
            L.T("Ui.Wizard.Mirroring"),L.T("Ui.Help.MirrorControlSupportsClickingDraggingAnd"),
            L.T("Ui.Wizard.QuickLaunch"),L.T("Ui.Help.TheAppOnlyChecksForFanqie"),
            L.F("Ui.Frame.Immersive",ImmersiveText),L.T("Ui.Frame.Guide"),
            L.T("Ui.Help.ScreenOffAndKeepOnTop"),L.T("Ui.Help.WithControlEnabledTurnOnScreen")
        },false);
        add(L.T("Ui.Dock.Tools"),"M1 2 H16 V6 M1 2 V14 H5 M8 9 H20 V19 H8 Z M11 12 H17",
            L.T("Ui.Nav.Title")+" · "+L.T("Ui.Nav.Hint"),new[]{
            L.T("Ui.Dock.Detach")+" · "+L.T("Ui.Guard.Title"),L.T("Ui.Dock.Help")+" "+L.T("Ui.Guard.Help"),
            L.T("Ui.Sound.Title"),L.T("Ui.Sound.Help")+" "+L.T("Ui.Sound.Guide"),
            L.T("Ui.Sound.Monitor"),L.T("Ui.Sound.Diagnostics")
        },false);
        add(L.T("Ui.Wizard.KeyMapping"),"M1 4 H20 V17 H1 Z M5 8 H6 M10 8 H11 M15 8 H16 M7 13 H14",
            L.T("Ui.Help.PressAKeyToAddIt"),new[]{
            L.T("Ui.Help.StartMapping"),L.T("Ui.Help.StartMirroringSelectKeyMappingOn"),
            "F8",L.T("Ui.Help.ShowOrHideKeyHints"),
            "F9",L.T("Ui.Help.EnterCameraControlPressAgainTo"),
            L.T("Ui.Help.HoldAlt"),L.T("Ui.Help.ReleaseTheMouseTemporarilyLetGo"),
            "Esc",L.T("Ui.Help.SendTheAndroidBackAction"),
            L.T("Ui.Help.Space"),L.T("Ui.Help.InFanqieReaderPressForThe")
        },true);
        add(L.T("Ui.Help.TrayShortcuts"),"M2 3 H18 V17 H2 Z M2 7 H18 M12 13 H15",
            L.T("Ui.Help.SelectHideShortcutBelowToChange"),new[]{
            L.T("Ui.Help.CloseMainWindow"),L.T("Ui.Help.TheAppMovesToTheSystem"),
            L.T("Ui.Help.QuitTheApp"),L.T("Ui.Help.RightClickTheTrayIconAnd"),
            HotText,L.T("Ui.Help.HideOrRestoreTheMainWindow"),
            ImmersiveText,L.T("Ui.Keys.ToggleWindow"),
            L.T("Ui.Help.LeftAltO"),L.T("Ui.Help.TurnOffThePhoneScreenFrom"),
            L.T("Ui.Help.LeftAltShiftO"),L.T("Ui.Help.WakeThePhoneScreenFromA")
        },true);
        add(L.T("Ui.Help.Troubleshooting"),"M10 1 A9 9 0 1 0 10.01 1 M7 7 C7 3.5 13 3.5 13 7 C13 9 10 9 10 12 M10 15 V15.3",
            L.T("Ui.Help.OnceConnectedOpenDetailsToSee"),new[]{
            L.T("Ui.Help.PairedPhoneNotFound"),L.T("Ui.Help.KeepTheScreenAwakeAndRestart"),
            L.T("Ui.Help.QRPairingFails"),L.T("Ui.Help.UseTheSixDigitPairingCode"),
            L.T("Ui.Help.ClicksDontWorkOrTheScreen"),L.T("Ui.Help.SelectMirrorControlIfTapsFail")
        },false);
        add(L.T("Ui.Help.Privacy"),"M10 1 L18 4 V10 Q18 16 10 20 Q2 16 2 10 V4 Z M6 10 L9 13 14 7",
            L.T("Ui.Help.OnlyPairOnTrustedPCsAnd"),new[]{
            L.T("Ui.Help.WhatAccessDoesPairingGrant"),L.T("Ui.Help.PairingLetsThisPCDebugThe"),
            L.T("Ui.Help.HowDoIRevokeAccess"),L.T("Ui.Help.InWirelessDebuggingPairedDevicesTap"),
            L.T("Ui.Help.WhereAreComponentsStored"),L.T("Ui.Help.TheAppRunsLocallyAndDoesnt"),
            L.T("Ui.Dock.Active"),L.T("Ui.Dock.Privacy")
        },false);
        add(L.T("Ui.Help.SettingsCleanup"),"M1 4 H8 L10 7 H19 V17 H1 Z M6 12 H14 M10 9 V15",
            L.T("Ui.Help.SelectCleanUpBelowToChoose"),new[]{
            L.T("Ui.Help.BackUpLayoutsAndPreferences"),L.T("Ui.Help.SelectConfigFolderBelowBackUp"),
            L.T("Ui.Help.MoveYourSettings"),L.T("Ui.Help.SelectChangeLocationChooseAFolder")
        },false);
        add(L.T("Ui.Help.Updates"),"M18 8 A8 8 0 1 0 18 13 M18 2 V8 H12",
            L.F("Ui.Help.VersionByDefaultTheAppChecks",DisplayVersion),new[]{
            L.T("Ui.Help.ChooseWhereToCheck"),L.T("Ui.Help.SelectCheckForUpdatesBelowOr"),
            L.T("Ui.Help.ChooseADownloadSource"),L.T("Ui.Help.SelectUpdateNowAutoTriesCNB"),
            L.T("Ui.Help.SwitchToTheNewVersion"),L.T("Ui.Help.AnInstalledCopyUpgradesInPlace")
        },false);
        topic(L.T("Ui.Notices.Title"),L.T("Ui.Notices.Nav"),
            "M3 1 H13 L18 6 V19 H3 Z M13 1 V6 H18 M6 9 H14 M6 12 H14 M6 15 H11",
            L.T("Ui.Notices.Tip"),()=>notices.ShowIndex(sections));
        return dialog;
    }
}
