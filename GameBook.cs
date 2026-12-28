using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Web.Script.Serialization;

sealed class GameKey {
    public string Key {get;set;}
    public double X,Y,Scale=1;
    // Marker size affects the editor and F8 guide. Android receives a single point at X,Y.
    public double Diameter {get{return 40*Scale;}}
    public GameKey(string key,double x,double y){Key=key;X=x;Y=y;}
    public string Label {get{return Key=="Left"?"←":Key=="Right"?"→":Key=="Up"?"↑":Key=="Down"?"↓":Key=="MouseLeft"?L.T("Ui.GameBook.LMB"):Key=="MouseRight"?L.T("Ui.GameBook.RMB"):Key=="Look"?L.T("Ui.GameBook.Look"):
        Key=="Space"?L.T("Ui.GameBook.Space"):Key=="LeftShift"?"Shift":Key=="LeftCtrl"?"Ctrl":
        Key.Length==2&&Key[0]=='D'&&char.IsDigit(Key[1])?Key.Substring(1):Key;}}
}

sealed class GameLayout {
    public string Name {get;set;}
    public double Radius=.10,Speed=1;
    public bool Portrait,DynamicStick;
    public List<GameKey> Keys=new List<GameKey>();
    public string DisplayName {get{return Display(Name);}}
    public static string Display(string name){
        if(string.IsNullOrEmpty(name))return name;
        string suffix=System.Text.RegularExpressions.Regex.Match(name,@"( \([0-9]+\))+$").Value;
        string basic=name.Substring(0,name.Length-suffix.Length);
        if(basic=="原神")return L.T("Ui.Wizard.GenshinImpact")+suffix;
        if(basic=="番茄小说")return L.T("Ui.Wizard.FanqieReader")+suffix;
        return name;
    }
    public override string ToString(){return DisplayName;}
    public static readonly string[] Options=new[]{"WASD","Look","MouseLeft","MouseRight","Space","LeftShift","LeftCtrl","Tab","Left","Right","Up","Down"}
        .Concat("ABCDEFGHIJKLMNOPQRSTUVWXYZ".Select(c=>c.ToString())).Concat(Enumerable.Range(0,10).Select(i=>"D"+i)).ToArray();
    public bool Free(string key,GameKey except=null){
        return Options.Contains(key)&&!Keys.Any(k=>k!=except&&(k.Key==key||
            (k.Key=="WASD"&&key.Length==1&&"WASD".Contains(key))||
            (key=="WASD"&&k.Key.Length==1&&"WASD".Contains(k.Key))));
    }
    public GameKey Get(string key){return Keys.FirstOrDefault(k=>k.Key==key);}
    static void Require(bool ok){
        if(!ok)throw new InvalidDataException(L.T("Ui.GameBook.InvalidLayoutCheckItsVersionConflicting"));
    }
    public static string ValidName(string s){
        Require(s!=null&&s.Trim().Length>0&&s.Length<=32&&!s.Any(c=>char.IsControl(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format));
        return s.Trim();
    }
    // A shared file contains data only. No .NET type resolution, paths or device identifiers.
    public string Export(){
        var keys=Keys.Select(k=>new{k.Key,k.X,k.Y,k.Scale}).ToArray();
        var writer=new JavaScriptSerializer();
        // Keep ordinary layouts byte-compatible with v2, including the shipped presets.
        if(!DynamicStick)return writer.Serialize(new{Format="SuiShouMirror",Version=2,Name,Radius,Speed,Portrait,Keys=keys});
        Require(Get("WASD")!=null);
        return writer.Serialize(new{Format="SuiShouMirror",Version=3,Name,Radius,Speed,Portrait,DynamicStick,Keys=keys});
    }
    static Dictionary<string,object> Fields(object obj,params string[] names){
        var d=obj as Dictionary<string,object>;
        Require(d!=null&&d.Count==names.Length&&names.All(d.ContainsKey));return d;
    }
    static double Number(object o,double min,double max){
        Require(o is int||o is decimal||o is double);
        double n=Convert.ToDouble(o);Require(n>=min&&n<=max);return n;
    }
    public static GameLayout Parse(string json){
        try{
            Require(json!=null&&Encoding.UTF8.GetByteCount(json)<=65536);
            var s=new JavaScriptSerializer{MaxJsonLength=65536,RecursionLimit=8};
            var obj=s.DeserializeObject(json) as Dictionary<string,object>;
            Require(obj!=null&&obj.ContainsKey("Version"));
            bool legacy=object.Equals(obj["Version"],1),v3=object.Equals(obj["Version"],3);
            Require(legacy||v3||object.Equals(obj["Version"],2));
            var d=legacy?Fields(obj,"Format","Version","Name","Radius","Speed","Keys"):
                v3?Fields(obj,"Format","Version","Name","Radius","Speed","Keys","Portrait","DynamicStick"):
                Fields(obj,"Format","Version","Name","Radius","Speed","Keys","Portrait");
            Require((d["Format"] as string)=="SuiShouMirror"&&(legacy||d["Portrait"] is bool)&&(!v3||d["DynamicStick"] is bool));
            var layout=new GameLayout{Portrait=!legacy&&(bool)d["Portrait"],DynamicStick=v3&&(bool)d["DynamicStick"],
                Name=ValidName(d["Name"] as string),Radius=Number(d["Radius"],.02,.3),Speed=Number(d["Speed"],.2,3)};
            var a=d["Keys"] as object[];Require(a!=null&&a.Length<=40);
            foreach(var item in a){
                var fields=legacy?Fields(item,"Key","X","Y"):Fields(item,"Key","X","Y","Scale");
                string key=fields["Key"] as string;
                Require(layout.Free(key));
                layout.Keys.Add(new GameKey(key,Number(fields["X"],0,1),Number(fields["Y"],0,1)){Scale=legacy?1:Number(fields["Scale"],.45,2)});
            }
            Require(!layout.DynamicStick||layout.Get("WASD")!=null);
            return layout;
        }catch(InvalidDataException){throw;}
        catch(Exception e){throw new InvalidDataException(L.T("Ui.GameBook.CouldntReadTheLayoutSelectA"),e);}
    }
}

sealed class GameBook {
    public List<GameLayout> Items=new List<GameLayout>();
    public GameLayout Current;
    public string Unique(string name){
        string result=name;
        for(int n=2;Items.Any(a=>string.Equals(result,a.Name,StringComparison.OrdinalIgnoreCase));n++){
            string suffix=" ("+n+")";
            result=name.Substring(0,Math.Min(name.Length,32-suffix.Length))+suffix;
        }
        return result;
    }
    public GameLayout Import(string json){
        if(Items.Count>=100)throw new InvalidDataException(L.T("Ui.GameBook.YouCanSaveUpTo100"));
        var item=GameLayout.Parse(json);item.Name=Unique(item.Name);
        Items.Add(item);return Current=item;
    }
    public void AddReading(){
        if(Items.Count>=100||Items.Any(l=>l.Name=="番茄小说"))return;
        Items.Add(new GameLayout{Name="番茄小说",Portrait=true,Keys={
            new GameKey("Left",.16,.5){Scale=1.45},new GameKey("Right",.84,.5){Scale=1.45},
            new GameKey("Space",.84,.68){Scale=1.55}}});
    }
    static GameLayout ReadPreset(string resource){
        using(var file=Bridge.Resource(resource))
        using(var text=new StreamReader(file,Encoding.UTF8))return GameLayout.Parse(text.ReadToEnd());
    }
    public static GameLayout Genshin(){return ReadPreset("genshin-layout.json");}
    internal static GameLayout OldGenshin(){
        return new GameLayout{Name="原神",Keys={
                new GameKey("WASD",.155,.738),new GameKey("Look",.60,.47),
                new GameKey("MouseLeft",.877,.795){Scale=1.50},new GameKey("MouseRight",.946,.68),
                new GameKey("Space",.945,.499),new GameKey("E",.783,.847),new GameKey("Q",.718,.717){Scale=.75},
                new GameKey("F",.667,.568),new GameKey("D1",.927,.176){Scale=.70},new GameKey("D2",.927,.326){Scale=.70}}};
    }
    public static GameBook Load(string path){
        var b=new GameBook();
        if(!File.Exists(path)){
            b.Items.Add(Genshin());
            b.Items.Add(new GameLayout{Name="DNF",Keys={
                new GameKey("WASD",.163,.75),new GameKey("J",.902,.795),new GameKey("K",.79,.837),
                new GameKey("L",.929,.578),new GameKey("U",.697,.787),new GameKey("I",.764,.618),
                new GameKey("O",.852,.498),new GameKey("Space",.598,.829)}});
            b.AddReading();b.Current=b.Items[0];return b;
        }
        // Local library uses one independent JSON record per line and a selected index.
        var lines=File.ReadAllLines(path,Encoding.UTF8);int selected;
        if(lines.Length<2||lines.Length>101||!int.TryParse(lines[0],out selected)||selected<0||selected>=lines.Length-1)
            throw new InvalidDataException(L.T("Ui.GameBook.TheLocalLayoutLibraryIsDamaged"));
        foreach(string line in lines.Skip(1)){
            var loaded=b.Import(line);
            if(loaded.Name!="原神")continue;
            // Match the full shipped presets, including marker sizes, before upgrading.
            var previous=OldGenshin();
            if(!line.Contains("\"Scale\""))foreach(var key in previous.Keys)key.Scale=1;
            string saved=loaded.Export();
            if(saved==previous.Export()||saved==ReadPreset("genshin-1.13.3.json").Export()||
               saved==ReadPreset("genshin-1.13.6.json").Export())
                b.Items[b.Items.Count-1]=Genshin();
        }
        b.Current=b.Items[selected];return b;
    }
    public void Save(string path){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        var rows=Items.Select(l=>GameLayout.Parse(l.Export()).Export()).ToArray();
        try{
            File.WriteAllLines(temp,new[]{Items.IndexOf(Current).ToString()}.Concat(rows),new UTF8Encoding(false));
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
