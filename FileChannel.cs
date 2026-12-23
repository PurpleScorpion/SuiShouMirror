using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

// Use the dedicated loopback server directly. Windows adb.exe shell pipes may
// translate CR/LF and treat 0x1a as EOF even with a raw terminal on the device.
internal sealed class FileLinkLost:IOException {
    internal FileLinkLost(string message):base(message){}
}
internal sealed class FileChannel : Stream {
    readonly NetworkStream wire;
    readonly byte[] header=new byte[5];
    readonly MemoryStream errors=new MemoryStream();
    bool exited;
    int remaining;
    FileChannel(NetworkStream wire){this.wire=wire;}
    void Exact(byte[] bytes,int offset,int count){
        while(count>0){
            int n=wire.Read(bytes,offset,count);
            if(n==0)throw new FileLinkLost(L.T("Ui.FileChannel.WaitingForTheOriginalPhoneTo"));
            count-=n;offset+=n;
        }
    }
    string ReadText(int length){
        var bytes=new byte[length];Exact(bytes,0,length);
        return Encoding.UTF8.GetString(bytes);
    }
    void Request(string service){
        byte[] bytes=Encoding.UTF8.GetBytes(service);
        if(bytes.Length>65535)throw new IOException(L.T("Ui.FileChannel.TheFilePathIsTooLong"));
        wire.Write(Encoding.ASCII.GetBytes(bytes.Length.ToString("X4")),0,4);
        wire.Write(bytes,0,bytes.Length);
        string result=ReadText(4);
        if(result=="FAIL")throw new FileLinkLost(L.T("Ui.FileChannel.PhoneConnectionUnavailable")+ReadText(Convert.ToInt32(ReadText(4),16)));
        if(result!="OKAY")throw new IOException(L.T("Ui.FileChannel.UnexpectedADBResponse"));
    }
    void Header(byte type,int count){
        header[0]=type;
        for(int i=1;i<5;i++){header[i]=(byte)count;count>>=8;}
        wire.Write(header,0,5);
    }
    public override void Write(byte[] data,int offset,int count){
        while(count>0){
            int size=Math.Min(32768,count);
            Header(0,size);wire.Write(data,offset,size);
            count-=size;offset+=size;
        }
    }
    public override int Read(byte[] data,int offset,int count){
        if(count==0||exited)return 0;
        while(remaining==0){
            Exact(header,0,5);
            int n=BitConverter.ToInt32(header,1);
            if(n<0||n>1024*1024)throw new IOException(L.T("Ui.FileChannel.InvalidADBDataLength"));
            if(header[0]==1){remaining=n;continue;}
            if(header[0]==2&&errors.Length+n<=1024*1024){
                var bytes=new byte[n];Exact(bytes,0,n);errors.Write(bytes,0,n);continue;
            }
            if(header[0]!=3||n!=1)throw new IOException(L.T("Ui.FileChannel.InvalidTransferResponseFromThePhone"));
            Exact(header,0,1);
            exited=true;
            if(header[0]==0)return 0;
            string error=Encoding.UTF8.GetString(errors.ToArray()).Trim();
            if(error.Contains("Permission denied"))throw new IOException(L.T("Ui.FileChannel.AndroidRestrictsAccessHereChooseAnother"));
            if(error.Contains("No space left"))throw new IOException(L.T("Ui.FileChannel.NotEnoughSpaceOnThePhone"));
            throw new IOException(error==""?L.T("Ui.FileChannel.PhoneOperationFailedRefreshOrReconnect"):error);
        }
        int length=Math.Min(count,remaining);
        Exact(data,offset,length);remaining-=length;
        return length;
    }
    internal static void Run(int port,string selector,string script,CancellationToken token,Action<Stream> input,Action<Stream> output){
        token.ThrowIfCancellationRequested();
        using(var client=new TcpClient(AddressFamily.InterNetwork))
        using(token.Register(()=>client.Close())){
            try{
                client.NoDelay=true;client.ReceiveTimeout=60000;client.SendTimeout=60000;
                client.Connect(IPAddress.Loopback,port);
                var channel=new FileChannel(client.GetStream());
                channel.Request(selector);
                channel.Request("shell,v2,raw:"+script);
                if(script.Contains("sha256sum"))client.ReceiveTimeout=600000;
                if(input!=null)input(channel);
                channel.Header(4,0); // CLOSE_STDIN, without closing stdout or losing shell status.
                if(output!=null)output(channel);
                if(!channel.exited)channel.CopyTo(Stream.Null);
                token.ThrowIfCancellationRequested();
            }catch(Exception ex){
                token.ThrowIfCancellationRequested();
                if(ex.GetBaseException() is SocketException)throw new FileLinkLost(L.T("Ui.FileChannel.PhoneDisconnectedWaitingToReconnect"));
                throw;
            }
        }
    }
    public override bool CanRead{get{return true;}}
    public override bool CanWrite{get{return true;}}
    public override bool CanSeek{get{return false;}}
    public override long Length{get{throw new NotSupportedException();}}
    public override long Position{get{throw new NotSupportedException();}set{throw new NotSupportedException();}}
    public override void Flush(){}
    public override void SetLength(long value){throw new NotSupportedException();}
    public override long Seek(long offset,SeekOrigin origin){throw new NotSupportedException();}
}
