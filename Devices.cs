using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

internal partial class Wizard {
    int firstCard,columns=3;
    void SetupCards(){
        Find<Button>("TileWindowsButton").Click+=delegate{TileProjections();};
        Find<Button>("PrevPhones").Click+=delegate{firstCard-=columns;UpdateCards(false);};
        Find<Button>("NextPhones").Click+=delegate{firstCard+=columns;UpdateCards(false);};
        Find<Grid>("MultiHome").SizeChanged+=delegate(object sender,SizeChangedEventArgs e){
            int count=e.NewSize.Width<748?2:3;
            if(count!=columns){columns=count;UpdateCards();}
        };
    }
    string DeviceAddress(Phone phone){
        var ep=Bridge.Address(phone,snapshot);
        if(ep==null)return L.T("Ui.Devices.Device")+(snapshot.Phones.FindIndex(p=>p.Id==phone.Id)+1).ToString("00");
        string ip=ep.Split(':')[0];
        return snapshot.Phones.Any(p=>p.Id!=phone.Id&&(Bridge.Address(p,snapshot)??"").StartsWith(ip+":"))?ep:ip;
    }
    void CardHint(){
        var s=SessionFor(selected);
        Note(s==null?L.T("Ui.Devices.SelectAPhoneAndAMirror"):
            L.F("Ui.Devices.ThisPhoneIsUsingSelectAnother",s.Mode),false);
    }
    void UpdateCards(bool reveal=true){
        var all=snapshot.Phones;
        var row=Find<UniformGrid>("PhoneCards");
        var target=Find<TextBlock>("TargetPhone");
        bool multi=all.Count>1;
        Find<StackPanel>("MouseSummary").Visibility=multi&&columns==2?Visibility.Collapsed:Visibility.Visible;
        Find<Border>("SingleHome").Visibility=multi?Visibility.Collapsed:Visibility.Visible;
        Find<Grid>("MultiHome").Visibility=target.Visibility=multi?Visibility.Visible:Visibility.Collapsed;
        row.Children.Clear();
        if(!multi){firstCard=0;return;}
        var count=all.Count(p=>SessionFor(p)!=null);
        Find<TextBlock>("DeviceCount").Text=L.F("Ui.Devices.OnlineMirroring",all.Count,count);
        Find<Button>("TileWindowsButton").Visibility=count>=2?Visibility.Visible:Visibility.Collapsed;
        Find<StackPanel>("PageTools").Visibility=all.Count>columns?Visibility.Visible:Visibility.Collapsed;
        int index=selected==null?-1:all.FindIndex(p=>p.Id==selected.Id);
        if(reveal&&index>=0&&(index<firstCard||index>=firstCard+columns))firstCard=index;
        firstCard=Math.Max(0,Math.Min(all.Count-columns,firstCard));
        Find<Button>("PrevPhones").IsEnabled=firstCard>0;
        Find<Button>("NextPhones").IsEnabled=firstCard+columns<all.Count;
        target.MaxWidth=columns==2?160:260;
        target.Text=selected==null?"":all.Count(p=>Model(p)==Model(selected))>1?DeviceAddress(selected):Model(selected);
        target.ToolTip=target.Text;
        row.Columns=Math.Min(columns,all.Count);
        for(int i=firstCard;i<firstCard+row.Columns;i++)row.Children.Add(Card(all[i],i));
    }
    static LinearGradientBrush Gradient(string top,string bottom,double angle){
        return new LinearGradientBrush(C(top).Color,C(bottom).Color,angle);
    }
    FrameworkElement Card(Phone p,int index){
        var root=(FrameworkElement)((DataTemplate)Find<Grid>("Home").Resources["PhoneCard"]).LoadContent();
        var session=SessionFor(p);
        bool active=selected!=null&&selected.Id==p.Id;
        bool blocked=p.Info.Blocked;
        int palette=index%3;
        string status=blocked?L.T("Ui.Apps.Unsupported"):session==null?L.T("Ui.Devices.Connected"):L.T("Ui.Devices.Mirroring")+session.Mode;
        string hint=Model(p)+"   "+(Bridge.Address(p,snapshot)??DeviceAddress(p))+"\n"+status+"   ·   "+p.Info.Status;
        root.DataContext=new {
            Name=Model(p),Address=DeviceAddress(p),System=p.Info.Release==""?"Android":"Android "+p.Info.Release,
            Status=status,Hint=hint,Mark=active?Visibility.Visible:Visibility.Collapsed,
            Running=session!=null?Visibility.Visible:Visibility.Collapsed,
            Surface=active?(Brush)Gradient("10383A","0B7369",24):Brushes.White,
            Edge=C(active?"0F6159":"D9E6E3"),Ink=C(active?"FFFFFF":"123B39"),
            Muted=C(active?"C0E6DD":"526E6B"),Link=C(active?"C0FBE8":"086F64"),
            StatusColor=C(blocked?(active?"FFE3AF":"915225"):active?"B6FBE0":session==null?"53716C":"007961"),
            Dot=C(blocked?"DB974C":active?"8BF5C6":session==null?"8CAAA2":"09B888"),
            Divider=C(active?"3AFFFFFF":"E1EDEA"),Frame=C(active?"AEDED3":"173936"),
            Sky=palette==0?Gradient("409FAD","C7F9D9",75):palette==1?Gradient("6B79CB","FFE1DC",75):Gradient("EF8D68","FFE5AB",75),
            Ridge=C(palette==0?"50B6A9":palette==1?"9F9EE2":"E6A069")
        };
        Func<bool> choose=delegate{
            var phone=snapshot.Phones.FirstOrDefault(x=>x.Id==p.Id);
            if(phone==null||busy)return false;
            selected=phone;SyncHome();return true;
        };
        ((Button)root.FindName("Choose")).Click+=delegate{choose();};
        ((Button)root.FindName("InfoButton")).Click+=delegate{if(choose())ShowDetails(selected);};
        ((Button)root.FindName("FocusButton")).Click+=delegate{
            if(!choose())return;
            var live=SessionFor(selected);
            if(live!=null)TrackMirror(live.Client);
        };
        return root;
    }
}
