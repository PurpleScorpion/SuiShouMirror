using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

internal partial class Wizard {
    bool needsTools;
    AdbSourcePicker adbSource;
    Button stopTools;
    CancellationTokenSource toolsOperation;
    void ShowTools(){
        needsTools=true;startError=null;
        Layout(0,L.T("Ui.Tools.Title"),L.T("Ui.Tools.Intro"));
        Find<TextBlock>("Kicker").Text=L.T("Ui.Tools.Kicker");
        Find<StackPanel>("Steps").Children.Clear();
        Find<Button>("ReturnHome").Visibility=Visibility.Hidden;
        Find<TextBlock>("Connection").Text=L.T("Ui.Tools.Pending");
        Item("A",L.T("Ui.Tools.Online"),L.T("Ui.Tools.OnlineDetail"));
        if(adbSource==null){
            adbSource=new AdbSourcePicker();
            adbSource.View.Margin=new Thickness(0,1,0,13);
            adbSource.Changed+=delegate{if(!busy&&needsTools)Note("",false);};
        }
        body.Children.Add(adbSource.View);
        Item("B",L.T("Ui.Tools.Offline"),L.T("Ui.Tools.OfflineDetail"));
        var link=Btn(L.T("Ui.Tools.Terms"),delegate{
            try{openRepository(PlatformTools.Terms);}
            catch{Note(L.T("Ui.Tools.OpenFailed"));}
        });
        link.HorizontalAlignment=HorizontalAlignment.Left;
        link.Background=System.Windows.Media.Brushes.Transparent;
        body.Children.Add(link);
        stopTools=Btn(L.T("Ui.Tools.Stop"),delegate{if(toolsOperation!=null)toolsOperation.Cancel();});
        stopTools.Visibility=Visibility.Collapsed;
        left.Children.Add(stopTools);
        Bar(null,null,L.T("Ui.Tools.Download"),delegate{AcquireTools(null);},
            L.T("Ui.Tools.Import"),delegate{
                var picker=new Microsoft.Win32.OpenFileDialog{Filter="ZIP (*.zip)|*.zip",CheckFileExists=true};
                if(picker.ShowDialog(win)==true)AcquireTools(picker.FileName);
            });
        ((Button)right.Children[right.Children.Count-1]).IsDefault=false;
    }
    async void AcquireTools(string archive){
        if(!needsTools||busy||closed||quit)return;
        var op=toolsOperation=CancellationTokenSource.CreateLinkedTokenSource(updateLife.Token);
        var bar=Find<ProgressBar>("Progress");
        Lock(true);
        if(archive==null){
            body.IsEnabled=left.IsEnabled=true;
            stopTools.Visibility=Visibility.Visible;
        }
        Note(archive==null?"":L.T("Ui.Tools.Checking"),false);
        try{
            await adbSource.Acquire(archive,op.Token,value=>{
                if(closed||quit||op.IsCancellationRequested)return;
                bar.IsIndeterminate=value.Percent<0;
                bar.Value=Math.Max(0,value.Percent);
                if(value.Percent==100)stopTools.Visibility=Visibility.Collapsed;
                Note(value.Message,false);
            });
        }catch(Exception ex){
            if(!closed&&!quit){
                if(op.IsCancellationRequested)Note(L.T("Ui.Tools.Cancelled"),false);
                else Note(PlatformTools.Error(ex,adbSource.Mode));
            }
            return;
        }finally{
            toolsOperation=null;op.Dispose();
            bar.IsIndeterminate=true;bar.Value=0;
            stopTools.Visibility=Visibility.Collapsed;
            Lock(false);
        }
        if(closed||quit)return;
        needsTools=false;Note(L.T("Ui.Tools.Checking"),false);
        Init();
    }
}
