using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace Mainithm
{
    // Deliberately separate from text logs, URLs, settings and request bodies.
    internal static class DiagnosticLog
    {
        internal const int Limit=4096;
        const long Lifetime=1800000000L;
        static readonly object sync=new object();
        static readonly Queue<Row> history=new Queue<Row>(Limit);
        static long lastHttp;
        static int dropped;
        static bool running;
        static string phoneStatus;
        internal static string LastPhone {get{lock(sync)return phoneStatus;}}
        internal sealed class Row {
            public long us;
            public string kind;
            public object data;
        }
        internal static void Reset(bool enabled){
            lock(sync){
                history.Clear();phoneStatus=null;dropped=0;lastHttp=0;running=enabled;
            }
        }
        static void Expire(long now){
            while(history.Count>0 && now-history.Peek().us>Lifetime)history.Dequeue();
        }
        internal static void Add(string kind,object data){
            lock(sync){
                if(!running)return;
                long now=Clock.Now;
                Expire(now);
                if(history.Count==Limit){history.Dequeue();dropped++;}
                history.Enqueue(new Row{us=now,kind=kind,data=data});
            }
        }
        internal static void HttpError(int status){
            lock(sync){
                if(!running || Clock.Now-lastHttp<1000000)return;
                lastHttp=Clock.Now;Add("http_error",new{status});
            }
        }
        internal static void Phone(string eventName,int songId,int track,int result){
            if(String.IsNullOrEmpty(eventName) || eventName.Length>32 ||
                eventName.Any(c=>c!='_' && (c<'a'||c>'z')))return;
            lock(sync){
                if(!running)return;
                switch(eventName){
                    case "offline":case "game_disconnect":phoneStatus="游戏未连接";break;
                    case "linked":case "link_start":phoneStatus="拼机中";break;
                    case "no_catalog":phoneStatus="曲库未就绪";break;
                    case "invalid_id":case "missing_chart":phoneStatus="谱面不可用";break;
                    case "outside_selection":phoneStatus="未在选曲页";break;
                    case "other_player":phoneStatus="等待叫号";break;
                    case "no_capacity":phoneStatus="剩余曲数不足";break;
                    case "prompt_timeout":phoneStatus="确认超时";break;
                    case "wrong_cabinet":phoneStatus="机台不符";break;
                    case "jump_disabled":phoneStatus="已暂停选曲";break;
                    case "track_changed":case "stale_state":phoneStatus="机台状态已变化";break;
                    case "jump_issue":case "pending":case "queue_offer":phoneStatus="等待机台确认";break;
                    case "jump_result":case "queue_result":case "queue_focus":case "game_online":
                    case "queue_skip":case "host_close":case "withdraw":phoneStatus=null;break;
                }
                Add("phone",new{action=eventName,songId,track,result});
            }
        }
        internal sealed class Export {
            internal Row[] Rows;
            internal object Context;
            internal string Summary,Game;
            static void Entry(ZipArchive zip,string name,string contents){
                using(var writer=new StreamWriter(zip.CreateEntry(name,CompressionLevel.Fastest).Open(),new UTF8Encoding(false)))
                    writer.Write(contents);
            }
            internal string Save(string folder){
                Directory.CreateDirectory(folder);
                var json=new JavaScriptSerializer{MaxJsonLength=8388608};
                string file=Path.Combine(folder,"Mainithm-"+Game+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff",
                    CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N").Substring(0,6)+".zip");
                string tmp=file+".part";
                try{
                    using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    using(var zip=new ZipArchive(stream,ZipArchiveMode.Create)){
                        Entry(zip,"summary.txt",Summary);
                        Entry(zip,"context.json",json.Serialize(Context));
                        using(var output=new StreamWriter(zip.CreateEntry("events.jsonl",CompressionLevel.Fastest).Open(),new UTF8Encoding(false))){
                            foreach(var row in Rows)output.WriteLine(json.Serialize(row));
                        }
                    }
                    File.Move(tmp,file);
                    return file;
                }finally{if(File.Exists(tmp))File.Delete(tmp);}
            }
        }
        internal static Export Snapshot(bool mai,bool listen,int trim,int dpi,bool phone,bool connected,
            bool requireCode,bool allowJump,long startupMs,string clockText,string audioText,string phoneText){
            lock(sync){
                long now=Clock.Now;
                Expire(now);
                var copy=history.ToArray();
                string game=mai?"mai":"chu";
                string utc=DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture);
                var env=new{schema=1,version=BuildVersion.Number,game,host=listen,utc,nowUs=now,connected,phone,
                    requireCode,allowJump,trimMs=mai?(int?)trim:null,dpi,startupMs,count=copy.Length,dropped};
                string summary=String.Join("\r\n",new[]{
                    "Mainithm "+BuildVersion.Number+"   "+(mai?"舞萌 DX":"中二节奏")+" / "+(listen?"主机":"从机"),utc,"",
                    "采样记录 "+copy.Length+" 条，容量超限丢弃 "+dropped+" 条，保留最近 30 分钟。",
                    "启动至首次显示 "+startupMs+" ms",clockText,audioText,phoneText,"",
                    "请将同一局的舞萌和中二 ZIP 一起提供给分析者。mark 为现场手动标记。",
                    "clock 每约 5 秒一条。fps 为游戏帧率，updates 为选曲更新频率。各 Ratio 值 1.0 表示与实时时钟同步。",
                    "ui 统计启动器动效回调间隔，排除超过 250 ms 的空档。ui_gap 记录主窗口消息处理长间隔。",
                    "plan 的 peerMinusHostUs 为从机时钟减主机时钟，单位微秒。使用同一 tag 对齐，不能直接相减两台机的时间戳。",
                    "pair 的 maiMinusChuErrorUs 为相对各自计划的放行偏差之差。正值表示舞萌相对更迟。",
                    "gate 记录放行和游戏内音频事件。舞萌取 StartMusic 返回，中二取首次 SmpWait 更新。实际扬声器时差需要外部录音。",
                    "plugin_phone 的 ask 0 为首曲，1 为预约确认，2 为实时点歌。result 1 为定位，2 为取消，3 为未找到，4 为当前不可用或请求已失效。",
                    "事件使用本机单调时钟微秒。缺少对应采样表示尚无记录，请勿将缺测按零处理。"});
                return new Export{Rows=copy,Context=env,Game=game,Summary=summary};
            }
        }
    }

    internal sealed class CabinetProbe
    {
        readonly bool mai;
        int clockStamp,gateTag,gateStamp,phoneSeq,phoneStamp;
        long audio;
        int statePage=-1,stateTrack=-1,stateLimit=-1;
        internal string ClockText,AudioText="等待拼机放行",PhoneText="等待手机选曲";
        internal CabinetProbe(bool isMai){
            mai=isMai;ClockText=mai?"选曲界面停留 5 秒":"舞萌机台采集倍速";
        }
        static long? Micros(long ticks){return ticks==0?(long?)null:Clock.Us(ticks);}
        internal void Sample(Bridge bus,int now){
            int beat=bus[Bridge.GameBeat];
            bool live=beat!=0 && unchecked((uint)(now-beat))<3000U;
            int page=live?bus[Bridge.GamePage]:0,track=live?bus[Bridge.GameTrack]:0,limit=live?bus[Bridge.GameLimit]:0;
            if(page!=statePage || track!=stateTrack || limit!=stateLimit){
                statePage=page;stateTrack=track;stateLimit=limit;
                DiagnosticLog.Add("game",new{live,page,track,limit});
            }
            if(mai){
                var c=bus.ReadClock();
                if(c!=null && c.Stamp!=clockStamp && unchecked((uint)(now-c.Stamp))<7000U){
                    clockStamp=c.Stamp;
                    var native=c.Native/1000.0;
                    var unity=c.Unity/1000.0;
                    ClockText=c.Fps+" FPS   游戏 "+(native>0?native.ToString("0.00")+"×":"—")+"   Unity "+unity.ToString("0.00")+"×";
                    DiagnosticLog.Add("clock",new{fps=c.Fps,updates=c.Updates,gameRatio=native,unityRatio=unity,
                        unscaledRatio=c.Unscaled/1000.0,timeScale=c.Scale/1000.0,targetFps=c.Target,vSync=c.VSync,
                        frameP95Us=c.Frame95,frameMaxUs=c.FrameMax,fixedUs=c.Fixed,stampMs=c.Stamp});
                }
            }
            var g=bus.ReadGate();
            if(g!=null && g.Tag!=0 && unchecked((uint)(now-g.Stamp))<15000U &&
                (g.Tag!=gateTag || g.Stamp!=gateStamp || g.Audio!=audio)){
                gateTag=g.Tag;gateStamp=g.Stamp;audio=g.Audio;
                long? target=Micros(g.Target),actual=Micros(g.Actual),sound=Micros(g.Audio);
                long? delta=actual-target,after=sound-actual;
                DiagnosticLog.Add("gate",new{tag=g.Tag,readyUs=Micros(g.Ready),targetUs=target,actualUs=actual,
                    audioUs=sound,deltaUs=delta,afterUs=after,result=g.Result,stampMs=g.Stamp});
                AudioText=delta.HasValue?"放行 "+(delta.Value/1000.0).ToString("+0.00;-0.00;0")+" ms"+
                    (after.HasValue?"   事件 "+(after.Value/1000.0).ToString("0.0")+" ms":""):"未完成放行";
            }
            var p=bus.ReadPhone();
            if(p!=null && p.Seq!=0 && unchecked((uint)(now-p.Stamp))<15000U &&
                (p.Seq!=phoneSeq || p.Stamp!=phoneStamp)){
                phoneSeq=p.Seq;phoneStamp=p.Stamp;
                DiagnosticLog.Add("plugin_phone",new{seq=p.Seq,songId=p.Id,ask=p.Ask,result=p.Result,stampMs=p.Stamp});
                PhoneText="#"+p.Id+"   "+(p.Result==1?"已定位":p.Result==2?"已取消":p.Result==3?"未找到":p.Result==4?"机台忙":"结果 "+p.Result);
            }
        }
    }
}
