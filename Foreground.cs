using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

// Only a focused activity on display 0 may be detached. Neither a package
// name nor a saved desktop shortcut is sufficient to identify a live task.
internal sealed class PhoneTask {
    internal readonly string Package;
    internal readonly int Task,User;
    internal string Label;
    readonly AppCatalog app;
    internal PhoneTask(string package,int id,int user){
        Package=package;Task=id;User=user;app=AppCatalog.Find(package);
    }
    internal DetachPolicy Policy {get{return app==null?DetachPolicy.Unlisted:app.Policy;}}
    internal string Restriction {
        get{
            switch(Policy){
                case DetachPolicy.Allowed: return null;
                case DetachPolicy.Bank: return L.T("Ui.Dock.BankBlocked");
                case DetachPolicy.Blocked: return L.F("Ui.Dock.AppBlocked",Caption);
                default: return L.T("Ui.Dock.Unlisted");
            }
        }
    }
    internal string RestrictionHint {
        get{
            switch(Policy){
                case DetachPolicy.Unlisted: return L.T("Ui.Dock.UnlistedHint");
                case DetachPolicy.Blocked: return L.F("Ui.Dock.AppBlockedHint",Caption);
                default: return Restriction;
            }
        }
    }
    internal void RequireAllowed(){
        if(Policy!=DetachPolicy.Allowed)throw new IOException(Restriction);
    }
    internal bool Same(PhoneTask other){
        return other!=null&&other.Package==Package&&other.Task==Task&&other.User==User;
    }
    internal string Caption {
        get{
            if(app!=null)return app.Caption;
            return string.IsNullOrWhiteSpace(Label)?Package:Label;
        }
    }
    // Android 11 calls it Stack. Later releases print RootTask. Reject split
    // groups: move-stack moves the entire root, never just a selected child.
    internal int Root(string stacks){
        if(Policy!=DetachPolicy.Allowed)return 0;
        int found=0;
        foreach(string block in Regex.Split(stacks,@"(?m)(?=^[ \t]*(?:RootTask|Stack) id=)")){
            var header=Regex.Match(block,@"\A[ \t]*(?:RootTask|Stack) id=(\d+)\b[^\r\n]*\bdisplayId=0\b");
            var children=Regex.Matches(block,@"(?m)^[ \t]*taskId=(\d+):[^\n]*");
            int id;
            if(!header.Success||children.Count!=1||!int.TryParse(header.Groups[1].Value,out id)||id<=0)continue;
            var row=children[0];
            if(row.Groups[1].Value!=Task.ToString()||!row.Value.Contains("visible=true")||
                !Regex.IsMatch(row.Value,@"\buserId="+User+@"\b")||
                !row.Value.Contains("topActivity=ComponentInfo{"+Package+"/"))continue;
            // An app can launch another activity on top of a different base
            // package. Never move a foreign task just because its top is allowed.
            // Android may give a component or just its package. If neither is
            // available, the owner of the entire stack cannot be verified.
            var owner=Regex.Match(row.Value,@"^\s*taskId=\d+:\s+([A-Za-z0-9_.]+)(?=/|\s|$)");
            if(!owner.Success||owner.Groups[1].Value!=Package)return 0;
            if(found!=0)return 0;
            found=id;
        }
        return found;
    }
}
internal sealed class Foreground {
    internal long Started=Stopwatch.GetTimestamp();
    readonly Dictionary<int,PhoneTask> displays=new Dictionary<int,PhoneTask>();
    readonly HashSet<int> empty=new HashSet<int>();
    internal bool Empty(int display){return empty.Contains(display);}
    readonly HashSet<int> secure=new HashSet<int>(),clear=new HashSet<int>();
    internal bool Protected(int display){return secure.Contains(display);}
    // An ambiguous sample must not clear the warning on a detached window.
    internal bool Clear(int display){return !Locked&&!Protected(display)&&clear.Contains(display)&&At(display)!=null;}
    internal bool Locked;
    internal bool Seen(int display){return displays.ContainsKey(display);}
    internal PhoneTask At(int display){
        PhoneTask t;
        return !Locked&&displays.TryGetValue(display,out t)?t:null;
    }
    internal PhoneTask Current(string launcher){
        var task=At(0);
        if(task==null||task.Package==launcher||Excluded.Contains(task.Package))return null;
        return task;
    }
    static readonly HashSet<string> Excluded=new HashSet<string>{
        "com.miui.home","com.android.launcher","com.android.launcher2","com.android.launcher3",
        "com.google.android.apps.nexuslauncher","com.sec.android.app.launcher","com.android.systemui",
        "com.android.permissioncontroller","com.google.android.permissioncontroller","com.android.packageinstaller",
        "com.android.settings","com.miui.securitycenter","com.oppo.launcher","com.bbk.launcher","com.huawei.android.launcher"
    };
    static readonly Regex displayHeader=new Regex(@"^(?:Display: mDisplayId=|Display #)(\d+)\b");
    static readonly Regex activity=new Regex(@"^(?:mFocusedApp|mResumedActivity|topResumedActivity|ResumedActivity)\s*[=:]\s*(?:AppWindowToken\{[^}]*? )?ActivityRecord\{[^}]*?\bu(\d+)\s+([a-zA-Z][a-zA-Z0-9_]*(?:\.[a-zA-Z][a-zA-Z0-9_]*)+)/[^\s}]+\s+[^}]*?\bt(\d+)\b");
    internal static Foreground Parse(string text){
        var result=new Foreground();
        if(string.IsNullOrEmpty(text)||text.StartsWith("ERROR"))return result;
        int display=-1;
        foreach(var raw in text.Split('\n')){
            var line=raw.Trim();
            int idForWindow;
            if(line.StartsWith("SSM_SECURE=",StringComparison.Ordinal)||line.StartsWith("SSM_CLEAR=",StringComparison.Ordinal)){
                bool secure=line.StartsWith("SSM_SECURE=",StringComparison.Ordinal);
                if(int.TryParse(line.Substring(secure?11:10),System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture,out idForWindow))
                    (secure?result.secure:result.clear).Add(idForWindow);
                continue;
            }
            if(line=="showing=true"||line.StartsWith("mKeyguardShowing=true")||line.StartsWith("mShowingLockscreen=true"))result.Locked=true;
            // Some HyperOS builds don't emit a newline after mImeWindow.
            // A hidden/virtual display may come before display 0, in any order.
            if(line.StartsWith("mImeWindow=")){
                int next=line.IndexOf("Display: mDisplayId=",StringComparison.Ordinal);
                if(next>=0)line=line.Substring(next);
            }
            var h=displayHeader.Match(line);
            if(h.Success){
                if(!int.TryParse(h.Groups[1].Value,out display)){display=-1;continue;}
                result.displays[display]=null;continue;
            }
            if(display<0)continue;
            if(line=="mFocusedApp=null"){result.empty.Add(display);continue;}
            // Some activity dumps repeat a global topResumedActivity at the end.
            if(result.displays[display]!=null)continue;
            var m=activity.Match(line);int id,user;
            if(m.Success&&int.TryParse(m.Groups[3].Value,out id)&&id>0&&int.TryParse(m.Groups[1].Value,out user))
                result.displays[display]=new PhoneTask(m.Groups[2].Value,id,user);
        }
        return result;
    }
    internal static int NewDisplay(string line){
        if(line==null)return 0;
        var match=Regex.Match(line,@"^\[server\] INFO: New display: \d+x\d+/\d+ \(id=([1-9]\d*)\)$");
        int display;
        return match.Success&&int.TryParse(match.Groups[1].Value,out display)?display:0;
    }
    // Filter on the phone. Never request view hierarchies, screenshots or window titles.
    // Look only at real, visible application windows. A hidden secure activity,
    // an input method, or a system overlay must not mask the whole display.
    // sed's hold space carries just the display number and a one-letter state.
    // Only the final per-display markers can leave the phone.
    internal const string WindowQuery=@"dumpsys window windows | sed -nE '"+
        @"/^[[:space:]]*Window #[0-9]+ Window[{]/{s/.*/-/;h;b;}; "+
        @"/^[[:space:]]*mDisplayId=[0-9]+([[:space:]]|$)/{s/^[[:space:]]*mDisplayId=([0-9]+).*/D\1/;h;b;}; "+
        @"/^[[:space:]]*mAttrs=.*[[:space:]]ty=(BASE_APPLICATION|APPLICATION|1|2)([[:space:]}]|$)/{x;s/^D([0-9]+)$/A\1/;h;b;}; "+
        @"/^[[:space:]]*fl=(.*[[:space:]|])?SECURE([[:space:]|}]|$)/{x;s/^A([0-9]+)$/SSM_SECURE=\1/;h;b;}; "+
        @"/^[[:space:]]*fl=/{x;s/^A([0-9]+)$/SSM_CLEAR=\1/;h;b;}; "+
        @"/^[[:space:]]*isVisible=true([[:space:]]|$)/{x;/^SSM_(SECURE|CLEAR)=[0-9]+$/p;}'";
    internal const string FocusQuery="dumpsys window displays | sed -nE 's/^.*(Display: mDisplayId=[0-9]+).*/\\1/p; "+
        "/^[[:space:]]*(mFocusedApp=|mShowingLockscreen=true|mKeyguardShowing=true)/p'; "+
        "dumpsys window policy | grep -E '^[[:space:]]*(showing=true|mKeyguardShowing=true)' ; echo SSM_END";
    internal static Foreground Read(Phone p,bool includeWindowFlags=false){
        long start=Stopwatch.GetTimestamp();
        // The secure flag describes content on one display, not the app's
        // eligibility to move. Inspect flags only for existing app windows.
        var state=Parse(Bridge.ForPhone(p,includeWindowFlags?FocusQuery+"; "+WindowQuery:FocusQuery));
        state.Started=start;
        if(state.Locked||state.At(0)!=null||state.Empty(0)||state.displays.Values.Any(t=>t!=null))return state;
        // Older manufacturer builds omit mFocusedApp. Keep the display
        // boundaries and ignore any unscoped top-resumed activity.
        string fallback=Bridge.ForPhone(p,"dumpsys activity activities | grep -E '^[[:space:]]*(Display #|mResumedActivity:|ResumedActivity:|mFocusedApp=|mKeyguardShowing=|mShowingLockscreen=)' ; echo SSM_END");
        var older=Parse(fallback);older.Started=start;
        older.secure.UnionWith(state.secure);
        older.clear.UnionWith(state.clear);
        return older;
    }
    internal static string Launcher(Phone p){
        var component=Bridge.ForPhone(p,"cmd package resolve-activity --brief --user current -a android.intent.action.MAIN -c android.intent.category.HOME | tail -1");
        var m=Regex.Match(component,@"^([a-zA-Z0-9_.]+)/");
        return m.Success?m.Groups[1].Value:"";
    }
    internal static void ResolveName(Phone p,PhoneTask task){
        if(task==null||task.Policy!=DetachPolicy.Unlisted)return;
        // Resource lookup applies to this foreground package only, never enumerate apps.
        try{
            var name=Bridge.ForPhone(p,"cmd overlay lookup --user current "+task.Package+" "+task.Package+":string/app_name");
            if(!string.IsNullOrWhiteSpace(name)&&name.Length<=64&&!Regex.IsMatch(name,@"[\p{C}]|(?i)^(error|exception|null|0x|usage:)"))
                task.Label=name;
        }catch(TimeoutException){}
    }
    // On some ROMs mFocusedApp temporarily becomes null when a different
    // display gains focus. Only close an empty display after confirming the
    // original task actually left. No task names pass the on-device filter.
    internal static bool Gone(Phone p,PhoneTask task,int display){
        if(display<=0||task==null)return false;
        string rows=Bridge.ForPhone(p,
            "am stack list | sed -nE 's/^[[:space:]]*(RootTask|Stack) id=[0-9]+ .*displayId=([0-9]+).*/D=\\2/p; "+
            "s/^[[:space:]]*taskId="+task.Task+": .*userId="+task.User+" .*/PRESENT/p'");
        return Absent(rows,display);
    }
    internal static bool Absent(string rows,int display){
        if(string.IsNullOrWhiteSpace(rows)||rows.StartsWith("ERROR")||display<=0)return false;
        bool primary=false;
        int id=-1;
        foreach(string row in rows.Split('\n')){
            string item=row.Trim();
            if(item=="PRESENT"){
                if(id==display||id<0)return false;
            }else if(item.StartsWith("D=")&&int.TryParse(item.Substring(2),out id)){
                if(id==0)primary=true;
            }else if(item.Length>0)return false;
        }
        return primary;
    }
    internal static void RequireCurrent(PhoneTask expected,Foreground state){
        if(expected==null)throw new IOException(L.T("Ui.Dock.Changed"));
        expected.RequireAllowed();
        var actual=state.At(0);
        if(actual!=null)actual.RequireAllowed();
        if(!expected.Same(actual))throw new IOException(L.T("Ui.Dock.Changed"));
    }
    internal static int CheckMove(Phone p,PhoneTask expected){
        expected.RequireAllowed();
        // Preserve group boundaries and child counts, but strip the package
        // names of other tasks on the phone before returning data to Windows.
        var raw=Bridge.ForPhone(p,"am stack list | grep -E '^[[:space:]]*((RootTask|Stack) id=|taskId=)' | "+
            "sed -E '/taskId="+expected.Task+":/! s/^([[:space:]]*taskId=[0-9]+:).*/\\1/'");
        int root=expected.Root(raw);
        if(root==0)throw new IOException(L.T("Ui.Dock.TaskUnsupported"));
        // A different app may have gained focus while scrcpy created the display.
        RequireCurrent(expected,Read(p));
        return root;
    }
    internal static void Move(Phone p,PhoneTask task,int display,Process process){
        if(display<=0||process.HasExited)throw new IOException(L.T("Ui.Dock.WindowFailed"));
        int root=CheckMove(p,task);
        if(process.HasExited)throw new IOException(L.T("Ui.Dock.WindowFailed"));
        string reply=Bridge.ForPhone(p,"am display move-stack "+root+" "+display);
        if(reply.StartsWith("ERROR")||Regex.IsMatch(reply,@"(?i)exception|denied|not allowed|error:|unknown command"))
            throw new IOException(L.T("Ui.Dock.MoveBlocked"));
        var clock=Stopwatch.StartNew();
        do{
            if(process.HasExited)break;
            var after=Read(p);
            var moved=after.At(display);
            if(moved!=null)moved.RequireAllowed();
            if(task.Same(moved)&&!task.Same(after.At(0)))return;
            Thread.Sleep(180);
        }while(clock.ElapsedMilliseconds<4800);
        throw new IOException(L.T("Ui.Dock.MoveBlocked"));
    }
}
