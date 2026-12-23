using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

internal partial class Wizard {
    // License texts come from the same offline document as the portable ZIP.
    sealed class NoticePage {
        readonly Grid reader;
        readonly ScrollViewer index;
        readonly TextBox text,find;
        readonly TextBlock heading,result;
        readonly Button next;
        readonly StackPanel links;
        Button origin;
        string document;

        internal NoticePage(Window dialog,Action<string> open){
            links=(StackPanel)dialog.FindName("LibraryLinks");
            links.Children.Add(Txt(L.T("Ui.Notices.Download"),13,"316059",true));
            string tail="/releases/download/"+DisplayVersion+"/SuiShouMirror-"+DisplayVersion+"-third-party-sources.zip";
            foreach(var host in new[]{"GitHub","CNB","Gitee"}){
                string url=(host=="CNB"?MirrorRelease.CNBRepo+"/-":host=="Gitee"?MirrorRelease.GiteeRepo:MirrorRelease.GitHubRepo)+tail;
                var link=Btn(host+" ↗",delegate{
                    try{open(url);}
                    catch(System.ComponentModel.Win32Exception){new AppPrompt(PromptKind.Error,L.T("Ui.Home.CouldntOpenTheBrowserVisit")+url).Show(dialog);}
                    catch(InvalidOperationException){new AppPrompt(PromptKind.Error,L.T("Ui.Home.CouldntOpenTheBrowserVisit")+url).Show(dialog);}
                });
                link.MinHeight=30;link.Padding=new Thickness(10,4,10,4);
                link.Margin=new Thickness(8,0,0,0);link.ToolTip=url;
                links.Children.Add(link);
            }
            reader=(Grid)dialog.FindName("NoticeReader");
            index=(ScrollViewer)dialog.FindName("TopicScroll");
            text=(TextBox)dialog.FindName("NoticeText");
            find=(TextBox)dialog.FindName("NoticeFind");
            heading=(TextBlock)dialog.FindName("NoticeHeading");
            result=(TextBlock)dialog.FindName("NoticeResult");
            next=(Button)dialog.FindName("NoticeNext");
            ((Button)dialog.FindName("NoticeBack")).Click+=delegate{
                var button=origin;
                CloseText();
                if(button!=null)button.Focus();
            };
            next.IsEnabled=false;
            next.Click+=delegate{FindNext();};
            find.TextChanged+=delegate{
                result.Text="";
                next.IsEnabled=find.Text.Length!=0;
            };
            dialog.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(!reader.IsVisible)return;
                if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){
                    find.Focus();find.SelectAll();e.Handled=true;
                }else if(e.Key==Key.F3||(e.Key==Key.Enter&&find.IsKeyboardFocused)){
                    FindNext();e.Handled=true;
                }
            };
        }

        void FindNext(){
            string query=find.Text;
            if(query.Length==0){find.Focus();return;}
            string contents=text.Text;
            int hit=contents.IndexOf(query,text.SelectionStart+text.SelectionLength,StringComparison.OrdinalIgnoreCase);
            if(hit<0)hit=contents.IndexOf(query,StringComparison.OrdinalIgnoreCase);
            result.Text=hit<0?L.T("Ui.Notices.NoMatch"):"";
            if(hit<0){text.SelectionLength=0;return;}
            text.Select(hit,query.Length);
            // Scroll to the measured position, including wrapping and extra line spacing.
            var area=text.GetRectFromCharacterIndex(hit);
            if(!area.IsEmpty)text.ScrollToVerticalOffset(Math.Max(0,text.VerticalOffset+area.Top-text.ViewportHeight/4));
        }

        string Section(string id){
            if(document==null){
                using(var input=new StreamReader(Bridge.Resource("notices.txt")))document=input.ReadToEnd();
            }
            if(id=="All")return document;
            if(id=="Sources")return L.F("Ui.Notices.HowTo",DisplayVersion,@"%LOCALAPPDATA%\SuiShouMirror\scrcpy-5.1-x64\custom");
            // Only named section headers delimit texts. Upstream notices
            // themselves contain long separator lines made of equal signs.
            string marker="====== "+id+" ======";
            int start=id=="Assets"?0:document.IndexOf(marker,StringComparison.Ordinal);
            if(start<0)return document;
            if(id!="Assets")start+=marker.Length;
            const string boundary="\n====== ";
            int end=document.IndexOf(boundary,start,StringComparison.Ordinal);
            if(end<0)end=document.Length;
            return document.Substring(start,end-start).Trim('\r','\n');
        }

        void Read(Button button,string name){
            origin=button;
            heading.Text=name;
            index.Visibility=Visibility.Collapsed;
            reader.Visibility=Visibility.Visible;
            string id=(string)button.Tag;
            links.Visibility=id=="Sources"||id=="FFmpeg"||id=="libusb"||id=="dav1d"||id=="zlib"
                ?Visibility.Visible:Visibility.Collapsed;
            text.Text=Section(id);
            text.Select(0,0);
            text.ScrollToHome();
            text.Focus();
        }

        internal void CloseText(){
            if(origin==null)return;
            origin=null;
            reader.Visibility=Visibility.Collapsed;
            index.Visibility=Visibility.Visible;
            text.Clear();find.Clear();
        }

        Button Entry(string id,string name,string license,bool main=false){
            var row=new DockPanel{Width=main?474:214};
            var chevron=new System.Windows.Shapes.Path{Data=Geometry.Parse("M1 1 L6 6 1 11"),Stroke=C("398479"),StrokeThickness=1.7,
                StrokeLineJoin=PenLineJoin.Round,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,0,0)};
            DockPanel.SetDock(chevron,Dock.Right);
            row.Children.Add(chevron);
            var badge=Box(Txt(license,12,"126459",true),main?"FFFFFF":"E3F2EC",0);
            badge.Margin=new Thickness(0);badge.CornerRadius=new CornerRadius(6);
            badge.Padding=new Thickness(7,2,7,2);badge.VerticalAlignment=VerticalAlignment.Center;
            DockPanel.SetDock(badge,Dock.Right);
            row.Children.Add(badge);
            row.Children.Add(new Viewbox{Child=Txt(name,main?16:14,"143E39",true),HorizontalAlignment=HorizontalAlignment.Left,
                Margin=new Thickness(0,0,3,0),StretchDirection=StretchDirection.DownOnly});
            var content=new StackPanel();
            content.Children.Add(row);
            if(main){
                var scope=Txt(L.T("Ui.Notices.Scope"),13,"365E57");
                scope.Width=row.Width;scope.TextWrapping=TextWrapping.Wrap;scope.Margin=new Thickness(0,2,0,0);
                content.Children.Add(scope);
            }
            var button=new Button{Content=content,Tag=id,MinHeight=33,Padding=new Thickness(4,main?6:2,4,main?6:2),
                Background=C(main?"E6F5EF":"F2F7F6")};
            string label=name+"  ·  "+license;
            AutomationProperties.SetName(button,label);
            button.Click+=delegate{Read(button,label);};
            return button;
        }

        internal void ShowIndex(StackPanel sections){
            sections.Children.Add(Entry("SuiShouMirror",L.T("Ui.Wizard.ProductName")+"  "+DisplayVersion,"MIT",true));
            var bar=new DockPanel{Margin=new Thickness(0,4,0,3)};
            var all=new Button{Tag="All",Content=L.T("Ui.Notices.All")+"  →",MinHeight=31,Padding=new Thickness(8,4,8,4),
                Foreground=C("087566"),Background=Brushes.Transparent,FontSize=13};
            all.Click+=delegate{Read(all,L.T("Ui.Notices.FullText"));};
            DockPanel.SetDock(all,Dock.Right);bar.Children.Add(all);
            bar.Children.Add(Txt(L.T("Ui.Notices.ThirdParty"),14,"264D47",true));
            sections.Children.Add(bar);
            var grid=new UniformGrid{Columns=2,Margin=new Thickness(-4,0,-4,2)};
            foreach(var item in new[]{
                Entry("Sources",L.T("Ui.Notices.LibrarySources"),"ZIP"),
                Entry("Assets",L.T("Ui.Notices.Assets"),L.T("Ui.Notices.Sources")),
                Entry("FFmpeg","FFmpeg","LGPL 2.1+"),
                Entry("libusb","libusb","LGPL 2.1+"),
                Entry("scrcpy","scrcpy 5.1","Apache 2.0"),
                Entry("QRCoder","QRCoder","MIT"),
                Entry("SDL","SDL · yuv2rgb",L.T("Ui.Notices.Multiple")),
                Entry("dav1d","dav1d","BSD · ISC"),
                Entry("MinGW","MinGW · GCC",L.T("Ui.Notices.Multiple")),
                Entry("zlib","zlib 1.3.1","zlib"),
                Entry("Kotlin","Kotlin · JetBrains","Apache 2.0"),
                Entry("Android SDK Platform Tools","ADB",L.T("Ui.Notices.External"))
            }){
                if((string)item.Tag=="Sources")item.Background=C("D6F4E9");
                item.Margin=new Thickness(4,0,4,4);
                grid.Children.Add(item);
            }
            sections.Children.Add(grid);
        }
    }
}
