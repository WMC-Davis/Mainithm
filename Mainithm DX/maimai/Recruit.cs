using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Manager;
using Process;
using MelonLoader;
using Row = Process.MusicSelectProcess.CombineMusicSelectData;
using Entry = Process.MusicSelectProcess.MusicSelectData;

namespace Mainithm.Maimai
{
    // The last folder in SDEZ 1.70 owns exactly one row. Replace its waiting
    // placeholder only. No Party peer, IP address or JoinActive is fabricated.
    [HarmonyPatch(typeof(MusicSelectProcess),"IsConnectStart")]
    internal static class RecruitFolder
    {
        sealed class State
        {
            internal int Tag, Song, Rejected;
            internal int DirectTag, DirectSong, NextProbe;
            internal Row Wait, Local;
            internal bool Refresh, Moved;
        }
        static readonly ConditionalWeakTable<MusicSelectProcess,State> states =
            new ConditionalWeakTable<MusicSelectProcess,State>();
        static readonly FieldInfo ConnectList=AccessTools.Field(typeof(MusicSelectProcess),"_connectCombineMusicDataList");
        static readonly MethodInfo Next=AccessTools.Method(typeof(MusicSelectProcess),"SyncNext");

        internal static bool Active(MusicSelectProcess p)
        {
            State s;
            if(p==null || !states.TryGetValue(p,out s) || s.Local==null ||
               p.IsConnectingMusic || p.RecruitData!=null) return false;
            var folders=p.CombineMusicDataList;
            int last=folders.Count-1;
            return last>=0 && folders[last].Count==1 && folders[last][0]==s.Local;
        }
        static int Room(Bridge pipe)
        {
            if(pipe==null || !pipe.Live || pipe[Bridge.Owner]!=0 ||
               GameManager.IsCourseMode || GameManager.IsFreedomMode) return 0;
            int phase=pipe[Bridge.Stage];
            return phase==2 || phase==3 ? pipe[Bridge.Room] : 0;
        }
        internal static bool Browsing(MusicSelectProcess p)
        {
            return (p.IsMusicSeq(-1) || p.IsGenreSeq(-1)) && !p.SharedIsInputLock &&
                p.SharedSlideScrollCount<=0 && !p.JoinActive && !p.RecruitActive;
        }
        internal static bool TryGet(MusicSelectProcess p,out int room,out int song)
        {
            room=song=0;
            var pipe=TrackGate.Pipe;
            int current=Room(pipe);
            if(current<=0 || pipe[Bridge.Stage]!=2 || p==null || p.IsConnectingMusic ||
               p.RecruitData!=null || !Browsing(p)) return false;
            int a=pipe[Bridge.Mai1], b=pipe[Bridge.Mai2];
            var state=states.GetValue(p,delegate(MusicSelectProcess x){return new State();});
            if(Active(p))
            {
                if(state.Tag!=current) return false;
                song=state.Song;
            }
            else
            {
                // A mod may remove or reorder the Party slot. The notification
                // can still use an ordinary playable row without fabricating a
                // genre. Never scan thousands of songs every input frame.
                int now=Bridge.GetTickCount();
                if(state.DirectTag!=current || (state.DirectSong==0 && unchecked(now-state.NextProbe)>=0))
                {
                    int category,index;
                    var direct=Find(p,a,b,out category,out index);
                    state.DirectSong=direct==null?0:direct.MusicData.GetID();
                    state.DirectTag=current;
                    state.NextProbe=unchecked(now+1000);
                    if(direct!=null) MelonLogger.Msg("[Mainithm] Invite using ordinary category "+category+", music "+state.DirectSong);
                }
                song=state.DirectSong;
            }
            if(song<=0 || (song!=a && song!=b) || current!=Room(pipe)) return false;
            room=current;
            return true;
        }
        // Only offer a locally selectable chart. Ignore the Party placeholder,
        // random entries and any prior invitation when weighing STD/DX variants.
        static Entry Find(MusicSelectProcess p,int a,int b,out int category,out int index)
        {
            category=index=0;
            Entry fallback=null;
            for(int i=0;i<p.CombineMusicDataList.Count-1;i++)
            {
                var folder=p.CombineMusicDataList[i];
                for(int j=0;j<folder.Count;j++)
                {
                    var row=folder[j];
                    if(row==null || row.isWaitConnectScore || row.isRandomScore) continue;
                    for(int k=0;k<row.musicSelectData.Count;k++)
                    {
                        var e=row.musicSelectData[k];
                        if(e==null || e.MusicData==null || !e.isEnableMusic) continue;
                        int id=e.MusicData.GetID();
                        if(id<=0 || (id!=a && id!=b)) continue;
                        if(k==(int)p.ScoreType) { category=i; index=j; return e; }
                        if(fallback==null) { category=i; index=j; fallback=e; }
                    }
                }
            }
            return fallback;
        }
        // A replacement must not silently change the selected song before
        // the guest has confirmed it. Relocate to the old song's ordinary
        // row if it was being viewed, and never strand a hidden genre cursor.
        static bool PrepareCursor(MusicSelectProcess p,int previous,int incoming)
        {
            if(p.CurrentCategorySelect!=p.CombineMusicDataList.Count-1) return false;
            if(previous>0 && previous!=incoming)
            {
                int category,index;
                Find(p,previous,previous,out category,out index);
                p.CurrentCategorySelect=category;
                p.CurrentMusicSelect=index;
            }
            return true;
        }
        static Row LocalRow(Entry e)
        {
            int id=e.MusicData.GetID();
            var row=new Row { existStandardScore=id<10000, existDeluxeScore=id>=10000 && id<20000 };
            // Same two score slots as SetConnectData, without its second,
            // timed jacket toast on top of the interactive invitation.
            for(int i=0;i<2;i++) row.musicSelectData.Add(new Entry(e.MusicData,e.ScoreData,0));
            return row;
        }

        static void Postfix(MusicSelectProcess __instance,ref bool __result)
        {
            var p=__instance;
            var pipe=TrackGate.Pipe;
            int tag=Room(pipe);
            State s;
            if(!states.TryGetValue(p,out s))
            {
                if(tag==0) return;
                s=states.GetValue(p,delegate(MusicSelectProcess x){return new State();});
            }
            // A genuine maimai recruit has priority, including when it arrives
            // while the local invite is open. Never restore over its data.
            if(__result || p.RecruitData!=null || p.IsConnectingMusic)
            {
                if(s.Local!=null) { s.Refresh=true; s.Local=s.Wait=null; s.Tag=s.Song=0; }
                return;
            }
            if(s.Tag==tag || (tag!=0 && tag==s.Rejected) || !Browsing(p)) return;
            try
            {
                var rows=(List<Row>)ConnectList.GetValue(p);
                int last=p.CombineMusicDataList.Count-1;
                if(last<1 || rows.Count!=1 || p.CombineMusicDataList[last].Count!=1 ||
                   rows[0]!=p.CombineMusicDataList[last][0] || (s.Local==null ? !rows[0].isWaitConnectScore : rows[0]!=s.Local))
                    return;
                // PartyExec replaces ONLY the last entry on each side. Fail
                // closed if a different build / mod has reordered this folder.
                foreach(var genres in p.GenreSelectDataList)
                    if(genres.Count!=last+1 || genres[last].categoryID!=198) return;
                int category,index;
                Entry song=tag>0 ? Find(p,pipe[Bridge.Mai1],pipe[Bridge.Mai2],out category,out index) : null;
                if(Room(pipe)!=tag) return;
                Row local=song==null ? null : LocalRow(song);
                s.Rejected=local==null ? tag : 0;
                if(local==null && s.Local==null) return;
                if(s.Local==null) s.Wait=rows[0];
                // A user already on the waiting card needs a full button
                // rebuild, including if they dismiss the invitation with 5.
                int next=song==null ? 0 : song.MusicData.GetID();
                s.Moved=PrepareCursor(p,s.Song,next);
                rows[0]=local ?? s.Wait;
                s.Local=local;
                s.Tag=local==null ? 0 : tag;
                s.Song=next;
                if(local==null) s.Wait=null;
                s.Refresh=true;
                __result=true; // native PartyExec rehydrates both genre models
                MelonLogger.Msg("[Mainithm] Recruit folder 198, music "+s.Song);
            }
            catch(Exception e)
            {
                s.Rejected=tag;
                MelonLogger.Warning("[Mainithm] Recruit folder: "+e.GetBaseException().Message);
            }
        }

        internal static void Refresh(MusicSelectProcess p)
        {
            State s;
            if(!states.TryGetValue(p,out s) || !s.Refresh || !Browsing(p)) return;
            bool moved=s.Moved;
            s.Moved=s.Refresh=false;
            try
            {
                bool genre=p.IsGenreSeq(-1);
                if(!Active(p) && genre && p.CurrentCategorySelect==p.CombineMusicDataList.Count-1)
                {
                    p.CurrentCategorySelect=Math.Max(0,p.CurrentCategorySelect-1);
                    p.CurrentMusicSelect=0;
                }
                if(moved && !genre) { ShowMusic(p); return; }
                for(int i=0;i<p.MonitorArray.Length;i++)
                {
                    if(!p.IsEntry(i)) continue;
                    var monitor=p.MonitorArray[i];
                    if(genre) monitor.OnStartGenreSelect();
                    else monitor.SetDeployList(false,false);
                }
            }
            catch(Exception e) { MelonLogger.Warning("[Mainithm] Refresh genre: "+e.GetBaseException().Message); }
        }

        static void ShowMusic(MusicSelectProcess p)
        {
            // Follow GenreSelectSequence.Update's native transition and lock.
            // No extra button down or auto-confirm of the difficulty.
            p.ClampMusicIndex();
            for(int i=0;i<p.MonitorArray.Length;i++)
            {
                p.MonitorArray[i].OnStartMusicSelect();
                p.MonitorArray[i].SetScrollGenreCard(false);
                p.SetInputLockInfo(i,750f);
            }
            Next.Invoke(p,new object[]{(MusicSelectProcess.SubSequence)0});
            p.ChangeBGM();
        }
        // Category IDs in non-genre sorts can coincide with recommendations.
        // The game marks its permanent folders via isExtra in ExtraMusic and
        // regular rows in OnSortChange. Only UTAGE uses its own special folder.
        static bool Ordinary(MusicSelectProcess p,int category,int song)
        {
            var genres=p.GenreSelectDataList;
            if(genres==null || genres.Length==0 || genres[0]==null || category<0 || category>=genres[0].Count)
                return false;
            var entry=genres[0][category];
            if(entry==null || entry.isTournament)return false;
            if(song>=20000)return entry.categoryID==107;
            if(entry.isExtra)return false;
            // A genre-sorted tab has explicit MusicGenre IDs. Also reject
            // recommendations supplied by mods that forgot to mark isExtra.
            return p.CategorySortSetting!=DB.SortTabID.Genre ||
                (entry.categoryID>=101 && entry.categoryID<=106) || entry.categoryID==199;
        }

        // Always resolve the real chart ID. A single-chart row can have the
        // same music in both slots. Keep the native STD/DX switch consistent.
        internal static bool PhoneTarget(MusicSelectProcess p,int song,out int category,out int index,out int kind)
        {
            return Locate(p,song,(int)MusicDifficultyID.Master,out category,out index,out kind);
        }
        static bool Locate(MusicSelectProcess p,int song,int difficulty,out int category,out int index,out int kind)
        {
            category=index=kind=-1;
            if(song<=0)return false;
            int preferred=song>=10000 && song<20000?1:0,best=-1;
            var folders=p.CombineMusicDataList;
            for(int i=0;i<folders.Count;i++){
                if(!Ordinary(p,i,song))continue;
                var folder=folders[i];
                for(int j=0;j<folder.Count;j++){
                    var row=folder[j];
                    if(row==null || row.isRandomScore || row.isWaitConnectScore || row.isCircleTaskScore)continue;
                    for(int k=0;k<row.musicSelectData.Count && k<2;k++){
                        var e=row.musicSelectData[k];
                        if(e==null || e.MusicData==null || !e.isEnableMusic || e.MusicData.GetID()!=song)continue;
                        int rank=(k==preferred?1:0)+(!p.IsLevelCategory || e.Difficulty==difficulty?2:0);
                        if(rank<=best)continue;
                        category=i; index=j; kind=k; best=rank;
                        if(rank==3)return true;
                    }
                }
            }
            return best>=0;
        }
        static int PlayableTier(bool[] playable,int current)
        {
            if(playable==null)return -1;
            foreach(int i in new[]{(int)MusicDifficultyID.Master,current,2,1,0,4})
                if((uint)i<5 && i<playable.Length && playable[i])return i;
            return -1;
        }
        internal static bool PhoneFocus(MusicSelectProcess p,int song)
        {
            if(!Browsing(p) || Next==null || p.RecruitData!=null || p.IsConnectingMusic || Active(p))return false;
            int oldCategory=p.CurrentCategorySelect, oldMusic=p.CurrentMusicSelect;
            var oldKind=p.ScoreType;
            var oldDifficulty=(MusicDifficultyID[])p.CurrentDifficulty.Clone();
            bool success=false;
            try {
                int category,index,kind;
                if(!PhoneTarget(p,song,out category,out index,out kind))return false;
                p.ScoreType=(MAI2System.ConstParameter.ScoreKind)kind;
                p.CurrentCategorySelect=category;
                p.CurrentMusicSelect=index;
                if(song<20000){
                    // This native check includes unlocks, installed score files
                    // and final-track restrictions. Never unlock a chart here.
                    var playable=p.IsPlayableMusic(song);
                    int tier=PlayableTier(playable,(int)oldDifficulty[p.IsEntry(0)?0:1]);
                    if(tier<0)return false;
                    if(p.IsLevelCategory){
                        if(!Locate(p,song,tier,out category,out index,out kind) ||
                           p.CombineMusicDataList[category][index].musicSelectData[kind].Difficulty!=tier)return false;
                        p.ScoreType=(MAI2System.ConstParameter.ScoreKind)kind;
                        p.CurrentCategorySelect=category;
                        p.CurrentMusicSelect=index;
                    }
                    for(int i=0;i<oldDifficulty.Length;i++)
                        if(p.IsEntry(i))p.CurrentDifficulty[i]=(MusicDifficultyID)tier;
                }
                var e=p.GetMusic(0);
                if(e==null || !e.isEnableMusic || e.MusicData==null || e.MusicData.GetID()!=song || !p.CanPlayMusic())return false;
                ShowMusic(p);
                success=true;
                return true;
            } catch(Exception ex) {
                MelonLogger.Warning("[Mainithm] Phone focus: "+ex.GetBaseException().Message);
                return false;
            } finally {
                if(!success){
                    p.ScoreType=oldKind;
                    p.CurrentCategorySelect=oldCategory;
                    p.CurrentMusicSelect=oldMusic;
                    oldDifficulty.CopyTo(p.CurrentDifficulty,0);
                }
            }
        }

        // One alignment per manual host room. An already selected target is
        // left untouched, including the player's difficulty preference.
        internal static bool ManualFocus(MusicSelectProcess p,Bridge pipe,int room)
        {
            if(room<=0 || pipe==null || pipe[Bridge.ManualRoom]!=room || pipe[Bridge.Room]!=room ||
               !pipe.Live || pipe[Bridge.Owner]!=1 || pipe[Bridge.Go]==room ||
               (pipe[Bridge.Stage]!=2 && pipe[Bridge.Stage]!=3))return false;
            int a=pipe[Bridge.Mai1], b=pipe[Bridge.Mai2];
            var current=p.GetMusic(0);
            if(current!=null && current.MusicData!=null && current.isEnableMusic){
                int id=current.MusicData.GetID();
                if(id>0 && (id==a || id==b) && Ordinary(p,p.CurrentCategorySelect,id))return false;
            }
            if((int)p.ScoreType==1 && b>=10000){int other=a;a=b;b=other;}
            return (a>0 && PhoneFocus(p,a)) ||
                (b>0 && b!=a && pipe[Bridge.ManualRoom]==room && pipe[Bridge.Room]==room && PhoneFocus(p,b));
        }
        static bool ResolveTarget(MusicSelectProcess p,int song,out int category,out int index)
        {
            if(!Active(p)) return Find(p,song,song,out category,out index)!=null;
            category=p.CombineMusicDataList.Count-1;
            index=0;
            State state;
            return states.TryGetValue(p,out state) && state.Song==song;
        }
        internal static bool Focus(MusicSelectProcess p,int room,int song)
        {
            int live,id;
            if(!TryGet(p,out live,out id) || live!=room || song!=id || Next==null) return false;
            int oldCategory=p.CurrentCategorySelect, oldMusic=p.CurrentMusicSelect;
            try
            {
                int category,index;
                if(!ResolveTarget(p,song,out category,out index)) return false;
                p.CurrentCategorySelect=category;
                p.CurrentMusicSelect=index;
                var e=p.GetMusic(0);
                if(e!=null && e.MusicData!=null && e.MusicData.GetID()==song && p.CanPlayMusic())
                {
                    ShowMusic(p);
                    return true;
                }
            }
            catch(Exception ex) { MelonLogger.Warning("[Mainithm] Invite focus: "+ex.GetBaseException().Message); }
            p.CurrentCategorySelect=oldCategory;
            p.CurrentMusicSelect=oldMusic;
            return false;
        }
    }
    [HarmonyPatch(typeof(MusicSelectProcess),"PartyExec")]
    internal static class RecruitRefresh
    {
        static void Postfix(MusicSelectProcess __instance) { RecruitFolder.Refresh(__instance); }
    }
    [HarmonyPatch(typeof(MusicSelectProcess),"IsConnectionFolder")]
    internal static class LocalDifficulty
    {
        static void Postfix(MusicSelectProcess __instance, ref bool __result)
        {
            if(__result && RecruitFolder.Active(__instance)) __result=false;
        }
    }
}

