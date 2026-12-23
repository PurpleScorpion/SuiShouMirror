using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal partial class Wizard {
    bool needsTools;
    void ShowTools(){
        needsTools=true;startError=null;
        Layout(0,L.T("Ui.Tools.Title"),L.T("Ui.Tools.Intro"));
        Find<TextBlock>("Kicker").Text=L.T("Ui.Tools.Kicker");
        Find<StackPanel>("Steps").Children.Clear();
        Find<Button>("ReturnHome").Visibility=Visibility.Hidden;
        Find<TextBlock>("Connection").Text=L.T("Ui.Tools.Pending");
        Item("A",L.T("Ui.Tools.Online"),L.T("Ui.Tools.OnlineDetail"));
        Item("B",L.T("Ui.Tools.Offline"),L.T("Ui.Tools.OfflineDetail"));
        var link=Btn(L.T("Ui.Tools.Terms"),delegate{
            try{openRepository(PlatformTools.Terms);}
            catch{Note(L.T("Ui.Tools.OpenFailed"));}
        });
        link.HorizontalAlignment=HorizontalAlignment.Left;
        link.Background=System.Windows.Media.Brushes.Transparent;
        body.Children.Add(link);
        Bar(null,null,L.T("Ui.Tools.Download"),delegate{AcquireTools(null);},
            L.T("Ui.Tools.Import"),delegate{
                var picker=new Microsoft.Win32.OpenFileDialog{Filter="ZIP (*.zip)|*.zip",CheckFileExists=true};
                if(picker.ShowDialog(win)==true)AcquireTools(picker.FileName);
            });
        ((Button)right.Children[right.Children.Count-1]).IsDefault=false;
    }
    async void AcquireTools(string archive){
        if(!needsTools||busy||closed||quit)return;
        Lock(true);
        Note(archive==null?L.T("Ui.Tools.Working"):L.T("Ui.Tools.Checking"),false);
        try{
            var cancel=updateLife.Token;
            var report=new Progress<PlatformTools.DownloadProgress>(value=>{
                if(!closed&&!quit&&busy&&needsTools&&!cancel.IsCancellationRequested)Note(value.Message,false);
            });
            await Task.Run(()=>PlatformTools.Prepare(archive,cancel,report));
        }catch(Exception ex){
            if(!closed&&!quit)Note(PlatformTools.Error(ex));
            return;
        }
        finally{Lock(false);}
        if(closed||quit)return;
        needsTools=false;Note(L.T("Ui.Tools.Checking"),false);
        Init();
    }
}
