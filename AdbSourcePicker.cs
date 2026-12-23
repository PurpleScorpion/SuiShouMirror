using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

// Shared by setup, the portable prompt, the in-app guide and ZIP export.
// Only Auto is allowed to fail over to another server.
internal sealed class AdbSourcePicker {
    internal readonly StackPanel View;
    readonly TextBlock hint;
    CancellationTokenSource current;
    internal AdbSource Mode {get;private set;}
    internal event Action Changed;
    internal AdbSourcePicker(){
        using(var xml=Assembly.GetExecutingAssembly().GetManifestResourceStream("adbsource.xaml"))
            View=(StackPanel)XamlReader.Load(xml);
        hint=(TextBlock)View.FindName("Hint");
        Bind("Automatic",AdbSource.Auto);
        Bind("China",AdbSource.China);
        Bind("Global",AdbSource.Global);
    }
    void Bind(string name,AdbSource value){
        ((RadioButton)View.FindName(name)).Checked+=delegate{
            if(value==Mode)return;
            Mode=value;
            if(current!=null)current.Cancel();
            else{
                Hint(false);
                if(Changed!=null)Changed();
            }
        };
    }
    void Hint(bool active){
        hint.SetResourceReference(TextBlock.TextProperty,active?"Ui.Tools.SwitchSource":
            Mode==AdbSource.Auto?"Ui.Tools.AutoHint":Mode==AdbSource.China?"Ui.Tools.ChinaHint":"Ui.Tools.GlobalHint");
    }
    // Discard both progress and results from superseded attempts, including
    // a successful response racing a click on another source.
    async Task<PlatformTools.Package> Download(CancellationToken cancel,Action<PlatformTools.DownloadProgress> render){
        Hint(true);
        for(;;){
            cancel.ThrowIfCancellationRequested();
            var mode=Mode;
            using(var attempt=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
                current=attempt;
                try{
                    var progress=new Progress<PlatformTools.DownloadProgress>(value=>{
                        if(current==attempt&&!attempt.IsCancellationRequested)render(value);
                    });
                    var zip=await Task.Run(()=>PlatformTools.Fetch(attempt.Token,progress,mode));
                    attempt.Token.ThrowIfCancellationRequested();
                    View.IsEnabled=false;
                    return zip;
                }catch(Exception){
                    cancel.ThrowIfCancellationRequested();
                    if(!attempt.IsCancellationRequested)throw;
                    // A selection cancels just this request. Start at byte zero
                    // once the previous worker has stopped.
                }finally{current=null;}
            }
        }
    }
    internal async Task Acquire(string archive,CancellationToken cancel,Action<PlatformTools.DownloadProgress> render,
                                Action<PlatformTools.Package> save=null){
        try{
            if(archive!=null){
                View.IsEnabled=false;
                await Task.Run(()=>PlatformTools.Import(archive),cancel);
                return;
            }
            var zip=await Download(cancel,render);
            render(new PlatformTools.DownloadProgress(zip.Source,100,Mode));
            await Task.Run(()=>{
                if(save==null)PlatformTools.Install(zip);
                else save(zip);
            },cancel);
        }finally{View.IsEnabled=true;Hint(false);}
    }
}
