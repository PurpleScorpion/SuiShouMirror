using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// This resource is embedded in the executable. A device-supplied label is
// display text only. It must never grant permission to move an Android task.
internal enum DetachPolicy { Unlisted, Allowed, Bank, Blocked }

internal sealed class AppCatalog {
    readonly string zh,en;
    internal readonly DetachPolicy Policy;
    internal string Caption {get{return L.Chinese?zh:en;}}
    AppCatalog(string zh,string en,DetachPolicy policy){
        this.zh=zh;this.en=en;Policy=policy;
    }
    static readonly Dictionary<string,AppCatalog> entries=Load();
    internal static AppCatalog Find(string package){
        AppCatalog entry;
        return package!=null&&entries.TryGetValue(package,out entry)?entry:null;
    }
    static Dictionary<string,AppCatalog> Load(){
        var map=new Dictionary<string,AppCatalog>(StringComparer.Ordinal);
        // Missing, ambiguous or damaged data disables separation, without
        // affecting ordinary mirroring, sound or the user's phone.
        try{
            using(var stream=Bridge.Resource("app-names.tsv")){
                if(stream==null)return map;
                using(var reader=new StreamReader(stream,new UTF8Encoding(false,true))){
                    string line;
                    while((line=reader.ReadLine())!=null){
                        if(line.Length==0||line[0]=='#')continue;
                        var fields=line.Split('\t');
                        if(fields.Length!=5||!Regex.IsMatch(fields[0],@"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+$")||
                            string.IsNullOrWhiteSpace(fields[1])||string.IsNullOrWhiteSpace(fields[2])||
                            map.ContainsKey(fields[0])||
                            !fields[4].StartsWith("https://",StringComparison.Ordinal)||
                            !fields[4].EndsWith(fields[0],StringComparison.Ordinal))throw new InvalidDataException();
                        DetachPolicy policy;
                        switch(fields[3]){
                            case "allow": policy=DetachPolicy.Allowed;break;
                            case "bank": policy=DetachPolicy.Bank;break;
                            case "block": policy=DetachPolicy.Blocked;break;
                            default: throw new InvalidDataException();
                        }
                        map.Add(fields[0],new AppCatalog(fields[1],fields[2],policy));
                    }
                }
            }
        }catch(InvalidDataException){map.Clear();}
        catch(IOException){map.Clear();}
        catch(DecoderFallbackException){map.Clear();}
        return map;
    }
}
