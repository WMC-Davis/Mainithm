using System;
using HarmonyLib;
using Manager;
using MelonLoader;
using Process;

namespace Mainithm.Maimai
{
    // Independent from the LAN room: the cabinet can browse phone requests
    // while running alone. No user IDs, card IDs or credentials cross this map.
    internal static class PhoneSession
    {
        const int Other=3,Playing=2;
        static int nextSession=Bridge.GetTickCount()&int.MaxValue;
        static int session,phase,sampled,seenTrack,players,observed,observedAt;
        static int readyAt;
        static bool ready,reported,initialized,warned;
        static int NextSession()
        {
            if(nextSession>=int.MaxValue)nextSession=0;
            return ++nextSession;
        }
        static bool Fresh(Bridge pipe)
        {
            if(pipe==null)return false;
            int beat=pipe[Bridge.PhoneBeat];
            return beat!=0 && unchecked((uint)(Bridge.GetTickCount()-beat))<3000;
        }
        internal static bool CanBrowse(Bridge pipe)
        {
            return Fresh(pipe) && phase==Other && session>0 && players!=0 &&
                !GameManager.IsCourseMode && !GameManager.IsFreedomMode && !GameManager.IsKaleidxScopeMode &&
                (!pipe.Live || (pipe[Bridge.Room]==0 && pipe[Bridge.Arm]==0));
        }
        internal static void Browsing(bool value)
        {
            ready=value;
            if(value) readyAt=Bridge.GetTickCount();
        }
        internal static int Pending(Bridge pipe)
        {
            if(pipe==null)return 0;
            int seq=pipe[Bridge.PhoneSeq];
            return seq>0 && pipe[Bridge.PhoneAck]!=seq?seq:0;
        }
        internal static bool Current(Bridge pipe,int seq,int song,int player)
        {
            return seq>0 && song>0 && (uint)player<2 && (players&(1<<player))!=0 &&
                   CanBrowse(pipe) && pipe[Bridge.GameSession]==session &&
                   pipe[Bridge.GameTrack]==(int)GameManager.MusicTrackNumber &&
                   pipe[Bridge.PhonePlayer]==player && pipe[Bridge.PhoneId]==song && Pending(pipe)==seq;
        }
        internal static void Ack(int seq,int result)
        {
            var pipe=TrackGate.Pipe;
            if(seq<=0 || Pending(pipe)!=seq)return;
            pipe[Bridge.PhoneResult]=result;
            pipe.PublishPhone(seq,result);
            pipe[Bridge.PhoneAck]=seq;
            observed=0;
        }
        static void Invalidate()
        {
            var pipe=TrackGate.Pipe;
            if(pipe==null)return;
            pipe[Bridge.GamePage]=0;
            pipe[Bridge.GameSession]=pipe[Bridge.GameTrack]=pipe[Bridge.GameLimit]=pipe[Bridge.GamePlayer]=0;
            for(int i=0;i<2;i++)pipe.SetPlayerName(i,"");
            Ack(Pending(pipe),4);
            pipe[Bridge.GameBeat]=Bridge.GetTickCount();
            reported=false;
        }
        internal static void Clear()
        {
            EndSelection();
            phase=session=players=seenTrack=observed=0;
            ready=false;
            Invalidate();
        }
        static void SetPhase(int value)
        {
            phase=value;ready=false;
            sampled=unchecked(Bridge.GetTickCount()-200);
        }
        static void Sample(Bridge pipe,int now)
        {
            int mask=0;
            var users=MAI2.Util.Singleton<UserDataManager>.Instance;
            if(users==null)return;
            for(int i=0;i<2;i++){
                var user=users.GetUserData(i);
                string name="";
                if(user!=null && user.IsEntry){
                    mask|=1<<i;
                    if(!user.IsGuest() && user.Detail!=null) name=user.Detail.UserName??"";
                }
                // The web service erases both names when closed. It can be
                // reopened between samples, so republish even unchanged names.
                pipe.SetPlayerName(i,name);
            }
            int track=(int)GameManager.MusicTrackNumber;
            int max=(int)GameManager.GetMaxTrackCount();
            if(mask==0 || track<=0){Invalidate();session=players=0;return;}
            if(session==0 || track<seenTrack || mask!=players){
                Ack(Pending(pipe),4);
                session=NextSession();
                ready=false;
            }
            if(seenTrack!=track){ready=false;Ack(Pending(pipe),4);}
            seenTrack=track;players=mask;
            pipe[Bridge.GamePlayer]=(mask&1)!=0?0:1;
            pipe[Bridge.GameSession]=session;
            pipe[Bridge.GameTrack]=track;
            // Use the cabinet's effective total. Playing a long chart can
            // reduce it mid-credit. Unknown/unsupported counts stay unknown.
            pipe[Bridge.GameLimit]=max>=track && !GameManager.IsFreedomMode && !GameManager.IsCourseMode &&
                                    !GameManager.IsKaleidxScopeMode?max:0;
            bool selectable=ready && unchecked((uint)(now-readyAt))<180 && CanBrowse(pipe);
            pipe[Bridge.GamePage]=selectable?1:phase;
            pipe[Bridge.GameBeat]=now;
            reported=true;
        }
        static readonly Bridge.ClockSample timing=new Bridge.ClockSample();
        static bool clockUnavailable,selecting;
        static int updates;
        static long frequency;
        internal static void SelectionUpdate(){
            if(selecting)updates++;
        }
        internal static void EndSelection(){
            selecting=false;updates=0;timing.Reset();
        }
        // This independent probe does not require a phone heartbeat or read
        // player data. It never sets Unity or game timing properties.
        static void SampleClock(Bridge pipe,int now){
            if(!selecting || clockUnavailable)return;
            int count=updates;updates=0;
            try{
                if(!UnityEngine.Application.isFocused){timing.Reset();return;}
                if(frequency==0 && !Bridge.QueryPerformanceFrequency(out frequency))return;
                timing.RecordAt(pipe,now,Bridge.Counter,frequency,UnityEngine.Time.deltaTime,
                    GameManager.GetGameMSecAdd(),UnityEngine.Time.timeScale,UnityEngine.Time.unscaledDeltaTime,
                    UnityEngine.Application.targetFrameRate,UnityEngine.QualitySettings.vSyncCount,
                    UnityEngine.Time.fixedDeltaTime,count);
            }catch(Exception){clockUnavailable=true;}
        }
        internal static void Tick()
        {
            var pipe=TrackGate.Pipe;
            if(pipe==null)return;
            try {
                TrackPolicy.Sync(pipe);
                int now=Bridge.GetTickCount();
                if(!initialized){Invalidate();initialized=true;}
                SampleClock(pipe,now);
                if(unchecked((uint)(now-sampled))<100)return;
                sampled=now;
                if(!Fresh(pipe)){
                    if(reported)Invalidate();
                    return;
                }
                if(phase==0){
                    if(reported)Invalidate();
                    pipe[Bridge.GameBeat]=now;
                } else Sample(pipe,now);
                int pending=Pending(pipe);
                if(pending!=observed){observed=pending;observedAt=now;}
                if(pending>0 && !DetailGuard.PhoneDialog &&
                   (!CanBrowse(pipe) || unchecked((uint)(now-observedAt))>1250)) Ack(pending,4);
            } catch(Exception e) {
                if(!warned) MelonLogger.Warning("[Mainithm] Phone state disabled: "+e.GetBaseException().Message);
                warned=true;ready=false;
                if(reported)Invalidate();
            }
        }

        [HarmonyPatch(typeof(GameManager),"SetMaxTrack")]
        static class CountReady
        {
            static void Postfix(){if(phase==0)SetPhase(Other);}
        }
        [HarmonyPatch(typeof(MusicSelectProcess),"OnStart")]
        static class Selector
        {
            static void Postfix(){
                SetPhase(Other);
                EndSelection();selecting=true;
            }
        }
        [HarmonyPatch(typeof(GameProcess),"OnStart")]
        static class InSong
        {
            static void Postfix(){EndSelection();if(phase!=0)SetPhase(Playing);}
        }
        [HarmonyPatch(typeof(GameProcess),"OnRelease")]
        static class Result
        {
            static void Prefix(){if(phase!=0)SetPhase(Other);}
        }
        [HarmonyPatch(typeof(GameManager),"Clear")]
        static class Reset
        {
            static void Prefix(){Clear();}
        }
        [HarmonyPatch(typeof(EntryProcess),"OnStart")]
        static class Entry
        {
            static void Prefix(){Clear();}
        }
        [HarmonyPatch(typeof(GameOverProcess),"OnStart")]
        static class Logout
        {
            static void Prefix(){Clear();}
        }
    }
}
