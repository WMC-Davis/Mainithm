using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.IO;

namespace Mainithm
{
    // Only the network thread owns round state and publishes timing commands.
    internal sealed partial class Link : IDisposable
    {
        readonly bool mai;
        readonly string code;
        readonly IPAddress address;
        readonly int port;
        readonly Action<string> log;
        readonly Bridge bus;
        readonly CabinetArt art;
        internal void ApplySkin(SkinBook skin)
        {
            if(mai) bus.PublishMai(MaiAtlas.Create(skin));
            else art.ApplySkin(skin);
        }
        internal void RefreshArt(string gamePath="")
        {
            int now=Bridge.GetTickCount();
            UiBeat=now;
            if(art==null || !Connected || Simulating || stop) return;
            try {art.Refresh(now,gamePath,false,wantedCatalog);}
            catch(Exception e) {
                log("中二提示绘制失败，回到内置样式  "+e.Message);
                art.ApplySkin(null);
            }
        }
        readonly Thread worker;
        volatile TcpClient client;
        volatile TcpListener server;
        volatile bool stop;
        internal volatile bool Connected, Simulating, Owner, Started;
        internal volatile int UiBeat;
        int lastPanel;
        long nextTrace;
        internal void StartTrack() { if(Owner && Phase==3) Interlocked.Exchange(ref goCue, Current); }
        int goCue;
        internal volatile int Current, Phase, Latency, Trim, Completed;
        internal volatile string Status="等待连接", Device="未检测到插件", Track="";
        internal volatile int Cancel;
        int Cue;
        internal volatile int DetailFlags;
        // The network thread owns publication of both the room and its origin.
        // -1 is simulation, -2..-1000001 encode a manual request for ID 1..1000000.
        internal void InviteManual(int id){
            if(Connected && Current==0 && id>0 && id<=1000000)Interlocked.Exchange(ref Cue,-id-1);
        }
        static int RequestedId(int cue){return cue < -1 ? -cue-1 : cue;}
        internal volatile PeerService Peer;
        internal long PhoneMarker;
        internal bool CanOfferPhone(IPAddress ip){
            var connection=Peer;
            return connection!=null && connection.Local.Equals(ip);
        }
        internal static int ClampTrim(int value) { return Math.Max(-2000,Math.Min(2000,value)); }
        internal long LastErrorUs;
        int request, remote, result, error;
        bool echoed, accepted, proposed, committed, marked;
        long opened, firstReady, when, partnerWhen, finished, localDelta, remoteDelta;
        Clock clock;
        string lastLog;
        internal Link(bool host,string ip,string pin,Action<string> logger,string suffix="",int tcpPort=39270)
            : this(host,host,ip,pin,logger,null,suffix,tcpPort) {}
        internal Link(bool mai,bool listen,string ip,string pin,Action<string> logger,Catalog local=null,string suffix="",int tcpPort=39270)
        {
            this.mai=mai; this.listen=listen; publishLive=String.IsNullOrEmpty(suffix);
            code=pin; log=logger; address=IPAddress.Parse(ip); port=tcpPort;
            SetCatalog(local);
            var atlas=mai?MaiAtlas.Create(null):null;
            bus=new Bridge(mai,suffix);
            if(!mai) art=new CabinetArt(bus,logger);
            else bus.PublishMai(atlas);
            bus.Clear();
            request=bus[Bridge.Request];
            worker=new Thread(Run) { IsBackground=true, Name="Mainithm LAN" };
            worker.Start();
        }
        internal void Invite(int id,bool simulation) { if(Connected && Current==0) Interlocked.Exchange(ref Cue,simulation ? -1 : id); }
        internal void Join() { if(Connected && Current!=0) Interlocked.Exchange(ref Cue,Current); }
        internal void Abort() { Cancel=Current; }
        void Say(string message)
        {
            if(message!=lastLog) {lastLog=message;log(message);}
        }
        void Reset()
        {
            bus.Clear(); rejectedUntil=0; Current=Phase=remote=Cue=Cancel=result=error=0;
            Owner=Started=false; goCue=0;
            echoed=accepted=proposed=committed=marked=Simulating=false;
            firstReady=when=partnerWhen=finished=localDelta=remoteDelta=0;
            Track="";
        }
        void Run()
        {
            while(!stop)
            {
                try
                {
                    if(listen)
                    {
                        server=new TcpListener(address,port);
                        server.Start(1);
                        Status=mai?"等待中二连接":"等待舞萌连接";
                        while(!stop && !server.Pending()) {CheckDevice();Thread.Sleep(200);}
                        if(stop) break;
                        client=server.AcceptTcpClient();
                    }
                    else
                    {
                        Status=mai?"正在连接中二":"正在连接舞萌";
                        client=new TcpClient(AddressFamily.InterNetwork);
                        var connect=client.BeginConnect(address,port,null,null);
                        using(var handle=connect.AsyncWaitHandle)
                            if(!handle.WaitOne(1800)) throw new IOException("连接超时，请检查地址和 TCP 39270");
                        client.EndConnect(connect);
                    }
                    using(var wire=new Wire(client,listen,mai,code))
                    {
                        Peer=new PeerService((IPEndPoint)client.Client.LocalEndPoint,
                            (IPEndPoint)client.Client.RemoteEndPoint,wire.PeerKey);
                        Synchronize(wire);
                        request=bus[Bridge.Request]; Connected=true;
                        Say("配对成功  "+client.Client.RemoteEndPoint);
                        while(!stop)
                        {
                            if(listen) {Host(wire);Thread.Sleep(20);} else Guest(wire);
                        }
                    }
                }
                catch(Exception ex)
                {
                    if(!stop) { Status="等待重连"; Say(ex.Message); }
                }
                finally
                {
                    Connected=false;Peer=null;
                    ForgetCatalog();
                    if(client!=null) client.Close();
                    if(server!=null) server.Stop();
                    // Once committed each plugin can finish without the network.
                    if(committed && !Simulating)
                        while(Clock.Now<when+250000 && bus[Bridge.Done]!=Current) Thread.Sleep(10);
                    Reset();
                }
                for(int i=0;i<10 && !stop;i++) Thread.Sleep(100);
            }
            bus.Dispose();
        }
        long checkTime;
        bool present;
        bool CheckDevice()
        {
            if(Clock.Now<checkTime) return present;
            checkTime=Clock.Now+500000;
            present=false;
            try
            {
                if(bus[Bridge.Plugin]==2 && bus[Bridge.Pid]>0)
                    using(var p=Process.GetProcessById(bus[Bridge.Pid]))
                        present=!p.HasExited && (p.ProcessName.Equals(mai?"Sinmai":"chusanApp",StringComparison.OrdinalIgnoreCase) ||
                            port!=39270 && p.Id==Process.GetCurrentProcess().Id);
            }
            catch(ArgumentException) {}
            Device=present ? (bus[Bridge.Card]==0 ? "等待点已加载，请使用手动招募" : "插件已加载") :
                bus[Bridge.Plugin]==1 ? "插件已加载，等待点未匹配" : "等待游戏载入插件";
            return present;
        }
        void Begin(int tag, Song song,bool sim,bool reverse,bool manual)
        {
            if(!sim && (song==null || song.Blocked)) throw new InvalidDataException("拒绝不兼容曲目");
            Reset(); Owner=listen!=reverse; opened=Clock.Now; Simulating=sim;
            if(!sim)
            {
                bus[Bridge.ChuId]=song.Chu;bus[Bridge.Mai1]=song.A;bus[Bridge.Mai2]=song.B;
                Track=song.Title+"    舞萌 "+song.A+(song.A==song.B?"":"/"+song.B)+"    中二 "+song.Chu;
            }
            else Track="模拟开局（不控制游戏）";
            bus[Bridge.Owner]=Owner?1:0;
            bus[Bridge.ManualRoom]=manual?tag:0;
            bus[Bridge.Room]=tag;
            Current=tag;
            DiagnosticLog.Add("session",new{tag,sim,manual,mai,host=listen,maiId=sim?0:song.A,chuId=sim?0:song.Chu});
            Say((Owner?"已发起  ":"收到邀请  ")+Track);
            if(!sim && song.Audio!="ok")Say(song.Advice);
        }
        void UpdateLocal()
        {
            bool device=CheckDevice();
            bus[Bridge.UiBeat]=UiBeat;bus[Bridge.DetailFlags]=DetailFlags&3;
            int view=device && (uint)(Bridge.GetTickCount()-bus[Bridge.ViewTick])<350U ? bus[Bridge.View]:0;
            int focus=bus[Bridge.Focus];
            if(view!=lastPanel && view>0 && Clock.Now>nextTrace) {
                Say("游戏界面 "+view+"，曲目 "+focus+"，原生位置 "+bus[Bridge.Kind]);
                nextTrace=Clock.Now+400000;
            }
            lastPanel=view;
            int tag=Current;
            if(tag!=0)
            {
                if(!committed && (Cancel==tag || Clock.Now-opened>120000000)) error=5;
                if((accepted || Owner) && !Simulating && !device) error=6;
                if(accepted && !Simulating && error==0 && bus[Bridge.Arm]!=tag) bus[Bridge.Arm]=tag;
                if(!Simulating && bus[Bridge.Done]==tag)
                {
                    error=bus[Bridge.Result];
                    if(error==2) Say((mai?"舞萌":"中二")+"实际曲目 ID 为 "+bus[Bridge.Observed]+"，与房间不符");
                    if(error==0 && committed && result!=2)
                    {
                        result=2;
                        localDelta=Clock.Us(bus.Read64(Bridge.Actual))-when;
                        Say("本机放行偏差 "+(localDelta/1000.0).ToString("+0.00;-0.00;0")+" ms");
                    }
                    if(!marked && bus[Bridge.AudioTag]==tag)
                    {
                        marked=true;
                        Say((mai?"StartMusic":"首次 SmpWait 更新")+" 距放行 "+
                            ((Clock.Us(bus.Read64(Bridge.Audio))-when-localDelta)/1000.0).ToString("F2")+" ms");
                    }
                }
                if(accepted && result==0 && (Simulating || bus[Bridge.Ready]==tag))
                {
                    result=1; firstReady=Clock.Now; Say("本机已到开局等待点");
                }
                if(result==1 && !committed && Clock.Now-firstReady>16500000) error=1;
                if(committed && Simulating && Clock.Now>=when) result=2;
                if(committed && result!=2 && Clock.Now>when+1200000) error=1;
            }
            Phase=tag==0 ? 1 : committed ? 4 : accepted ? 3 : 2;
            bus[Bridge.Go]=Started && (!Owner || echoed) && error==0 ? tag : 0;
            if(tag==0 && rejectedUntil>Clock.Now) Phase=5;
            else bus[Bridge.CutId]=0;
            bus[Bridge.Stage]=Simulating ? 0 : Phase;
            bus[Bridge.Beat]=Bridge.GetTickCount();
            Status=Phase==5 && bus[Bridge.CutId]!=0 ? "音源不同，无法拼机" : tag==0 ? "已配对，等待招募" : !accepted ? (Owner?"等待对方准备":"收到招募，在游戏内准备") :
                committed ? "已安排同步开局" : result==1 ? "本机已就绪，等待对端" : remote==1 ? "对端已就绪，等待本机" : Started?"房主已开始，等待加载":Owner?"对方已准备，请确认开局":"已准备，等待房主开始";
        }
        long rejectedUntil;
        void Commit()
        {
            committed=true;
            DiagnosticLog.Add("commit",new{tag=Current,sim=Simulating,host=listen,targetUs=when});
            if(!Simulating)
            {
                bus.Put64(Bridge.Target,Clock.Ticks(when));
                bus[Bridge.Commit]=Current;
            }
            Say("双方就绪，已安排放行");
        }
        // The TCP listener arbitrates simultaneous invites. Ownership is per song.
        void ReleaseReady()
        {
            if(committed) return;
            if(accepted) Say("已取消准备，招募保留");
            Started=echoed=accepted=proposed=false;
            goCue=0;
            bus[Bridge.Go]=bus[Bridge.Arm]=0;
            result=remote=0;
            firstReady=when=partnerWhen=0;
        }
        void ReceiveIntent(bool ready,bool start)
        {
            if(Owner)
            {
                if(!ready) ReleaseReady();
                else { accepted=true; echoed=Started && start; }
            }
            else if(accepted && start) Started=true;
        }
        int ReadIntent()
        {
            int cue=Interlocked.Exchange(ref Cue,0);
            int seq=bus[Bridge.Request];
            if(seq!=request)
            {
                request=seq;
                int id=bus[Bridge.Music];
                if(id>0 && Current==0) cue=id;
                else if(Current!=0 && bus[Bridge.ForRoom]==Current)
                {
                    if(id==Bridge.Cancel) Cancel=Current;
                    if(id==Bridge.Join) cue=Current;
                    if(id==Bridge.Start && Owner && accepted) goCue=Current;
                    if(id==Bridge.Unready && !Owner && !Started && !committed) { cue=0; ReleaseReady(); }
                }
            }
            if(Current!=0)
            {
                if(!Owner && cue==Current && !accepted)
                {
                    if(Simulating || CheckDevice()) { accepted=true; Say("本机已准备"); }
                    else Say("请先启动游戏并确认插件已加载");
                }
                if(Owner && accepted && !Started && Interlocked.Exchange(ref goCue,0)==Current)
                { Started=true; Say("房主确认开局"); }
                return 0;
            }
            int wanted=RequestedId(cue);
            Song choice=wanted>0?FindSong(wanted,mai):null;
            if(wanted>0 && (choice!=null ? choice.Blocked : IsKnownCut(wanted)))
            {
                bus[Bridge.CutId]=wanted;
                rejectedUntil=Clock.Now+3500000;
                Say("音源不同，无法拼机"+(choice==null?"":"  "+choice.Title));
                return 0;
            }
            if(wanted>0 && (choice==null || !CheckDevice()))
            {
                bus[Bridge.CutId]=0; rejectedUntil=Clock.Now+3000000;
                Say(choice==null?"两台机未同时收录该曲，或新曲尚未开放":"本机插件尚未加载");return 0;
            }
            return cue;
        }
        static int NewTag() { return (Guid.NewGuid().GetHashCode()&0x7fffffff)|1; }
        int MaiOffset()
        {
            return ClampTrim(Trim);
        }
        void Host(Wire w)
        {
            if(Current==0 && (peerPending || PendingChange())){RequestSync(w);return;}
            int cue=ReadIntent();
            if(cue!=0) Begin(NewTag(),FindSong(RequestedId(cue),mai),cue==-1,false,cue< -1);
            UpdateLocal();
            if(error!=0) {Fail(error);UpdateLocal();}
            long a=Clock.Now;
            w.Send(new long[]{Current,Simulating?-1:bus[Bridge.Mai1],result,partnerWhen,committed?1:0,a,Latency,Owner?0:1,accepted?1:0,Started?1:0,
                bus[Bridge.ManualRoom]!=0?1:0,0,Interlocked.Read(ref PhoneMarker)});
            long[] r=w.Receive();
            long d=Clock.Now;
            clock.Sample(a,r[0],r[1],d);Latency=(int)clock.Rtt;
            Peer.Update(r[12]);
            if(r[11]==SyncRequest)peerPending=true;
            if(Current==0 && r[2]==0 && r[8]!=0 && r[8]>=-1000001 && r[8]<=int.MaxValue)
            {
                Song requested=FindSong(RequestedId((int)r[8]),!mai);
                if(r[8]==-1 || (requested!=null && !requested.Blocked))
                    Begin(NewTag(),requested,r[8]==-1,true,r[8]< -1);
                return;
            }
            if(Current==0 || r[2]!=Current) return;
            if(r[3]!=0) {Fail((int)r[3]);return;}
            ReceiveIntent(r[4]==1,r[9]==1);
            remote=(int)r[5];
            if(!committed && (Simulating || Started) && result==1 && remote==1 && clock.Locked)
            {
                if(!proposed)
                {
                    // The listener is the time authority, but the trim follows
                    // maimai. CHU as listener reverses the local-minus-peer sign.
                    if(!mai && (r[10]<-2000 || r[10]>2000)){Fail(1);return;}
                    int adjusted=mai?MaiOffset():(int)r[10];
                    Say("本局舞萌补偿 "+adjusted+" ms");
                    long diff=(mai?1L:-1L)*(adjusted-100)*1000L;
                    long t=d+1200000+Math.Max(0,-diff);
                    when=t+diff;partnerWhen=t+clock.Offset;proposed=true;
                    DiagnosticLog.Add("plan",new{tag=Current,sim=Simulating,hostMai=mai,trimMs=adjusted,
                        hostTargetUs=when,guestTargetUs=partnerWhen,peerMinusHostUs=clock.Offset,rttUs=clock.Rtt});
                }
                else if(r[6]==partnerWhen)
                {
                    if(when-d<500000 || partnerWhen-clock.Offset-d<500000 || Cancel==Current)
                    { Fail(5);return; }
                    Commit();
                }
            }
            if(committed && result==2 && remote==2)
            {
                if(finished==0)
                {
                    finished=d;remoteDelta=r[7];LastErrorUs=mai?localDelta-remoteDelta:remoteDelta-localDelta;
                    Say(Simulating?"模拟通过，未触发游戏":"两端放行相对计划的偏差差值 "+(LastErrorUs/1000.0).ToString("F2")+" ms");
                    DiagnosticLog.Add("pair",new{tag=Current,sim=Simulating,hostMai=mai,
                        hostDeltaUs=localDelta,guestDeltaUs=remoteDelta,maiMinusChuErrorUs=LastErrorUs});
                    Completed++;
                }
                if(d-finished>600000) Reset();
            }
            else if(committed && d>Math.Max(when,partnerWhen-clock.Offset)+2000000) Fail(1);
        }
        void Guest(Wire w)
        {
            long[] h=w.Receive(); long b=Clock.Now;
            if(h[11]==SyncStart)
            {
                // An idle listener can signal a rescan immediately after
                // closing a previous room, before sending an idle heartbeat.
                if(Current!=0)Reset();
                Synchronize(w);
                return;
            }
            Peer.Update(h[12]);
            Latency=(int)h[6];
            if(h[0]!=Current)
            {
                if(h[0]==0) Reset();
                else
                {
                    Song s=FindSong((int)h[1],true);
                    if(s==null && h[1]!=-1) throw new IOException("双方曲库版本不同");
                    Begin((int)h[0],s,h[1]==-1,h[7]==1,h[10]==1);
                }
            }
            ReceiveIntent(h[8]==1,h[9]==1);
            int cue=ReadIntent();
            remote=(int)h[2];
            UpdateLocal();
            if(result==1 && !committed && h[3]>0)
            {
                if(h[3]-Clock.Now<150000 || h[3]-Clock.Now>5000000) error=1;
                else if(h[4]==1 && when==h[3] && error==0) Commit();
                else when=h[3];
            }
            if(result==2 && finished==0) {finished=Clock.Now;Completed++;if(Simulating) Say("模拟通过，未触发游戏");}
            if(error!=0) {bus[Bridge.Arm]=0;Say(Reason(error));}
            w.Send(new long[]{b,Clock.Now,Current,error,accepted?1:0,result,when,localDelta,cue,Started?1:0,
                               mai?MaiOffset():0, PendingChange()?SyncRequest:0,Interlocked.Read(ref PhoneMarker)});
        }
        static string Reason(int reason)
        {
            switch(reason)
            {
                case 1:return "等待超时，恢复单机";
                case 2:return "歌曲不符，恢复单机";
                case 3:return "原生联机或特殊模式，跳过同步";
                case 5:return "招募取消或过期";
                case 6:return "插件掉线，恢复单机";
                default:return "同步异常，恢复单机";
            }
        }
        void Fail(int n) {DiagnosticLog.Add("failed",new{tag=Current,reason=n,phase=Phase});Say(Reason(n));Reset();}
        public void Dispose()
        {
            stop=true;
            if(client!=null) client.Close();
            if(server!=null) server.Stop();
            worker.Join(4000);
        }
    }
}
