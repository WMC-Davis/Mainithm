using System;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Text;

namespace Mainithm
{
    internal sealed class PhoneError : Exception
    {
        internal readonly int Http;
        internal PhoneError(string message,int http=409) : base(message){Http=http;}
    }

    // Accessed under PhoneHost's lock. The game plugin is the sole source
    // of play state. Neither a browser nor a pending selection can start play.
    internal sealed class PhoneQueue
    {
        sealed class Entry {
            internal int Ticket,Position,Session,LastTrack;
            internal string Device,Player,Nick;
            internal int[] Songs;
            internal bool Manual;
        }
        readonly Bridge bus;
        readonly bool mai;
        readonly List<Entry> line=new List<Entry>();
        readonly Dictionary<string,string> notes=new Dictionary<string,string>();
        Dictionary<int,CatalogTrack> songs;
        Entry active,called;
        int priorSession,sampledSession,requestSession,requestTrack,requestId;
        int tickets,seq,pending,sentAt,consumed,zeroSince,knownLimit,currentLimit,limitSession,connectedPid,side;
        bool queued;
        string sender,manualNote;
        internal int ManualLimit;
        internal bool Scanned {get;private set;}
        internal int Waiting {get{return line.Count-(active==null && called==null?0:1);}}
        internal int Limit {get{return knownLimit>0?knownLimit:ManualLimit;}}
        int CurrentLimit {get{return currentLimit>0?currentLimit:Limit;}}
        internal bool Linked {get{return bus.Live && (bus[Bridge.Room]!=0 || bus[Bridge.Arm]!=0);}}
        internal int Page,Track;
        internal bool Online;
        internal bool Busy {get{return pending!=0;}}
        internal string Status {
            get{
                if(!String.IsNullOrEmpty(manualNote))return manualNote;
                if(!Scanned)return "先扫描本机曲库";
                if(!Online)return "等待游戏插件";
                if(Linked)return "拼机中，暂停点歌";
                if(pending!=0)return "等待机台确认";
                if(active!=null)return "第 "+active.Ticket+" 号  "+active.Nick+"  已点 "+active.Position+"/"+active.Songs.Length;
                if(called!=null)return "已叫号  "+called.Nick+"，等待进入选曲";
                if(line.Count>0)return "等待第 "+line[0].Ticket+" 号上机";
                return Limit==0?"等待游戏返回曲数":"可点歌，每局 "+Limit+" 曲";
            }
        }
        internal PhoneQueue(bool isMai,Bridge bridge,Catalog catalog) {
            mai=isMai;bus=bridge;
            seq=bus[Bridge.PhoneAck];
            bus[Bridge.PhoneSeq]=0;
            SetCatalog(catalog);
        }
        internal void SetCatalog(Catalog catalog){
            var map=new Dictionary<int,CatalogTrack>();
            if(catalog!=null && catalog.Mai==mai)
                foreach(var s in catalog.AllTracks)if(s.Id>0)map[s.Id]=s;
            Scanned=map.Count!=0 && catalog.Valid && catalog.Mai==mai;
            songs=map;
            if(pending!=0){
                CatalogTrack current;
                if(bus[Bridge.PhoneAck]==pending)OnResult(bus[Bridge.PhoneResult]);
                else if(!Scanned)ClearRequest("曲库暂不可用，请重新选歌");
                else if(!songs.TryGetValue(requestId,out current) || (queued && current.Special)){
                    // A removed chart is equivalent to a cabinet reporting
                    // PHONE_MISSING. Keep the following reservation intact.
                    OnResult(3);
                    manualNote=null;
                }
            }
        }
        static string Name(string text,int max){
            string s=(text??"").Trim();
            if(s.Length==0||s.Length>2*max || new StringInfo(s).LengthInTextElements>max ||
               s.Any(c=>Char.IsControl(c) || Char.GetUnicodeCategory(c)==UnicodeCategory.Format ||
                        c=='\u2028'||c=='\u2029'))throw new PhoneError("名称需为 1 至 "+max+" 个可见字符",400);
            return s;
        }
        static string Key(string s){return (s??"").Normalize(NormalizationForm.FormKC).Trim().ToUpperInvariant();}
        static int Number(string s){
            int n;if(!Int32.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out n)||n<=0)
                throw new PhoneError("编号无效",400);
            return n;
        }
        void Tell(string device,string note){
            if(String.IsNullOrEmpty(device))return;
            if(notes.Count>=256 && !notes.ContainsKey(device))notes.Clear();
            notes[device]=note;
        }
        int Cost(int id){
            CatalogTrack song;
            if(!songs.TryGetValue(id,out song)) throw new PhoneError("本机没有这首歌，请重新选歌");
            return Math.Max(1,song.Cost);
        }
        internal string Enqueue(string device,string nick,string player,string ids){
            if(!Scanned)throw new PhoneError("先在启动器扫描本机曲库");
            if(Limit==0)throw new PhoneError("请先在机台确认本局曲数");
            string[] raw=(ids??"").Split(',');
            if(raw.Length>Limit || raw.Length>32)throw new PhoneError("本局最多 "+Limit+" 曲");
            int[] songs=raw.Select(Number).ToArray();
            if(songs.Any(id=>this.songs.ContainsKey(id) && this.songs[id].Special))throw new PhoneError("特殊谱请在找歌页单独选择");
            if(songs.Sum(x=>Cost(x))>Limit)throw new PhoneError("超出本局曲数，请检查长曲占用");
            player=Name(player,8);nick=String.IsNullOrWhiteSpace(nick)?player:Name(nick,16);
            var mine=line.Find(e=>e.Device==device);
            // A retry after a lost response must not replace a call notice
            // or invalidate a manager's confirmation for an unchanged list.
            if(mine!=null && mine.Player==player && mine.Nick==nick && mine.Songs.SequenceEqual(songs))
                return "第 "+mine.Ticket+" 号，曲单已保存";
            if(mine!=null && active==mine)throw new PhoneError("已上机，不能改动本局曲单");
            if(line.Any(e=>e!=mine && Key(e.Player)==Key(player)))throw new PhoneError("该游戏名已在排队，请向店主确认");
            if(mine==null){
                if(line.Count>=48) throw new PhoneError("排队已满，请稍后再试");
                mine=new Entry{Device=device,Ticket=++tickets};line.Add(mine);
            }
            mine.Nick=nick;mine.Player=player;mine.Songs=songs;edits++;
            Tell(device,"第 "+mine.Ticket+" 号，曲单已保存");manualNote=null;
            return notes[device];
        }
        internal string Cancel(string device,string ticket){
            int n=Number(ticket);
            var entry=line.Find(e=>e.Device==device && e.Ticket==n);
            if(entry==null)throw new PhoneError("找不到本机的排队记录",404);
            if(active==entry)End("已取消点歌，不影响当前游玩");
            else {if(entry==called)called=null;line.Remove(entry);}
            Tell(device,"已取消排队");
            return notes[device];
        }
        // A confirmation may outlive the page that produced it. Compare under
        // the host lock, including song progress and pending requests, so a
        // second operator cannot skip the next track or clear new arrivals.
        int edits,managementRevision;
        string lastView;
        internal string ManagementRevision {
            get{
                var view=new StringBuilder().Append(edits).Append('/').Append(seq).Append('/').Append(pending)
                    .Append('/').Append(sampledSession).Append('/').Append(Track).Append('/').Append(active==null?0:active.Ticket)
                    .Append('/').Append(active==null?0:active.Position).Append('/').Append(called==null?0:called.Ticket);
                foreach(var e in line)view.Append('/').Append(e.Ticket);
                string value=view.ToString();
                if(value!=lastView){lastView=value;managementRevision++;}
                return managementRevision.ToString(CultureInfo.InvariantCulture);
            }
        }
        internal object Management(){
            return line.Select(x=>new{ticket=x.Ticket,nick=x.Nick,active=x==active,called=x==called,count=x.Songs.Length}).ToArray();
        }
        internal void RemoveWaiting(string ticket){
            int n=Number(ticket);
            var e=line.Find(x=>x.Ticket==n);
            if(e==null || e==active || e==called)throw new PhoneError("此预约已不在等待列表");
            line.Remove(e);Tell(e.Device,"管理员已取消预约");
        }
        internal void ClearWaiting(){
            foreach(var x in line.Where(e=>e!=active && e!=called).ToArray()){
                line.Remove(x);Tell(x.Device,"管理员已清空等待列表");
            }
        }
        internal object State(string device,int revision,bool allowQueue=true,bool allowJump=true){
            var e=line.Find(x=>x.Device==device);string status;
            notes.TryGetValue(device,out status);
            return new { game=mai?"mai":"chu",revision=revision,allowQueue=allowQueue,allowJump=allowJump,scanned=Scanned,online=Online,
                page=Page,limit=Limit,currentLimit=CurrentLimit,track=Track,linked=Linked,status=status??"",manual=knownLimit==0&&ManualLimit>0,busy=pending!=0,
                queue=line.Select(x=>new{ticket=x.Ticket,nick=x.Nick,active=x==active,called=x==called,count=x.Songs.Length,mine=x==e}).ToArray(),
                pendingMine=pending!=0 && sender==device,canJump=allowJump && (active==null || active==e) && CanIssue(),
                mine=e==null?null:new{ticket=e.Ticket,nick=e.Nick,player=e.Player,ids=e.Songs,active=active==e,called=called==e}};
        }
        internal string Jump(string device,string value){
            if(!Scanned)throw JumpRefused("no_catalog","请先扫描本机曲库");
            if(active!=null && active.Device!=device)throw JumpRefused("other_player","请等待叫号");
            int id;
            try{id=Number(value);}
            catch(PhoneError){DiagnosticLog.Phone("invalid_id",0,Track,0);throw;}
            if(!CanIssue())throw JumpRefused(!Online?"offline":Linked?"linked":pending!=0?"pending":
                Page!=1?"outside_selection":"stale_state","请等待机台进入空闲选曲界面");
            CatalogTrack song;
            if(!songs.TryGetValue(id,out song))throw JumpRefused("missing_chart","本机没有这首歌，请重新选歌");
            if(CurrentLimit>0&&Track>0&&Math.Max(1,song.Cost)>CurrentLimit-Track+1)
                throw JumpRefused("no_capacity","剩余曲数不足");
            Issue(device,id,true,false);
            return "请在机台确认选曲";
        }
        PhoneError JumpRefused(string reason,string message){
            DiagnosticLog.Phone(reason,0,Track,0);
            return new PhoneError(message);
        }
        bool CanIssue(){
            // HTTP actions can land between two 100 ms samples. Never bind a
            // stale page or player to a newer track by reading a fresh session
            // only when writing the command.
            if(!Scanned || !Online || Page!=1 || Linked || pending!=0 || sampledSession<=0)return false;
            int beat=bus[Bridge.GameBeat],pid=bus[Bridge.Pid];
            return beat!=0 && (uint)(Bridge.GetTickCount()-beat)<3000U && (pid==0 || pid==connectedPid) &&
                bus[Bridge.GamePage]==1 && bus[Bridge.GameSession]==sampledSession && bus[Bridge.GameTrack]==Track;
        }
        void Issue(string device,int id,bool ask,bool fromQueue){
            if(seq==Int32.MaxValue || seq<0)seq=0;
            if(++seq==bus[Bridge.PhoneAck])seq=seq==Int32.MaxValue?1:seq+1;
            sender=device;queued=fromQueue;requestSession=sampledSession;requestTrack=Track;requestId=id;
            pending=seq;sentAt=Bridge.GetTickCount();
            bus[Bridge.PhoneId]=id;bus[Bridge.PhoneAsk]=ask?(fromQueue?1:2):0;
            bus[Bridge.PhonePlayer]=(active!=null && active.Device==device)?side:Math.Min(1,Math.Max(0,bus[Bridge.GamePlayer]));
            var target=songs[id];
            string master=(target.Constants!=""?target.Constants:target.Levels).Split('/').ElementAtOrDefault(3);
            bus[Bridge.PhoneMaster]=fromQueue && !target.Special && !String.IsNullOrEmpty(master) && master!="-" ? 1:0;
            bus[Bridge.PhoneSeq]=seq;
            DiagnosticLog.Phone(fromQueue?(ask?"queue_offer":"queue_focus"):"jump_issue",id,Track,0);
            Tell(device,ask?(fromQueue?"请在机台确认下一首":"请在机台确认选曲"):"正在定位乐曲");
        }
        void ClearRequest(string reason,string eventName="withdraw",int result=0){
            if(pending!=0){
                DiagnosticLog.Phone(eventName,requestId,requestTrack,result);
                Tell(sender,reason);
            }
            bus[Bridge.PhoneSeq]=0; pending=0;queued=false;sender=null;
        }
        void OnResult(int result){
            // A new booking belongs to the following credit once the player
            // has already selected a live request on this one.
            if(!queued && result==1 && active==null && requestSession>0)consumed=requestSession;
            if(queued && active!=null && active.Device==sender && result>=1 && result<=3)
                active.Position++;
            ClearRequest(result==1?"已定位，请在机台选择难度":result==2?"已取消本首":result==3?"当前模式找不到该谱面":"本次未定位，请在选曲界面重试",
                queued?"queue_result":"jump_result",result);
        }
        void End(string reason){
            if(active==null)return;
            consumed=active.Session;
            ClearRequest(reason);
            DiagnosticLog.Phone("queue_end",0,Track,0);
            Tell(active.Device,reason);line.Remove(active);active=null;zeroSince=0;
        }
        internal void Finish(){
            manualNote=null;
            if(called!=null){Tell(called.Device,"已取消叫号，保留排队位置");called=null;return;}
            End("本局结束");
        }
        internal void Next(){
            manualNote=null;
            if(active!=null){manualNote="请先结束当前玩家的点歌";return;}
            if(line.Count==0){manualNote="暂无排队";return;}
            if(!Online || Linked){manualNote="等待机台就绪";return;}
            if(called!=null)return;
            // A manual call may precede logout, or be made while no player is
            // present. Only a live selection page can claim the ticket and side.
            called=line[0];
            DiagnosticLog.Phone("queue_call",0,Track,0);
            priorSession=bus[Bridge.GamePage]!=1 ? bus[Bridge.GameSession]:0;
            Tell(called.Device,"请上机选曲");
            ClaimCall();
        }
        void ClaimCall(){
            if(called==null || !CanIssue() || bus[Bridge.GamePage]!=1)return;
            int session=bus[Bridge.GameSession];
            if(session<=0 || session==consumed)return;
            int player=bus[Bridge.GamePlayer];bool matched=false;
            for(int i=0;i<(mai?2:1);i++)
                if(Key(bus.GetPlayerName(i))==Key(called.Player)){player=i;matched=true;break;}
            if(priorSession==session && (!matched || Track>1))return;
            Begin(called,true,session,player);
            called=null;
        }
        void Begin(Entry e,bool manual,int session,int player){
            active=e;e.Manual=manual; e.Session=session; side=player==1?1:0;
            e.LastTrack=0;zeroSince=0;manualNote=null;
            DiagnosticLog.Phone(manual?"queue_claim":"queue_match",0,Track,0);
            Tell(e.Device,"请上机选曲");
        }
        internal void Skip(){
            manualNote=null;
            if(active==null){
                manualNote="请先叫号，再跳过曲目";
                return;
            }
            if(queued)ClearRequest("店主已跳过本首","queue_skip");
            if(active.Position<active.Songs.Length)active.Position++;
            if(CanIssue())Offer(true);
        }
        internal void OfferNext(){manualNote=null;if(active!=null && CanIssue())Offer(true);else manualNote="请先叫号并回到选曲界面";}
        void Offer(bool forceAsk){
            if(active==null || active.Position>=active.Songs.Length)return;
            int id=active.Songs[active.Position];
            active.LastTrack=Math.Max(1,Track);
            if(!songs.ContainsKey(id)||songs[id].Special||(CurrentLimit>0&&Track>0&&Cost(id)>CurrentLimit-Track+1)){
                // Match a missing-chart reply. Subsequent tracks should not
                // get stuck retrying this same unavailable song.
                active.Position++;
                DiagnosticLog.Phone("queue_unavailable",id,Track,0);
                Tell(active.Device,"本曲缺失或剩余曲数不足，请在机台另选");return;
            }
            bool unknown=active.Manual && Key(bus.GetPlayerName(side))!=Key(active.Player);
            Issue(active.Device,id,forceAsk || unknown || active.Position!=0 || Track>1,true);
        }
        internal void Tick(int now){
            bus[Bridge.PhoneBeat]=now;
            int beat=bus[Bridge.GameBeat],pid=bus[Bridge.Pid];
            bool wasOnline=Online;
            Online=beat!=0 && (uint)(now-beat)<3000U;
            Page=Online?bus[Bridge.GamePage]:0;
            Track=Online?Math.Max(0,bus[Bridge.GameTrack]):0;
            if(wasOnline!=Online)DiagnosticLog.Phone(Online?"game_online":"game_offline",0,Track,0);
            int session=Online?bus[Bridge.GameSession]:0;
            sampledSession=session;
            int max=Online?bus[Bridge.GameLimit]:0;
            if(Online && pid!=0 && connectedPid!=pid){
                if(connectedPid!=0){End("机台已重启");ClearRequest("机台已重启");priorSession=consumed=0;knownLimit=0;}
                connectedPid=pid;
            }
            // A long maimai chart can shorten this PC. Keep the capacity seen
            // on entry for the next player's list, but use the live limit for jumps.
            currentLimit=max>0 && max<=32?max:0;
            if(currentLimit>0 && (session!=limitSession || knownLimit==0 || !mai ||
                Track<=1 && Page==1 && currentLimit>knownLimit)){
                knownLimit=currentLimit;
                limitSession=session;
            }
            if(pending!=0){
                if(bus[Bridge.PhoneAck]==pending) OnResult(bus[Bridge.PhoneResult]);
                else if(!Online)ClearRequest("游戏连接已中断，选曲请求已取消","game_disconnect");
                else if(Linked)ClearRequest("已进入拼机，选曲请求已取消","link_start");
                else if(requestSession!=session || requestTrack!=Track)
                    ClearRequest("本局或曲次已变化，请重新选歌","track_changed");
                else if((uint)(now-sentAt)>25000U)ClearRequest("等待机台确认超时，请重新选歌","prompt_timeout");
            }
            if(!Online)return;
            if(active!=null){
                if(session>0 && active.Session>0 && session!=active.Session)End("本局已结束");
                else if(session>0 && active.Session==0)active.Session=session;
                if(active!=null && Page==0 && session==0){
                    if(zeroSince==0)zeroSince=now;
                    if((uint)(now-zeroSince)>3000U && active.Session!=0)End("已下机");
                }else zeroSince=0;
            }
            if(!CanIssue())return;
            ClaimCall();
            if(active==null && called==null && line.Count>0 && Track==1 && session>0 && consumed!=session){
                // Only the head of the line can claim this PC. Never expose
                // logged-in cabinet names, card numbers or session tags to HTTP.
                for(int i=0;i<(mai?2:1);i++){
                    string player=Key(bus.GetPlayerName(i));
                    if(player!="" && player==Key(line[0].Player)){
                        Begin(line[0],false,session,i); break;
                    }
                }
            }
            if(active==null)return;
            if(!active.Manual && (session==0 || session!=active.Session || Key(bus.GetPlayerName(side))!=Key(active.Player)))return;
            if((Track>=1 && Track>active.LastTrack && Track<=CurrentLimit) ||
                (active.Manual && Track==0 && active.LastTrack==0))Offer(false);
        }
        internal void Close(){
            ClearRequest("服务已关闭","host_close");bus[Bridge.PhoneBeat]=0;
            bus.SetPlayerName(0,"");bus.SetPlayerName(1,"");
        }
    }
}

