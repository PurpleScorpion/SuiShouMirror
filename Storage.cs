using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Interop;
using System.Threading.Tasks;

internal partial class Wizard {
    bool removalOpen;
    void RequestRemoval(){
        if(removalOpen||quit||closed)return;
        removalOpen=true;
        try{
            var modal=win.OwnedWindows.Cast<Window>().LastOrDefault(w=>w.IsVisible);
            if(modal!=null||Projecting||busy||transfer!=null){
                new AppPrompt(PromptKind.RemovalInfo,"请先结束投屏、下载或其他正在进行的操作，关闭打开的对话框，再点「使用帮助 → 卸载」。").Show(modal??win);
                return;
            }
            if(QueueRemoval(win))ExitTray();
        }catch(Exception e){new AppPrompt(PromptKind.RemovalError,e.GetBaseException().Message).Show(win);}
        finally{removalOpen=false;}
    }
    static bool QueueRemoval(Window owner){
        string active=Installation.Active;
        if(!Profile.Same(active,Installation.Self)){
            string message=Installation.Installed?"请从控制面板的「程序和功能」卸载当前安装版。":
                "当前运行的是便携版。右键托盘图标选择「退出随手投屏」，再删除便携 EXE 即可。配置会保留。";
            new AppPrompt(PromptKind.RemovalInfo,message).Show(owner);
            return false;
        }
        var plan=new Removal(Path.GetTempPath());
        var prompt=new AppPrompt(PromptKind.Uninstall,plan.Locations);
        if(prompt.Show(owner)!=PromptChoice.Accept)return false;
        string digest=Installation.Digest(active);
        if(digest!=Installation.Get("File:"+Path.GetFileName(active)))throw new IOException("程序文件与安装记录不符，已取消卸载。");
        // The installed image stays locked until the main process exits. Pass the confirmed
        // target through the child process's stdin, then let it wait for the application mutex.
        string copy=Path.Combine(Path.GetTempPath(),"SuiShouMirror-Uninstall-"+Guid.NewGuid().ToString("N")+".exe");
        File.Copy(active,copy,false);
        using(var worker=Process.Start(new ProcessStartInfo(copy,"--remove-confirm"){
            WorkingDirectory=Path.GetTempPath(),UseShellExecute=false,RedirectStandardInput=true,CreateNoWindow=true
        })){
            if(worker==null)throw new IOException("无法启动卸载程序。");
            using(var input=worker.StandardInput.BaseStream){
                var data=System.Text.Encoding.UTF8.GetBytes(active+"\n"+digest+"\n"+LocalPid+"\n"+(prompt.Purge?"purge":"keep")+"\n"+plan.Fingerprint);
                input.Write(data,0,data.Length);
            }
        }
        return true;
    }
    // Keep the mutex through confirmation and disk changes, never through the result dialog.
    static int RunRemoval(System.Threading.Mutex gate,Func<string> operation){
        string status;
        bool failed=false;
        try{status=operation();}
        catch(Exception e){status=e.GetBaseException().Message;failed=true;}
        finally{gate.ReleaseMutex();}
        if(status!=null)new AppPrompt(failed?PromptKind.RemovalError:PromptKind.Removed,status).Show(null);
        return failed?1:0;
    }
    static string FinishRemoval(){
        string active=Installation.Active;
        int parent;
        string choice;
        var plan=new Removal(Path.GetTempPath());
        using(var input=new StreamReader(Console.OpenStandardInput(),System.Text.Encoding.UTF8)){
            if(!Console.IsInputRedirected||!File.Exists(active)||Profile.Same(active,Installation.Self)||
               !Profile.Same(input.ReadLine(),active)||input.ReadLine()!=Installation.Digest(Installation.Self)||
               !int.TryParse(input.ReadLine(),out parent)||parent<=0||
               !new[]{"purge","keep"}.Contains(choice=input.ReadLine())||input.ReadLine()!=plan.Fingerprint)
                throw new IOException("未找到已确认的卸载请求，请从控制面板重新卸载。");
        }
        // Releasing the mutex can precede Windows unlocking the executable.
        try{
            using(var caller=Process.GetProcessById(parent))
                if(!caller.WaitForExit(10000))throw new IOException("程序仍在退出，请稍后再试。");
        }catch(ArgumentException){ /* Already exited. */ }
        if(Installation.Digest(active)!=Installation.Digest(Installation.Self))
            throw new IOException("安装版本已改变，请从控制面板重新卸载。");
        return plan.Run(active,choice=="purge");
    }
    static void ReleaseWorker(){
        if(!Removal.IsWorker(Installation.Self)||!Profile.Same(Installation.Here,Path.GetTempPath().TrimEnd('\\')))return;
        try{
            // Fixed script, no paths or commands interpolated into its source.
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoLogo -NoProfile -NonInteractive -Command -"){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                WorkingDirectory=Path.GetTempPath()
            };
            info.EnvironmentVariables["SSM_WORKER_PID"]=LocalPid.ToString();
            info.EnvironmentVariables["SSM_WORKER_NAME"]=Path.GetFileName(Installation.Self);
            info.EnvironmentVariables["SSM_WORKER_HASH"]=Installation.Digest(Installation.Self);
            using(var source=Bridge.Resource("remove-worker.ps1"))
            using(var worker=Process.Start(info))
            using(var input=worker.StandardInput.BaseStream){
                source.CopyTo(input);input.WriteByte(10);input.WriteByte(10);
            }
        }catch(Exception){
            new AppPrompt(PromptKind.RemovalInfo,"Windows 未能清除临时卸载文件，退出后可手动删除。\n"+Installation.Self).Show(null);
        }
    }
    static Button SmallAction(string title,Action action=null,bool primary=false){
        var b=Btn(title,action,primary);
        b.MinHeight=32;b.FontSize=13;b.Padding=new Thickness(11,5,11,5);
        return b;
    }
    void OpenProfileFolder(){
        string current=Path.GetDirectoryName(memoryPath);
        Directory.CreateDirectory(current);
        Process.Start(new ProcessStartInfo(current){UseShellExecute=true,Verb="open"});
    }
    FrameworkElement ConfigCard(Window owner){
        string current=Path.GetDirectoryName(memoryPath),target=current;
        var area=new StackPanel();
        var heading=new DockPanel();
        var reset=SmallAction("恢复默认位置");
        reset.Background=Brushes.Transparent;reset.MinHeight=23;reset.Padding=new Thickness(2,0,2,0);
        DockPanel.SetDock(reset,Dock.Right);heading.Children.Add(reset);
        heading.Children.Add(Txt("配置文件夹    ·    "+(Installation.Installed?"安装版":"便携版"),15,"143E39",true));area.Children.Add(heading);
        var path=Txt("",13,"456561");path.TextTrimming=TextTrimming.CharacterEllipsis;
        path.TextWrapping=TextWrapping.NoWrap;path.Margin=new Thickness(0,5,0,9);area.Children.Add(path);
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        var state=Txt("",13,"99531F");state.TextWrapping=TextWrapping.Wrap;
        var save=SmallAction("保存位置",null,true);
        save.Margin=new Thickness(8,0,0,0);
        Action display=()=>{
            state.Foreground=C("99531F");path.Text=target;path.ToolTip=target;
            reset.Visibility=Profile.Same(target,profileHome)?Visibility.Collapsed:Visibility.Visible;
            state.Text=Profile.Same(current,target)?"":"点「保存位置」复制现有配置，原文件会保留。";
            state.Visibility=save.Visibility=state.Text==""?Visibility.Collapsed:Visibility.Visible;
        };
        Action<Exception> error=e=>{state.Foreground=C("99531F");state.Text="操作失败，原配置仍保留。"+e.Message;state.Visibility=Visibility.Visible;};
        reset.Click+=delegate{target=profileHome;display();};
        var choose=SmallAction("更改位置",()=>{
            try{
                string folder=Profile.Pick(owner,target,"选择存放配置和键位布局的目录");
                if(folder!=null){target=Profile.Normalize(folder);display();}
            }catch(Exception e){error(e);}
        });
        choose.Background=Brushes.White;choose.HorizontalAlignment=HorizontalAlignment.Left;row.Children.Add(choose);
        row.Children.Add(save);area.Children.Add(row);area.Children.Add(state);display();
        save.Click+=delegate{
            if(Profile.Same(current,target))return;
            try{
                bool conflict=Profile.Conflict(current,target);
                if(conflict&&new AppPrompt(PromptKind.Migrate,target).Show(owner)!=PromptChoice.Accept)return;
                Profile.Change(profileHome,current,target,conflict);
                memoryPath=Path.Combine(target,"last-phone.txt");
                current=target;display();
                state.Text="已保存到新位置，原文件已保留。";state.Foreground=C("08796B");state.Visibility=Visibility.Visible;
            }catch(Exception e){error(e);}
        };
        return Box(area,"EFF6F4",13);
    }

    Window CleanupDialog(IEnumerable<string> locations=null,Window owner=null){
        var dialog=new Window{Title="随手投屏 · 清理旧版",Owner=owner??win,Width=662,Height=510,
            MaxHeight=SystemParameters.WorkArea.Height,MaxWidth=SystemParameters.WorkArea.Width,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            AllowsTransparency=true,ShowInTaskbar=false,Background=Brushes.Transparent,FontFamily=win.FontFamily,UseLayoutRounding=true};
        dialog.Resources[typeof(Button)]=win.Resources[typeof(Button)];SetupButtonFocus(dialog);
        var panel=new DockPanel{Margin=new Thickness(24,20,24,22)};
        var head=new DockPanel{Background=Brushes.Transparent};
        head.MouseLeftButtonDown+=delegate{if(Mouse.LeftButton==MouseButtonState.Pressed)dialog.DragMove();};
        var exit=SmallAction("×",()=>dialog.Close());exit.FontSize=19;exit.Width=32;exit.Padding=new Thickness(0);exit.IsCancel=true;exit.ToolTip="关闭";
        DockPanel.SetDock(exit,Dock.Right);head.Children.Add(exit);
        head.Children.Add(Txt("清理旧版",22,"153D38",true));DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
        var intro=Txt("检查程序目录、桌面、下载和更新目录，仅列出比 "+DisplayVersion+" 更早的程序与安装包。可添加其他文件夹，仅检查该层。",13,"486961");
        intro.TextWrapping=TextWrapping.Wrap;intro.Margin=new Thickness(0,8,0,14);
        DockPanel.SetDock(intro,Dock.Top);panel.Children.Add(intro);
        var items=new StackPanel();
        var stock=new List<CheckBox>();
        var roots=new List<string>(locations??OldPackage.Locations());
        var footer=new DockPanel{Margin=new Thickness(0,15,0,0)};
        var total=Txt("",13,"41665F",true);
        var notice=Txt("",13,"885019");notice.TextWrapping=TextWrapping.Wrap;
        var add=SmallAction("添加文件夹");
        var clean=SmallAction("移至回收站",null,true);clean.Margin=new Thickness(10,0,0,0);
        var again=SmallAction("刷新");again.Margin=new Thickness(10,0,0,0);
        DockPanel.SetDock(clean,Dock.Right);footer.Children.Add(clean);
        DockPanel.SetDock(again,Dock.Right);footer.Children.Add(again);
        DockPanel.SetDock(add,Dock.Right);footer.Children.Add(add);footer.Children.Add(total);
        DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
        DockPanel.SetDock(notice,Dock.Bottom);panel.Children.Add(notice);
        panel.Children.Add(new ScrollViewer{Content=items,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false});
        var card=Box(panel,"FFFFFF",0);card.CornerRadius=new CornerRadius(18);card.Margin=new Thickness(14);
        card.Effect=new System.Windows.Media.Effects.DropShadowEffect{ShadowDepth=3,BlurRadius=18,Opacity=.22};
        var surface=new Grid();surface.Children.Add(card);dialog.Content=surface;
        Func<OldPackage[]> selectedFiles=()=>stock.Where(c=>c.IsChecked==true).Select(c=>(OldPackage)c.Tag).ToArray();
        Action summary=()=>{
            var selected=selectedFiles();clean.IsEnabled=selected.Length>0;
            total.Text="已选 "+selected.Length+" / "+stock.Count+" 项    "+(selected.Sum(p=>p.Bytes)/1048576d).ToString("0.0")+" MB";
        };
        Func<Task> refresh=async ()=>{
            add.IsEnabled=again.IsEnabled=clean.IsEnabled=false;total.Text="正在核对文件版本…";
            stock.Clear();items.Children.Clear();
            var failed=new List<string>();
            try{
                var files=await Task.Run(()=>OldPackage.Scan(roots,DisplayVersion,failed));
                if(!dialog.IsVisible)return;
                foreach(var file in files){
                    var box=new StackPanel();
                    box.Children.Add(Txt(Path.GetFileName(file.PathName)+"    ·    "+file.Kind+"    "+(file.Bytes/1048576d).ToString("0.0")+" MB",14,"18433C",true));
                    var detail=Txt(file.PathName,12,"526F69");detail.TextWrapping=TextWrapping.Wrap;box.Children.Add(detail);
                    var check=new CheckBox{Tag=file,Content=box,IsChecked=false,Cursor=Cursors.Hand,VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(10,0,0,0)};
                    check.Checked+=delegate{summary();};check.Unchecked+=delegate{summary();};
                    stock.Add(check);items.Children.Add(Box(check,"F1F7F5",12));
                }
                if(files.Count==0)items.Children.Add(Box(Txt("没有找到可清理的旧版本。",15,"146F61",true),"EFF7F4",22));
                if(failed.Count>0)notice.Text="部分目录无法读取。";
            }catch(Exception e){notice.Text=e.Message;}
            finally{add.IsEnabled=again.IsEnabled=true;summary();}
        };
        again.Click+=async delegate{notice.Text="";await refresh();};
        add.Click+=async delegate{
            string folder=Profile.Pick(dialog,Installation.Here,"选择需要检查的文件夹");
            if(folder!=null){roots.Add(folder);notice.Text="已添加 "+folder;await refresh();}
        };
        clean.Click+=async delegate{
            var set=selectedFiles();if(set.Length==0)return;
            if(new AppPrompt(PromptKind.Cleanup,set.Length+" 个旧版文件").Show(dialog)!=PromptChoice.Accept)return;
            int removed=0;
            foreach(var file in set)try{if(file.Recycle(DisplayVersion))removed++;}catch(Exception){}
            notice.Text="已移至回收站 "+removed+" 项。"+(removed==set.Length?"":"其他文件已更改、正被占用或无法回收。");
            await refresh();
        };
        dialog.Loaded+=async delegate{await refresh();};
        return dialog;
    }
}
