using System;
using System.Reflection;
using System.Globalization;
using System.Text;
using HarmonyLib;
using Manager;
using MelonLoader;
using Monitor;
using Process;
using Process.SubSequence;
using UnityEngine;
using Button = Manager.InputManager.ButtonSetting;
using Touch = Manager.InputManager.TouchPanelArea;

namespace Mainithm.Maimai
{
    // Only intercept the two browsing sequences. PartyExec, the cabinet timer,
    // native message animations and the separate ready dialog keep running.
    internal static class Invite
    {
        static readonly FieldInfo Processing=AccessTools.Field(typeof(SequenceBase),"ProcessProcessing");
        static readonly FieldInfo Container=AccessTools.Field(typeof(MusicSelectProcess),"container");
        static readonly FieldInfo Info=AccessTools.Field(typeof(MusicSelectMonitor),"_infoButtonController");
        static readonly Button[] Underlying={Button.Button03,Button.Button04,Button.Button05,Button.Button06};
        internal const string Marker="Mainithm/Invite/";
        static int handled,manualHandled;
        static Dialog active;

        sealed class Screen
        {
            internal int Player;
            internal MusicSelectMonitor Monitor;
            internal ButtonSelectController Controls;
            internal string Token;
            internal CommonWindow Window;
            internal bool Lost;
            readonly bool[] restore=new bool[Underlying.Length];

            internal void Show(ProcessManager manager,string text,Sprite jacket,string title)
            {
                for(int i=0;i<Underlying.Length;i++)
                {
                    restore[i]=Monitor.GetVisibleButton(Underlying[i]);
                    if(restore[i]) Monitor.SetVisibleButton(false,Underlying[i]);
                }
                Controls.ChangeButtonImage(Button.Button04,(int)ButtonControllerBase.FlatButtonType.Ok);
                Controls.ChangeButtonImage(Button.Button05,(int)ButtonControllerBase.FlatButtonType.Back);
                Monitor.SetConnectCancelWarning();
                // The process queue copies these fields into a new WindowParam.
                // imageName is unused when insertImage=false. Use its reference
                // to recognize our exact panel even if another notice replaces it.
                var param=new WindowParam {
                    changePosition=true,positionID=DB.WindowPositionID.Middle,
                    changeSize=true,sizeID=jacket?DB.WindowSizeID.LargeVertical:DB.WindowSizeID.Large,
                    replaceTitle=true,title=title,
                    replaceText=true,text=text,
                    insertImage=false,imageName=Token,directSprite=jacket!=null,sprite=jacket
                };
                manager.EnqueueMessage(Player,DB.WindowMessageID.MusicSelectWaitToHost,DB.WindowPositionID.Middle,param);
            }

            internal void Hide()
            {
                // Close ignores panels that are still animating in. ForcedClose
                // on the owned instance handles host withdrawal in that frame.
                if(Window && Window.IsOpening) Window.ForcedClose();
                if(!Monitor) return;
                Monitor.CloseConnectCancelWarning();
                if(Controls)
                {
                    Controls.ChangeButtonImage(Button.Button04,(int)ButtonControllerBase.FlatButtonType.Yes);
                    Controls.ChangeButtonImage(Button.Button05,(int)ButtonControllerBase.FlatButtonType.No);
                }
                for(int i=0;i<Underlying.Length;i++)
                    if(restore[i]) Monitor.SetVisibleButton(true,Underlying[i]);
            }
        }

        sealed class Dialog
        {
            internal MusicSelectProcess Owner;
            internal ProcessManager Manager;
            internal int Room,Song,Since,PhoneSeq,PhonePlayer;
            internal bool Ticked,Released;
            internal Sprite Jacket;
            internal readonly Screen[] Screens=new Screen[2];
        }

        // The shared message system can coalesce or replace messages. Track
        // delivery instead of guessing which middle window is on screen.
        [HarmonyPatch(typeof(CommonWindow),"Prepare")]
        static class Delivered
        {
            static void Postfix(CommonWindow __instance,WindowParam __4)
            {
                string token=__4==null ? null : __4.imageName;
                if(active!=null)
                    foreach(var s in active.Screens)
                    {
                        if(s==null) continue;
                        if(ReferenceEquals(s.Token,token)) { s.Window=__instance; return; }
                        if(ReferenceEquals(s.Window,__instance)) { s.Window=null; s.Lost=true; }
                    }
                if(token!=null && token.StartsWith(Marker,StringComparison.Ordinal))
                    __instance.Interrupt(); // the invitation expired while queued
            }
        }

        // Keep rich-text delimiters in song names literal. Accommodate long
        // titles without exceeding the native vertical panel's text width.
        static string Caption(string value,int maxLines)
        {
            var text=new StringBuilder();
            var chars=StringInfo.GetTextElementEnumerator((value??"").Trim());
            int width=0;
            while(chars.MoveNext())
            {
                string c=chars.GetTextElement();
                int units=c[0]<128 ? 1 : 2;
                if(width+units>34)
                {
                    if(--maxLines==0) { text.Append('…'); break; }
                    text.Append('\n'); width=0;
                }
                text.Append(c=="<" ? "＜" : c==">" ? "＞" : char.IsControl(c[0]) ? " " : c);
                width+=units;
            }
            return text.ToString();
        }

        static Sprite Jacket(AssetManager assets,int id)
        {
            try
            {
                var texture=assets.GetJacketTexture2D(id);
                if(texture && texture.width>0 && texture.height>0)
                {
                    // CommonWindow calls SetNativeSize; match a 320-unit
                    // jacket for standard as well as high-resolution packs.
                    return Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),
                        new Vector2(.5f,.5f),100f*Math.Max(texture.width,texture.height)/320f,0,SpriteMeshType.FullRect);
                }
            }
            catch(Exception e) { MelonLogger.Warning("[Mainithm] Invite jacket: "+e.Message); }
            return null;
        }

        static bool CanPresent(MusicSelectProcess p,out int players,out ProcessDataContainer container)
        {
            players=0;
            container=(ProcessDataContainer)Container.GetValue(p);
            if(p.SharedIsInputLock || p.SharedSlideScrollCount>0) return false;
            var manager=container.processManager;
            if(manager==null)return false;
            for(int i=0;i<2;i++)
            {
                if(!p.IsEntry(i)) continue;
                var m=p.MonitorArray[i];
                if(!m || !m.IsButtonActive() || m.IsOpenMissionWindow() || p.IsInputLocking(i) ||
                   !(p.IsMusicSeq(i) || p.IsGenreSeq(i)) || manager.IsOpeningWarningWindow(i) ||
                   manager.IsOpening(i,DB.WindowPositionID.Upper) || manager.IsOpening(i,DB.WindowPositionID.Middle) ||
                   manager.IsOpening(i,DB.WindowPositionID.Lower)) return false;
                players|=1<<i;
            }
            return players!=0;
        }
        static string Heading(int phone,bool manual)
        {
            return phone==2?"手机选曲确认":phone==1?"排队曲目":manual?"手动招募":"中二发来联机邀请";
        }

        // Only the invitation owns these details. Never change AquaMai's
        // global settings or share either player's personal records.
        static string InvitationText(string title,string artist,string chart,string result,int flags)
        {
            bool showScore=(flags&2)==0 && !String.IsNullOrEmpty(result);
            // Reserve one line for the prompt on the native jacket panel.
            var text=Caption(title,showScore && (flags&1)==0?1:2);
            if((flags&1)==0){
                string line=String.IsNullOrEmpty(chart)?artist:chart+"  "+artist;
                if(!String.IsNullOrWhiteSpace(line))text+="\n"+Caption(line,1);
            }
            if(showScore)text+="\n"+Caption(result,1);
            return text+"\n是否前往此曲？";
        }
        static string PersonalBest(MusicSelectProcess process,int player,int id)
        {
            try {
                var score=process.GetUserScore(player,(int)MusicDifficultyID.Master,id);
                if(score==null || (score.playcount==0 && score.achivement==0))return "MASTER  暂无成绩";
                return "MASTER  "+(score.achivement/10000m).ToString("0.0000",CultureInfo.InvariantCulture)+"%";
            } catch(Exception) {
                // A guest or a newly entered player may not have a score map.
                return "";
            }
        }
        static bool Open(MusicSelectProcess p,int room,int song,int phoneSeq=0,int phonePlayer=0)
        {
            int players;
            ProcessDataContainer container;
            if(!CanPresent(p,out players,out container))return false;
            var manager=container.processManager;
            var data=p.GetMusicNotes(song);
            if(data==null || data.name==null) return false;
            var pipe=TrackGate.Pipe;
            int flags=phoneSeq>0?0:pipe[Bridge.DetailFlags]&3;
            string title=Heading(phoneSeq>0?pipe[Bridge.PhoneAsk]:0,room>0 && pipe[Bridge.ManualRoom]==room);
            string artist=data.artistName==null?"":data.artistName.str;
            string chart=song<10000?"STD":"DX";
            if(phoneSeq==0 && (flags&1)==0 && data.notesData!=null && data.notesData.Count>3){
                var notes=data.notesData[(int)MusicDifficultyID.Master];
                if(notes!=null && notes.isEnable)chart+="  MAS "+notes.level+"."+notes.levelDecimal;
            }
            active=new Dialog {Owner=p,Manager=manager,Room=room,Song=song,Ticked=true,
                PhoneSeq=phoneSeq,PhonePlayer=phonePlayer,
                Jacket=(flags&1)==0?Jacket(container.assetManager,song):null,Since=Bridge.GetTickCount()};
            DetailGuard.PhoneDialog=phoneSeq>0;
            for(int i=0;i<2;i++)
            {
                if((players&(1<<i))==0 || (phoneSeq>0 && i!=phonePlayer)) continue;
                var m=p.MonitorArray[i];
                var screen=new Screen { Player=i, Monitor=m, Token=Marker+(phoneSeq>0?"Q"+phoneSeq:room.ToString())+"/"+i,
                    Controls=(ButtonSelectController)Info.GetValue(m) };
                active.Screens[i]=screen;
                DetailGuard.Set(i,DetailGuard.Invite,true);
                string text;
                if(phoneSeq>0){
                    text=Caption(data.name.str,2);
                    if(!String.IsNullOrEmpty(artist))text+="\n"+Caption(artist,1);
                    text+="\n要玩这首曲目吗？";
                }else text=InvitationText(data.name.str,artist,chart,
                    (flags&2)==0?PersonalBest(p,i,song):"",flags);
                screen.Show(manager,text,active.Jacket,title);
            }
            MelonLogger.Msg((phoneSeq>0?"[Mainithm] Queue prompt: ":"[Mainithm] CHUNITHM invite open: ")+song);
            return true;
        }

        internal static void CloseAll()
        {
            var dialog=active;
            active=null;
            if(dialog==null) return;
            DetailGuard.PhoneDialog=false;
            if(dialog.PhoneSeq>0) PhoneSession.Ack(dialog.PhoneSeq,4);
            for(int i=0;i<dialog.Screens.Length;i++) if(dialog.Screens[i]!=null) DetailGuard.Set(i,DetailGuard.Invite,false);
            foreach(var s in dialog.Screens)
            {
                if(s==null) continue;
                try { s.Hide(); }
                catch(Exception e) { MelonLogger.Warning("[Mainithm] Invite cleanup: "+e.Message); }
            }
            // Only the wrapper belongs to us. The texture is asset-manager owned.
            if(dialog.Jacket) UnityEngine.Object.Destroy(dialog.Jacket,.4f);
        }

        static int PendingRoom(bool live,int owner,int stage,int room)
        {
            return live && owner==0 && stage==2 && room>0 ? room : 0;
        }

        enum Response { Wait, Arm, Withdraw, Accept, Back }
        static Response Read(bool visible,bool interrupted,bool released,bool held,bool yes,bool back,uint age)
        {
            if(interrupted || (!visible && age>=800)) return Response.Withdraw;
            if(!visible) return Response.Wait;
            if(!released) return held || yes || back ? Response.Wait : Response.Arm;
            if(age<160) return Response.Wait;
            return back ? Response.Back : yes ? Response.Accept : Response.Wait;
        }

        static void Tick(Dialog dialog)
        {
            dialog.Ticked=true;
            uint age=(uint)(Bridge.GetTickCount()-dialog.Since);
            bool held=false, visible=true, interrupted=false;
            int yes=-1,back=-1;
            foreach(var s in dialog.Screens)
            {
                if(s==null) continue;
                int i=s.Player;
                interrupted|=s.Lost || !s.Monitor || s.Monitor.IsOpenMissionWindow() || dialog.Manager.IsOpeningWarningWindow(i) ||
                    (s.Window && !s.Window.IsOpening);
                if(!s.Window) visible=false;
                held|=InputManager.GetButtonPush(i,Button.Button04) || InputManager.GetButtonPush(i,Button.Button05) ||
                    InputManager.GetTouchPanelAreaPush(i,Touch.A4) || InputManager.GetTouchPanelAreaPush(i,Touch.A5);
                if(InputManager.GetButtonDown(i,Button.Button04) || InputManager.GetTouchPanelAreaDown(i,Touch.A4)) yes=i;
                if(InputManager.GetButtonDown(i,Button.Button05) || InputManager.GetTouchPanelAreaDown(i,Touch.A5)) back=i;
            }
            // A newer notice can win the native queue. Never leave the
            // selector waiting for input on an invisible dialog.
            var action=Read(visible,interrupted,dialog.Released,held,yes>=0,back>=0,age);
            if(action==Response.Withdraw) { CloseAll(); return; }
            if(action==Response.Arm) { dialog.Released=true; return; }
            if(action==Response.Wait) return;
            int player=action==Response.Back ? back : yes;
            // Pressed also plays the SE from the game's FlatButtonParam.
            dialog.Screens[player].Controls.Pressed(action==Response.Back?Button.Button05:Button.Button04);
            if(dialog.PhoneSeq>0){
                int seq=dialog.PhoneSeq;
                dialog.PhoneSeq=0;
                CloseAll();
                int result=4;
                try {
                    if(PhoneSession.Current(TrackGate.Pipe,seq,dialog.Song,dialog.PhonePlayer))
                        result=action==Response.Back ? 2 : RecruitFolder.PhoneFocus(dialog.Owner,dialog.Song) ? 1 : 3;
                } finally {PhoneSession.Ack(seq,result);}
                return;
            }
            CloseAll();
            // Back only declines this popup. Keep the host's room available
            // for a later manual join. Accept does not send a premature Ready.
            bool focused=action==Response.Accept && RecruitFolder.Focus(dialog.Owner,dialog.Room,dialog.Song);
            MelonLogger.Msg("[Mainithm] CHUNITHM invite "+(back>=0?"dismissed":focused?"selected":"no longer available"));
        }

        // The cabinet alone owns the cursor. Remote instructions are valid
        // only while this credit is in a normal, interactive selection sequence.
        static bool PhoneInput(SequenceBase sequence,Bridge pipe)
        {
            if(!PhoneSession.CanBrowse(pipe)){PhoneSession.Browsing(false);return false;}
            var p=(MusicSelectProcess)Processing.GetValue(sequence);
            int players;
            ProcessDataContainer container;
            if(!RecruitFolder.Browsing(p) || p.RecruitData!=null || p.IsConnectingMusic ||
               RecruitFolder.Active(p) || !CanPresent(p,out players,out container)){
                PhoneSession.Browsing(false);
                return false;
            }
            PhoneSession.Browsing(true);
            int seq=PhoneSession.Pending(pipe);
            if(seq==0)return false;
            int song=pipe[Bridge.PhoneId],owner=pipe[Bridge.PhonePlayer],ask=pipe[Bridge.PhoneAsk];
            if(!PhoneSession.Current(pipe,seq,song,owner) || (players&(1<<owner))==0 ||
               (uint)ask>2){PhoneSession.Ack(seq,4);return false;}
            int category,index,kind;
            if(!RecruitFolder.PhoneTarget(p,song,out category,out index,out kind)){
                PhoneSession.Ack(seq,3);return false;
            }
            if(!PhoneSession.Current(pipe,seq,song,owner))return false;
            if(ask!=0){
                if(!Open(p,0,song,seq,owner)){PhoneSession.Ack(seq,3);return false;}
            } else {
                bool moved=RecruitFolder.PhoneFocus(p,song);
                PhoneSession.Ack(seq,moved?1:3);
                if(!moved)return false;
            }
            PhoneSession.Browsing(false);
            return true;
        }

        static bool ManualPending(bool live,int owner,int stage,int room,int manual,int go,int seen)
        {
            return live && owner==1 && room>0 && room==manual && room!=seen &&
                   (stage==2 || stage==3) && go!=room;
        }
        static bool ManualInput(SequenceBase sequence,Bridge pipe)
        {
            int room=pipe==null?0:pipe[Bridge.ManualRoom];
            if(room<=0){manualHandled=0;return false;}
            if(!ManualPending(pipe.Live,pipe[Bridge.Owner],pipe[Bridge.Stage],pipe[Bridge.Room],room,
                              pipe[Bridge.Go],manualHandled) ||
               GameManager.IsCourseMode || GameManager.IsFreedomMode || GameManager.IsKaleidxScopeMode)return false;
            var p=(MusicSelectProcess)Processing.GetValue(sequence);
            int players;
            ProcessDataContainer container;
            if(!RecruitFolder.Browsing(p) || p.IsConnectingMusic || p.RecruitData!=null ||
               RecruitFolder.Active(p) || !CanPresent(p,out players,out container))return false;
            // Do not fight the player if they scroll away after this move.
            manualHandled=room;
            return RecruitFolder.ManualFocus(p,pipe,room);
        }

        static bool Before(SequenceBase sequence,ref bool result)
        {
            int room=0;
            bool consumed=active!=null;
            try
            {
                var pipe=TrackGate.Pipe;
                if(pipe!=null)
                    room=PendingRoom(pipe.Live,pipe[Bridge.Owner],pipe[Bridge.Stage],pipe[Bridge.Room]);
                if(active!=null && active.PhoneSeq>0){
                    var p=(MusicSelectProcess)Processing.GetValue(sequence);
                    if(p!=active.Owner || room>0 || !RecruitFolder.Browsing(p) || p.RecruitData!=null ||
                       p.IsConnectingMusic || !PhoneSession.Current(pipe,active.PhoneSeq,active.Song,active.PhonePlayer))
                        CloseAll();
                    else Tick(active);
                }
                else if(active!=null && active.Room!=room) CloseAll();
                else if(active==null && room==0) consumed=ManualInput(sequence,pipe) || PhoneInput(sequence,pipe);
                else if(active!=null || (room>0 && room!=handled))
                {
                    var p=(MusicSelectProcess)Processing.GetValue(sequence);
                    int tag,song;
                    if(!RecruitFolder.TryGet(p,out tag,out song) || tag!=room)
                        CloseAll();
                    else if(active==null)
                    {
                        if(Open(p,room,song)) { handled=room; consumed=true; }
                    }
                    else if(p!=active.Owner || song!=active.Song) CloseAll();
                    else Tick(active);
                }
            }
            catch(Exception e)
            {
                handled=room;
                if(room==0) PhoneSession.Ack(PhoneSession.Pending(TrackGate.Pipe),4);
                consumed|=active!=null;
                CloseAll();
                MelonLogger.Warning("[Mainithm] Invite: "+e.GetBaseException().Message);
            }
            // A true Update result stops the player loop, so neither side's
            // native selector can reuse the same press after dismiss/focus.
            if(consumed) result=true;
            return !consumed;
        }

        [HarmonyPatch(typeof(MusicSelectSequence),"Update")]
        static class InMusic
        {
            static bool Prefix(MusicSelectSequence __instance,ref bool __result) { return Before(__instance,ref __result); }
        }
        [HarmonyPatch(typeof(GenreSelectSequence),"Update")]
        static class InGenre
        {
            static bool Prefix(GenreSelectSequence __instance,ref bool __result) { return Before(__instance,ref __result); }
        }
        [HarmonyPatch(typeof(MusicSelectProcess),"OnUpdate")]
        static class Transition
        {
            static void Postfix(MusicSelectProcess __instance)
            {
                PhoneSession.SelectionUpdate();
                if(active==null || active.Owner!=__instance) return;
                if(!active.Ticked) CloseAll();
                else active.Ticked=false;
            }
        }
        [HarmonyPatch(typeof(MusicSelectProcess),"OnRelease")]
        static class End
        {
            static void Prefix(MusicSelectProcess __instance)
            {
                PhoneSession.EndSelection();
                PhoneSession.Browsing(false);
                if(active!=null && active.Owner==__instance) CloseAll();
            }
        }
    }
}
