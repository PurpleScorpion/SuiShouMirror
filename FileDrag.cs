using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Threading;

// Delay CF_HDROP materialization until an external drop target requests actual paths.
// Our own panes use the in-memory selection, so an internal transfer needs no staging copy.
[ComVisible(true), InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("00000121-0000-0000-C000-000000000046")]
public interface IFileDropSource {
    [PreserveSig] int QueryContinueDrag([MarshalAs(UnmanagedType.Bool)]bool escape,int keys);
    [PreserveSig] int GiveFeedback(int effects);
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
internal sealed class FileDrag : IDataObject,IFileDropSource {
    [DllImport("ole32.dll",PreserveSig=true)]
    static extern int DoDragDrop([MarshalAs(UnmanagedType.Interface)]IDataObject data,
        [MarshalAs(UnmanagedType.Interface)]IFileDropSource source,int allowed,out int effect);
    const int Format=15;
    readonly Func<string[]> export;
    readonly System.Windows.Forms.DataObject inner=new System.Windows.Forms.DataObject();
    bool materialized,failed;
    internal FileDrag(Func<string[]> export){
        this.export=export;
        inner.SetData("FileDrop",false,new string[0]);
    }
    internal static void Start(Func<string[]> export){
        var drag=new FileDrag(export);int result;
        Marshal.ThrowExceptionForHR(DoDragDrop(drag,drag,1,out result));
    }
    public int QueryContinueDrag(bool escape,int keys){
        return escape||failed?0x40101:(keys&1)==0?0x40100:0;
    }
    public int GiveFeedback(int effects){return 0x40102;}
    public int QueryGetData(ref FORMATETC format){
        return format.cfFormat==Format&&(format.tymed&TYMED.TYMED_HGLOBAL)!=0?0:unchecked((int)0x80040064);
    }
    void Prepare(ref FORMATETC format){
        if(QueryGetData(ref format)!=0)throw new COMException("Format",unchecked((int)0x80040064));
        if(!materialized){
            materialized=true;failed=true;
            var files=export();
            if(files!=null&&files.Length>0){inner.SetData("FileDrop",false,files);failed=false;}
        }
        if(failed)throw new COMException("Cancelled",unchecked((int)0x80004004));
    }
    public void GetData(ref FORMATETC f,out STGMEDIUM m){Prepare(ref f);((IDataObject)inner).GetData(ref f,out m);}
    public void GetDataHere(ref FORMATETC f,ref STGMEDIUM m){Prepare(ref f);((IDataObject)inner).GetDataHere(ref f,ref m);}
    public IEnumFORMATETC EnumFormatEtc(DATADIR d){return ((IDataObject)inner).EnumFormatEtc(d);}
    public int GetCanonicalFormatEtc(ref FORMATETC f,out FORMATETC result){result=f;result.ptd=IntPtr.Zero;return 0x40130;}
    public void SetData(ref FORMATETC f,ref STGMEDIUM m,bool release){throw new NotImplementedException();}
    public int DAdvise(ref FORMATETC f,ADVF flags,IAdviseSink sink,out int c){c=0;return unchecked((int)0x80040003);}
    public void DUnadvise(int c){throw new NotImplementedException();}
    public int EnumDAdvise(out IEnumSTATDATA e){e=null;return unchecked((int)0x80040003);}

    internal static string StagingFolder(){
        var path=Path.Combine(Path.GetTempPath(),"SuiShouMirror-drop-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
    internal static void ScheduleCleanup(string path){
        // Explorer may read the files asynchronously, well after DoDragDrop returns.
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMinutes(30)};
        var app=System.Windows.Application.Current;
        System.Windows.ExitEventHandler exit=null;
        EventHandler clean=delegate{
            try{if(Directory.Exists(path))Directory.Delete(path,true);}
            catch(IOException){return;}catch(UnauthorizedAccessException){return;}
            timer.Stop();
            app.Exit-=exit;
        };
        timer.Tick+=clean;timer.Start();
        exit=delegate{clean(null,EventArgs.Empty);};
        app.Exit+=exit;
    }
}
