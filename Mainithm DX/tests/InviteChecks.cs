using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;

internal static partial class CheckIL
{
    static void CheckWindowFonts(Assembly app,Assembly mod,Type window)
    {
        var policy=AccessTools.Method(mod.GetType("Mainithm.Maimai.TrackPolicy",true),"Slot");
        Func<int,int> slotFor=id=>(int)policy.Invoke(null,new object[]{id});
        if(slotFor(736)!=8 || slotFor(12056)!=8 || slotFor(852)!=1 || slotFor(11823)!=1 ||
           slotFor(366)!=1 || slotFor(10366)!=1 || slotFor(999999)!=4)
            throw new Exception("Pre-selection compatibility");
        var mask=AccessTools.Method(mod.GetType("Mainithm.Maimai.DetailGuard",true),"Mask");
        Func<int,int,bool,int> set=(a,b,c)=>(int)mask.Invoke(null,new object[]{a,b,c});
        if(set(0,1,true)!=1 || set(1,2,true)!=3 || set(3,1,false)!=2 || set(2,2,false)!=0)
            throw new Exception("detail visibility lifetime");
        Console.WriteLine("PASS pre-selection status, A102/A112, missing vs cut, detail window ownership");
        var fonts=mod.GetType("Mainithm.Maimai.WindowFonts",true);
        var owned=AccessTools.Method(fonts,"Owned");
        Func<string,bool> marked=s=>(bool)owned.Invoke(null,new object[]{s});
        if(!marked("Mainithm/Invite/1024/1") || !marked("Mainithm/Ready") ||
            marked("other/Ready") || marked("Mainithm/Ready2") || marked(null))
            throw new Exception("Native TMP fallback not scoped to Mainithm windows");
        var prepare=AccessTools.Method(window,"CommonPrepare");
        if(prepare.GetParameters()[2].ParameterType!=app.GetType("Process.WindowParam") ||
           AccessTools.Method(window,"Refresh")==null || AccessTools.Method(window,"Interrupt")==null)
            throw new Exception("Native TMP binding lifecycle changed");
        var label=AccessTools.Field(window,"_messageText").FieldType;
        if(label.FullName!="TMPro.TextMeshProUGUI" || AccessTools.Field(window,"_titleText").FieldType!=label)
            throw new Exception("Unexpected CommonWindow text component");
        var font=label.Assembly.GetType("TMPro.TMP_FontAsset",true);
        foreach(string member in new[]{"m_Version","m_FaceInfo","m_AtlasWidth","m_AtlasHeight","m_AtlasPadding","m_AtlasRenderMode"})
            if(AccessTools.Field(font,member)==null) throw new Exception("TMP field missing: "+member);
        var core=AccessTools.Field(font,"m_FaceInfo").FieldType.Assembly;
        var engine=core.GetType("UnityEngine.TextCore.LowLevel.FontEngine",true);
        var add=AccessTools.Method(engine,"TryAddGlyphToTexture");
        var signature=fonts.GetNestedType("PackGlyph",BindingFlags.NonPublic).GetMethod("Invoke");
        if(!add.IsStatic || add.ReturnType!=signature.ReturnType ||
           !add.GetParameters().Select(p=>p.ParameterType).SequenceEqual(signature.GetParameters().Select(p=>p.ParameterType)))
            throw new Exception("Unexpected TextCore SDF packer signature");
        var source=AccessTools.Method(engine,"LoadFontFace",new[]{typeof(byte[]),typeof(int)});
        if(!PatchProcessor.GetOriginalInstructions(AccessTools.Method(fonts.GetNestedType("Face",BindingFlags.NonPublic),"Load")).Any(op=>op.Calls(source)))
            throw new Exception("Missing memory-only TextCore font loader");
        foreach(string name in new[]{"Mainithm.MaiMaru.SC.ttf","Mainithm.MaiRodin.SC.ttf"})
            using(var bytes=mod.GetManifestResourceStream(name))
                if(bytes==null || bytes.Length<1024 || bytes.ReadByte()!=0 || bytes.ReadByte()!=1)
                    throw new Exception("Missing embedded SC TrueType data for "+name);
        Console.WriteLine("PASS native TMP label scope, SDF glyph packer, restoration hooks and embedded TTF");
    }
    static void CheckInvite(Assembly app,Assembly mod)
    {
        var invite=mod.GetType("Mainithm.Maimai.Invite",true);
        var screen=invite.GetNestedType("Screen",BindingFlags.NonPublic);
        var monitor=app.GetType("Monitor.MusicSelectMonitor",true);
        var window=app.GetType("CommonWindow",true);
        var prepare=AccessTools.Method(window,"Prepare");
        CheckWindowFonts(app,mod,window);
        var show=PatchProcessor.GetOriginalInstructions(AccessTools.Method(screen,"Show"));
        var hide=PatchProcessor.GetOriginalInstructions(AccessTools.Method(screen,"Hide"));
        var tick=PatchProcessor.GetOriginalInstructions(AccessTools.Method(invite,"Tick"));
        if(prepare.GetParameters()[4].ParameterType!=app.GetType("Process.WindowParam") ||
            !show.Any(x=>x.Calls(AccessTools.Method(monitor,"SetConnectCancelWarning"))) ||
            !hide.Any(x=>x.Calls(AccessTools.Method(monitor,"CloseConnectCancelWarning"))) ||
            !hide.Any(x=>x.Calls(AccessTools.Method(window,"ForcedClose"))) ||
            !show.Any(x=>x.StoresField(AccessTools.Field(app.GetType("Process.WindowParam"),"directSprite"))))
            throw new Exception("Invite notification needs native image, controls, blur and per-window close");
        var focus=AccessTools.Method(mod.GetType("Mainithm.Maimai.RecruitFolder"),"Focus");
        int close=tick.FindIndex(x=>x.Calls(AccessTools.Method(invite,"CloseAll")));
        if(close<0 || tick.FindIndex(x=>x.Calls(focus))<=close ||
           tick.Any(x=>x.Calls(AccessTools.Method(mod.GetType("Mainithm.Bridge"),"RequestAction"))))
            throw new Exception("Invite focus must not send a premature Ready or cancel the host room");
        foreach(var sequence in new[]{"MusicSelectSequence","GenreSelectSequence"})
            if(AccessTools.Method(app.GetType("Process.SubSequence."+sequence),"Update").ReturnType!=typeof(bool))
                throw new Exception("Cannot consume selection frame: "+sequence);

        var pending=AccessTools.Method(invite,"PendingRoom");
        foreach(bool live in new[]{true,false})
            for(int owner=0;owner<2;owner++)
                for(int stage=0;stage<=5;stage++)
                {
                    int current=(int)pending.Invoke(null,new object[]{live,owner,stage,17});
                    if(current!=(live && owner==0 && stage==2?17:0)) throw new Exception("Invite collided with Ready, host or offline state");
                }
        var read=AccessTools.Method(invite,"Read");
        Func<bool,bool,bool,bool,bool,bool,uint,string> response=(visible,replaced,armed,held,four,five,ms)=>
            read.Invoke(null,new object[]{visible,replaced,armed,held,four,five,ms}).ToString();
        if(response(true,false,false,true,true,false,300)!="Wait" ||
           response(true,false,false,false,false,false,90)!="Arm" ||
           response(true,false,true,true,true,false,90)!="Wait" ||
           response(true,false,true,true,true,false,300)!="Accept" ||
           response(true,false,true,true,false,true,300)!="Back" ||
           response(true,false,true,true,true,true,300)!="Back" ||
           response(false,false,true,true,true,false,300)!="Wait" ||
           response(false,false,true,false,false,false,801)!="Withdraw" ||
           response(true,true,true,true,true,false,300)!="Withdraw")
            throw new Exception("Invite action leaked, lost or consumed behind a native notice");
        var caption=AccessTools.Method(invite,"Caption");
        string longSong=(string)caption.Invoke(null,new object[]{"<a>"+new string('楽',80),2});
        if(longSong.Contains("<") || longSong.Split('\n').Length!=2 || !longSong.EndsWith("…"))
            throw new Exception("Invite title overflow or TMP markup");
        var heading=AccessTools.Method(invite,"Heading");
        Func<int,bool,string> title=(kind,manual)=>(string)heading.Invoke(null,new object[]{kind,manual});
        if(title(0,true)!="手动招募" || title(0,false)!="中二发来联机邀请" ||
           title(1,true)!="排队曲目" || title(2,true)!="手机选曲确认")
            throw new Exception("Manual heading affected regular queue or phone prompt");
        var text=AccessTools.Method(invite,"InvitationText");
        for(int flags=0;flags<=3;flags++){
            string message=(string)text.Invoke(null,new object[]{"TITLE"+new string('曲',40),"ARTIST","DX  MAS 14.3","100.5000%",flags});
            if(!message.Contains("TITLE") || !message.Contains("是否前往") || message.Split('\n').Length>4 ||
               message.Contains("ARTIST")!=((flags&1)==0) || message.Contains("MAS")!=((flags&1)==0) ||
               message.Contains("100.5000%")!=((flags&2)==0))
                throw new Exception("Independent invite details "+flags);
        }
        var manualPending=AccessTools.Method(invite,"ManualPending");
        foreach(int owner in new[]{0,1})
        foreach(int stage in Enumerable.Range(0,6))
        foreach(int tag in new[]{0,17,19})
        foreach(int seen in new[]{0,17})
        foreach(int go in new[]{0,17})
        foreach(bool live in new[]{false,true}){
            var args=new object[]{live,owner,stage,17,tag,go,seen};
            if((bool)manualPending.Invoke(null,args)!=(live && owner==1 && (stage==2 || stage==3) &&
               tag==17 && go==0 && seen==0))throw new Exception("Stale manual room or repeated focus");
        }
        var manualFocus=AccessTools.Method(mod.GetType("Mainithm.Maimai.RecruitFolder"),"ManualFocus");
        var before=PatchProcessor.GetOriginalInstructions(AccessTools.Method(invite,"ManualInput"));
        if(!before.Any(i=>i.Calls(manualPending)) || !before.Any(i=>i.Calls(manualFocus)) ||
           !before.Any(i=>i.Calls(AccessTools.Method(invite,"CanPresent"))))
            throw new Exception("Manual host focus bypassed native locks");
        Console.WriteLine("PASS manual host alignment, invite heading and independent chart / personal record visibility");
        Console.WriteLine("PASS native invite, jacket, 4/5, held input, Ready separation, native interruption and queue loss");
    }
}
