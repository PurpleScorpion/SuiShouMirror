using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

internal enum PlaybackMode { LowLatency, Balanced, Video, Music, Custom }

// Keep the previous low-latency path as the sync reference. The native audio
// queue and the extra delay on top of decoding a video frame are not the same.
internal sealed class SoundProfile {
    internal const string FileName="sound-profile.v1";
    internal const string Magic="SuiShouMirror.Sound.1";
    const string LevelMagic="SuiShouMirror.Sound.2";
    internal const int MinAudio=30,MaxBuffer=5000,BaseAudio=65;
    const int LegacyMax=1000,DefaultVideo=200,DefaultMusic=500;
    // Persist the audio duration, not the position of a button. Video and Music
    // are independent and never overwrite a manually calibrated pair.
    static readonly IList<int> movies=Array.AsReadOnly(new[]{DefaultVideo,500,1000,1500,2000,3000});
    static readonly IList<int> songs=Array.AsReadOnly(new[]{DefaultMusic,1000,1500,2000,3000,5000});
    internal static IList<int> LevelsFor(PlaybackMode mode){
        return mode==PlaybackMode.Video?movies:mode==PlaybackMode.Music?songs:null;
    }
    internal bool CanIncrease {
        get{
            var levels=LevelsFor(Mode);
            return Audio<(levels==null?MaxBuffer:levels[levels.Count-1]);
        }
    }
    internal static readonly SoundProfile Default=new SoundProfile(PlaybackMode.Balanced,200,135);
    internal readonly PlaybackMode Mode;
    internal readonly int CustomAudio,CustomVideo,VideoLevel,MusicLevel;
    internal SoundProfile(PlaybackMode mode,int audio,int video,int videoLevel=DefaultVideo,int musicLevel=DefaultMusic){
        if(!Enum.IsDefined(typeof(PlaybackMode),mode)||audio<MinAudio||audio>MaxBuffer||video<0||video>MaxBuffer||
            !movies.Contains(videoLevel)||!songs.Contains(musicLevel))throw new ArgumentOutOfRangeException();
        Mode=mode;CustomAudio=audio;CustomVideo=video;VideoLevel=videoLevel;MusicLevel=musicLevel;
    }
    internal int Audio {
        get{
            switch(Mode){
                case PlaybackMode.LowLatency:return BaseAudio;
                case PlaybackMode.Balanced:return 120;
                case PlaybackMode.Video:return VideoLevel;
                case PlaybackMode.Music:return MusicLevel;
                default:return CustomAudio;
            }
        }
    }
    internal static int Aligned(int audio){return Math.Max(0,audio-BaseAudio);}
    internal int Video {
        get{
            if(Mode==PlaybackMode.Custom)return CustomVideo;
            if(Mode==PlaybackMode.Music)return 0;
            // Preserve the existing 200/135 preset. Higher movie levels use
            // the same relative offset as the field-tested 1000/980 pair.
            if(Mode==PlaybackMode.Video&&VideoLevel!=DefaultVideo)return VideoLevel-20;
            return Aligned(Audio);
        }
    }
    internal static string VideoArgument(int delay){
        if(delay<0||delay>MaxBuffer)throw new ArgumentOutOfRangeException("delay");
        return delay==0?"":"--video-buffer="+delay.ToString(CultureInfo.InvariantCulture)+" ";
    }
    internal static bool Milliseconds(string value,int min,out int result){
        return int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out result)
            &&value.Length<=4&&value.IndexOf('\0')<0&&result>=min&&result<=MaxBuffer;
    }
    internal static bool Parse(string[] lines,out SoundProfile profile){
        profile=Default;
        int a,v,movie=DefaultVideo,song=DefaultMusic;
        PlaybackMode mode;
        bool legacy=lines.Length==4&&lines[0]==Magic;
        if(!legacy&&(lines.Length!=6||lines[0]!=LevelMagic||
            !Milliseconds(lines[4],MinAudio,out movie)||!movies.Contains(movie)||
            !Milliseconds(lines[5],MinAudio,out song)||!songs.Contains(song)))return false;
        if(!Enum.TryParse(lines[1],out mode)||!Enum.IsDefined(typeof(PlaybackMode),mode)||lines[1]!=mode.ToString()||
            !Milliseconds(lines[2],MinAudio,out a)||!Milliseconds(lines[3],0,out v)||
            (legacy&&(a>LegacyMax||v>LegacyMax)))return false;
        profile=new SoundProfile(mode,a,v,movie,song);return true;
    }
    static bool Read(string path,out SoundProfile profile){
        profile=Default;
        if(!File.Exists(path)||new FileInfo(path).Length>256)return false;
        Profile.Plain(path);
        return Parse(File.ReadAllLines(path),out profile);
    }
    internal static SoundProfile Load(string folder){
        try{
            SoundProfile saved;
            if(Read(Path.Combine(folder,FileName),out saved))return saved;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return Default;
    }
    // No phone identifiers, routing state, diagnostics or auto-start flag on disk.
    internal void Save(string folder){
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,FileName);
        bool exists=File.Exists(path);
        if(exists){
            SoundProfile before;
            if(!Read(path,out before))throw new IOException();
            if(before.Mode==Mode&&before.CustomAudio==CustomAudio&&before.CustomVideo==CustomVideo&&
                before.VideoLevel==VideoLevel&&before.MusicLevel==MusicLevel)return;
        }
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            bool legacy=VideoLevel==DefaultVideo&&MusicLevel==DefaultMusic&&CustomAudio<=LegacyMax&&CustomVideo<=LegacyMax;
            var lines=new List<string>{legacy?Magic:LevelMagic,Mode.ToString(),CustomAudio.ToString(CultureInfo.InvariantCulture),
                CustomVideo.ToString(CultureInfo.InvariantCulture)};
            if(!legacy){
                lines.Add(VideoLevel.ToString(CultureInfo.InvariantCulture));
                lines.Add(MusicLevel.ToString(CultureInfo.InvariantCulture));
            }
            File.WriteAllLines(temp,lines,new UTF8Encoding(false));
            if(exists)File.Replace(temp,path,null);
            else File.Move(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}

// scrcpy 5.1 audio_regulator.c reports the number of missing 48 kHz samples
// since the last compensation report (~1 s). Never inspect or store the audio.
internal sealed class SoundMeter {
    internal struct Health {
        internal bool Reporting;
        internal int MissingMs,Periods;
        internal long SessionMs;
        internal bool Frequent {get{return Reporting&&(Periods>=3||MissingMs>=120);}}
    }
    const int WindowMs=15000,FreshMs=4000,CooldownMs=60000;
    static readonly Regex report=new Regex(@"\[Audio\] Buffering: target=[0-9]+ .{0,180}\(underflow=([0-9]{1,10})\)\s*$",RegexOptions.CultureInvariant);
    readonly Queue<KeyValuePair<long,int>> gaps=new Queue<KeyValuePair<long,int>>();
    long last=-1,notice=-CooldownMs,sessionSamples;
    internal void Read(string line,long now){
        if(string.IsNullOrEmpty(line)||line.Length>512||line.IndexOf("[Audio] Buffering:",StringComparison.Ordinal)<0)return;
        var match=report.Match(line);
        uint samples;
        if(!match.Success||!uint.TryParse(match.Groups[1].Value,out samples))return;
        lock(gaps){
            last=Math.Max(now,last);
            Trim(last);
            if(samples==0)return;
            sessionSamples+=samples;
            // Bound the display to the observation window even after a long pause.
            if(gaps.Count==WindowMs/1000+1)gaps.Dequeue();
            gaps.Enqueue(new KeyValuePair<long,int>(last,(int)Math.Min(samples,(uint)(WindowMs*48))));
        }
    }
    void Trim(long now){
        while(gaps.Count>0&&now-gaps.Peek().Key>=WindowMs)gaps.Dequeue();
    }
    internal Health Snapshot(long now){
        lock(gaps){
            Trim(now);
            int total=0;
            foreach(var gap in gaps)total+=gap.Value;
            return new Health{
                Reporting=last>=0&&now-last<FreshMs,Periods=gaps.Count,
                MissingMs=Math.Min(WindowMs,(total+47)/48),SessionMs=(sessionSamples+47)/48
            };
        }
    }
    // Called on the UI thread only, after checking for a visible owner.
    internal bool TryNotify(long now){
        if(now-notice<CooldownMs||!Snapshot(now).Frequent)return false;
        notice=now;return true;
    }
}
