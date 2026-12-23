using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

// Protocol strings, Android package names, on-disk file names and user data are never translated.
internal static class L {
    internal const string FileName="language.txt";
    internal const string Auto="auto";
    internal static readonly string[] Codes={"zh-CN","en"};
    internal static readonly string[] Names={"简体中文","English"};
    internal static readonly string[] Short={"中文","EN"};
    internal static string Choice {get;private set;}
    internal static string Code {get;private set;}
    internal static int Index {get{return Array.IndexOf(Codes,Code);}}
    internal static bool Chinese {get{return Code=="zh-CN";}}
    internal static CultureInfo Culture {get;private set;}
    static readonly Dictionary<string,Dictionary<string,string>> catalogs=new Dictionary<string,Dictionary<string,string>>();
    static volatile Dictionary<string,string> current;
    static ResourceDictionary resources;
    static L(){
        // No disk access or WPF resources in the static initializer (worker threads also use T).
        foreach(string code in Codes)catalogs.Add(code,Read(code));
        Select("zh-CN");
    }
    static Dictionary<string,string> Read(string code){
        var strings=new Dictionary<string,string>(StringComparer.Ordinal);
        using(var stream=typeof(L).Assembly.GetManifestResourceStream("lang."+code))
        using(var reader=new StreamReader(stream,System.Text.Encoding.UTF8)){
            string line;
            while((line=reader.ReadLine())!=null){
                if(line==""||line.StartsWith("#"))continue;
                int tab=line.IndexOf('\t');
                if(tab<1||tab==line.Length-1)throw new InvalidDataException(code);
                strings.Add(line.Substring(0,tab),line.Substring(tab+1).Replace("\\n","\n").Replace("\\s"," "));
            }
        }
        return strings;
    }
    internal static string T(string key){return current[key];}
    internal static string Caption(string key){return key.StartsWith("Ui.",StringComparison.Ordinal)?T(key):key;}
    // For already displayed application labels only. Never pass file names, layout names or user input.
    internal static string Relabel(string oldCode,string text){
        if(string.IsNullOrEmpty(text)||oldCode==Code)return text;
        var entry=catalogs[oldCode].FirstOrDefault(row=>row.Value==text);
        return entry.Key==null?text:T(entry.Key);
    }
    // Older transfer records contain rendered messages. Match known application
    // diagnostics only, leaving the original path or device response intact.
    internal static string Diagnostic(string text){
        if(string.IsNullOrEmpty(text))return text;
        string source=Chinese?"en":"zh-CN";
        var messages=catalogs[source];
        string stopped="Ui.Resume.TransferStoppedTemporaryFilesWillBe";
        if(text.StartsWith(messages[stopped],StringComparison.Ordinal))
            return T(stopped)+DiagnosticDetail(messages,text.Substring(messages[stopped].Length));
        return DiagnosticDetail(messages,text);
    }
    static string DiagnosticDetail(Dictionary<string,string> messages,string text){
        foreach(string key in new[]{"Ui.FileTransfer.SkipLinksOrDownloadCloudFiles","Ui.FileChannel.PhoneConnectionUnavailable"}){
            if(text.StartsWith(messages[key],StringComparison.Ordinal))return T(key)+text.Substring(messages[key].Length);
        }
        foreach(var row in messages){
            if(row.Value==text&&(row.Key.StartsWith("Ui.File",StringComparison.Ordinal)||
                row.Key.StartsWith("Ui.Resume.",StringComparison.Ordinal)||row.Key.StartsWith("Ui.Transfer",StringComparison.Ordinal)))return T(row.Key);
        }
        return text;
    }
    internal static string F(string key,params object[] args){return string.Format(Culture,T(key),args);}
    internal static FontFamily Font {get{
        return new FontFamily(Chinese?"Microsoft YaHei UI, Microsoft YaHei, Segoe UI":"Segoe UI, Microsoft YaHei UI");
    }}
    // Time zone IDs, not UTC offsets or the Windows display language. UTC+8 is shared
    // with several other regions, and unsupported or unavailable zones use English.
    internal static string ForZone(string id){
        switch(id){
            case "China Standard Time":case "Taipei Standard Time":
            case "Asia/Shanghai":case "Asia/Urumqi":case "Asia/Chongqing":case "Asia/Chungking":
            case "Asia/Harbin":case "Asia/Kashgar":case "Asia/Taipei":case "Asia/Hong_Kong":
            case "Asia/Macau":case "Asia/Macao":case "PRC":case "ROC":case "Hongkong":
                return "zh-CN";
            default:return "en";
        }
    }
    static string Automatic(){
        try{return ForZone(TimeZoneInfo.Local.Id);}
        catch(TimeZoneNotFoundException){return "en";}
        catch(InvalidTimeZoneException){return "en";}
        catch(System.Security.SecurityException){return "en";}
    }
    internal static string ReadChoice(string home){
        try{
            string file=Path.Combine(Profile.Resolve(home),FileName);
            if(File.Exists(file)){
                Profile.Plain(file);
                if(new FileInfo(file).Length<=64){
                    string value=File.ReadAllText(file).Trim();
                    if(Codes.Contains(value))return value;
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
        return Auto;
    }
    internal static void Save(string home,string choice){
        if(choice!=Auto&&!Codes.Contains(choice))throw new ArgumentException("language");
        string dir=Profile.Resolve(home);
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,FileName),tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(tmp,choice);
            if(File.Exists(file)){Profile.Plain(file);File.Replace(tmp,file,null);}
            else File.Move(tmp,file);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal static void Select(string choice){
        Choice=Codes.Contains(choice)?choice:Auto;
        Code=Choice==Auto?Automatic():Choice;
        Culture=CultureInfo.GetCultureInfo(Chinese?"zh-CN":"en-US");
        var next=catalogs[Code];
        if(current==next)return;
        current=next;
        if(resources!=null)RefreshResources();
    }
    static void RefreshResources(){
        // Swap one merged dictionary. Updating one live resource at a time would
        // invalidate the whole UI for every string in every open window.
        var next=new ResourceDictionary();
        foreach(var row in current)next[row.Key]=row.Value;
        next["InterfaceFont"]=Font;
        next["InterfaceLanguage"]=XmlLanguage.GetLanguage(Culture.Name);
        if(resources.MergedDictionaries.Count==0)resources.MergedDictionaries.Add(next);
        else resources.MergedDictionaries[0]=next;
    }
    internal static Window Load(Stream stream){
        if(resources==null){resources=new ResourceDictionary();RefreshResources();}
        var window=(Window)XamlReader.Load(stream);
        window.Resources.MergedDictionaries.Add(resources);
        window.SetResourceReference(Window.FontFamilyProperty,"InterfaceFont");
        window.SetResourceReference(FrameworkElement.LanguageProperty,"InterfaceLanguage");
        return window;
    }
}
