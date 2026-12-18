using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;

internal static partial class CheckIL
{
    static void CheckFrameDiagnostics(Type bridge,object target){
        var type=bridge.GetNestedType("ClockSample",BindingFlags.NonPublic);
        var sample=Activator.CreateInstance(type,true);
        var record=AccessTools.Method(type,"RecordAt");
        Func<object> read=()=>AccessTools.Method(bridge,"ReadClock").Invoke(target,null);
        foreach(int fps in new[]{60,120}){
            AccessTools.Method(bridge,"ResetDiagnostics").Invoke(target,null);
            int ratio=fps==120?2:1,calls=fps==60?2:1;
            const long hz=12000000;
            for(int i=-1;i<=5*fps;i++){
                int ms=i*1000/fps,previous=(i-1)*1000/fps;
                // Begin with a one-second gap. A discontinuity must never
                // contribute to FPS, clock ratios or peak-frame reporting.
                long qpc=i<0?0:hz+i*hz/fps;
                record.Invoke(sample,new object[]{target,10000+ms,qpc,hz,ratio/(float)fps,
                    (long)(ms-previous)*ratio,(float)ratio,1f/fps,fps,1,.02f,calls});
                if(i==5*fps-1 && read()!=null)throw new Exception("Premature timing sample");
            }
            var value=read();
            Func<string,int> get=key=>(int)AccessTools.Field(value.GetType(),key).GetValue(value);
            if(value==null || get("Stamp")!=15000 || get("Fps")!=fps || get("Updates")!=fps*calls ||
                get("Unity")!=ratio*1000 || get("Unscaled")!=1000 || get("Native")!=ratio*1000 ||
                get("Scale")!=ratio*1000 || get("Fixed")!=20000 || get("VSync")!=1 || get("Target")!=fps ||
                get("Frame95")!=(fps==60?16700:8300) || get("FrameMax")!=(fps==60?16667:8333))
                throw new Exception("Selection clock "+fps);
        }
        Console.WriteLine("PASS selection wall clock, 60/120 FPS, doubled update/clock ratios, frame times and reset");
    }
    // This tests only managed metadata, isolated mock objects and a private map.
    static void CheckPhone(Assembly app,Assembly mod)
    {
        var phone=mod.GetType("Mainithm.Maimai.PhoneSession",true);
        var folder=mod.GetType("Mainithm.Maimai.RecruitFolder",true);
        var policy=mod.GetType("Mainithm.Maimai.TrackPolicy",true);
        var invite=mod.GetType("Mainithm.Maimai.Invite",true);
        var bridge=mod.GetType("Mainithm.Bridge",true);
        var gate=mod.GetType("Mainithm.Maimai.TrackGate",true);
        var game=app.GetType("Manager.GameManager",true);
        var process=app.GetType("Process.MusicSelectProcess",true);
        var userManager=app.GetType("Manager.UserDataManager",true);
        var data=app.GetType("Manager.UserData",true);
        var detail=app.GetType("Manager.UserDatas.UserDetail",true);
        Func<Type,object> blank=t=>FormatterServices.GetUninitializedObject(t);
        Action<bool,string> need=(condition,message)=>{if(!condition)throw new Exception("Phone test: "+message);};
        foreach(var hook in phone.GetNestedTypes(BindingFlags.NonPublic)){
            foreach(var attr in hook.GetCustomAttributes(typeof(HarmonyPatch),false).Cast<HarmonyPatch>())
                need(AccessTools.Method(attr.info.declaringType,attr.info.methodName)!=null,"hook "+hook.Name);
        }
        var caller=PatchProcessor.GetOriginalInstructions(AccessTools.Method(invite,"PhoneInput"));
        need(caller.Any(i=>i.Calls(AccessTools.Method(folder,"PhoneFocus"))) &&
             caller.Any(i=>i.Calls(AccessTools.Method(invite,"Open"))) &&
             !caller.Any(i=>i.Calls(AccessTools.Method(bridge,"RequestAction"))),"independent selection and native queue prompt");
        var find=AccessTools.Method(folder,"PhoneTarget");
        var sel=blank(process);
        var rowType=process.GetNestedType("CombineMusicSelectData");
        var row=Activator.CreateInstance(rowType);
        var entryType=process.GetNestedType("MusicSelectData");
        var chart=(IList)AccessTools.Field(rowType,"musicSelectData").GetValue(row);
        var listType=typeof(List<>).MakeGenericType(rowType);
        var rows=(IList)Activator.CreateInstance(listType);rows.Add(row);
        var field=AccessTools.Field(process,"_combineMusicDataList");
        var categories=(IList)Activator.CreateInstance(field.FieldType);
        var folderRows=listType.GetMethod("AsReadOnly").Invoke(rows,null);
        // The very same chart can be present in the recommendation, rating,
        // tournament, ordinary and party folders. Only the fourth is valid.
        for(int i=0;i<5;i++)categories.Add(folderRows);
        field.SetValue(sel,categories);
        var genreField=AccessTools.Field(process,"_genreSelectDataList");
        var genreList=genreField.FieldType.GetElementType();
        var genres=Array.CreateInstance(genreList,2);
        var genreType=genreList.GetGenericArguments()[0];
        var genreEntries=(IList)Activator.CreateInstance(genreList);
        genres.SetValue(genreEntries,0);genres.SetValue(genreEntries,1);
        genreField.SetValue(sel,genres);
        Action<int,bool,bool> addGenre=(id,extra,tournament)=>{
            var g=blank(genreType);
            AccessTools.Field(genreType,"categoryID").SetValue(g,id);
            AccessTools.Field(genreType,"isExtra").SetValue(g,extra);
            AccessTools.Field(genreType,"isTournament").SetValue(g,tournament);
            genreEntries.Add(g);
        };
        addGenre(4,false,false);addGenre(14,true,false);addGenre(300,true,true);
        addGenre(101,false,false);addGenre(198,true,false);
        foreach(int id in new[]{825,10825}){
            var item=blank(entryType);
            var song=Activator.CreateInstance(app.GetType("Manager.MaiStudio.MusicData",true));
            var desc=AccessTools.Property(song.GetType(),"name").GetValue(song,null);
            AccessTools.Property(desc.GetType(),"id").SetValue(desc,id,null);
            AccessTools.Field(entryType,"MusicData").SetValue(item,song);
            AccessTools.Field(entryType,"isEnableMusic").SetValue(item,true);chart.Add(item);
        }
        for(int kind=0;kind<=1;kind++){
            var args=new object[]{sel,825+kind*10000,0,0,-1};
            need((bool)find.Invoke(null,args) && (int)args[2]==3 && (int)args[4]==kind,"ordinary category, exact STD/DX");
            AccessTools.Field(genreType,"isExtra").SetValue(genreEntries[3],true);
            need(!(bool)find.Invoke(null,args),"no fallback to recommendations");
            AccessTools.Field(genreType,"isExtra").SetValue(genreEntries[3],false);
            AccessTools.Field(entryType,"isEnableMusic").SetValue(chart[kind],false);
            need(!(bool)find.Invoke(null,args),"disabled");
        }
        // With the level sort, a category ID of 4 has a different meaning.
        var sort=AccessTools.Field(process,"_categorySortSetting");
        sort.SetValue(sel,Enum.Parse(sort.FieldType,"Level"));
        AccessTools.Field(genreType,"isExtra").SetValue(genreEntries[0],true);
        AccessTools.Field(genreType,"categoryID").SetValue(genreEntries[3],4);
        AccessTools.Property(process,"IsLevelCategory").SetValue(sel,true,null);
        var extraRow=Activator.CreateInstance(rowType);
        var alternatives=(IList)AccessTools.Field(rowType,"musicSelectData").GetValue(extraRow);
        var master=blank(entryType);
        AccessTools.Field(entryType,"MusicData").SetValue(master,AccessTools.Field(entryType,"MusicData").GetValue(chart[1]));
        AccessTools.Field(entryType,"Difficulty").SetValue(master,3);
        AccessTools.Field(entryType,"isEnableMusic").SetValue(master,true);
        AccessTools.Field(entryType,"isEnableMusic").SetValue(chart[1],true);
        alternatives.Add(master);alternatives.Add(master);
        rows.Add(extraRow);
        var levelArgs=new object[]{sel,10825,-1,-1,-1};
        need((bool)find.Invoke(null,levelArgs) && (int)levelArgs[2]==3 && (int)levelArgs[3]==1 &&
             (int)levelArgs[4]==1,"duplicate rows select MASTER and preserve DX");
        var tier=AccessTools.Method(folder,"PlayableTier");
        Func<bool[],int,int> choose=(mask,current)=>(int)tier.Invoke(null,new object[]{mask,current});
        need(choose(new[]{true,true,true,true,true},0)==3 && choose(new[]{true,true,true,false,false},1)==1 &&
             choose(new[]{true,true,true,false,false},4)==2 && choose(new bool[6],3)==-1,"MASTER unlock fallback");
        var focus=PatchProcessor.GetOriginalInstructions(AccessTools.Method(folder,"PhoneFocus"));
        need(focus.Any(i=>i.Calls(AccessTools.Method(process,"IsPlayableMusic"))) &&
             focus.Any(i=>i.Calls(AccessTools.Method(process,"CanPlayMusic"))) &&
             focus.Any(i=>i.Calls(tier)),"respect native playability");
        Console.WriteLine("PASS ordinary category only, exact STD/DX, MASTER preference and unavailable entries");
        var target=Activator.CreateInstance(bridge,BindingFlags.Instance|BindingFlags.NonPublic,null,
                    new object[]{true,"_PhoneTest_"+Guid.NewGuid().ToString("N")},null);
        using((IDisposable)target){
            var slot=AccessTools.Method(policy,"Slot");
            Func<int,int> value=id=>(int)slot.Invoke(null,new object[]{id});
            Action<int[]> publish=ids=>{
                AccessTools.Method(bridge,"SetAvailability").Invoke(target,new object[]{ids});
                AccessTools.Method(policy,"Sync").Invoke(null,new object[]{target});
            };
            publish(new[]{999999,736,12056});
            need(value(999999)==1 && value(825)==4 && value(736)==8 && value(12056)==8,"provisional, missing, blocked");
            publish(new int[0]);need(value(999999)==4 && value(825)==4,"no local match");
            publish(null);need(value(825)==1 && value(736)==8 && value(999999)==4,"built-in availability restored");
            AccessTools.Method(policy,"Sync").Invoke(null,new object[]{null});
            Console.WriteLine("PASS live local availability, provisional tracks and hard audio block");
            Func<string,int> idx=s=>(int)AccessTools.Field(bridge,s).GetRawConstantValue();
            Action<string,int> set=(s,v)=>AccessTools.Property(bridge,"Item").SetValue(target,v,new object[]{idx(s)});
            Func<string,int> get=s=>(int)AccessTools.Property(bridge,"Item").GetValue(target,new object[]{idx(s)});
            CheckFrameDiagnostics(bridge,target);
            set("ClockRevision",3);
            need(AccessTools.Method(bridge,"ReadClock").Invoke(target,null)==null,"ignore partial writer");
            Func<int> tick=()=>(int)AccessTools.Method(bridge,"GetTickCount").Invoke(null,null);
            Func<int,string> name=i=>(string)AccessTools.Method(bridge,"GetPlayerName").Invoke(target,new object[]{i});
            var users=Array.CreateInstance(data,2);
            var holder=blank(userManager);
            AccessTools.Field(userManager,"_userData").SetValue(holder,users);
            var singleton=AccessTools.Field(userManager.BaseType,"_instance");
            var original=singleton.GetValue(null);
            singleton.SetValue(null,holder);
            AccessTools.Field(gate,"Pipe").SetValue(null,target);
            try{
                for(int i=0;i<2;i++){
                    var instance=blank(data);
                    var personal=blank(detail);
                    users.SetValue(instance,i);
                    AccessTools.Property(detail,"UserName").SetValue(personal,"☆P"+(i+1),null);
                    AccessTools.Property(data,"Detail").SetValue(instance,personal,null);
                    AccessTools.Property(data,"IsEntry").SetValue(instance,i==1,null);
                    var kind=AccessTools.Property(data,"UserType");
                    kind.SetValue(instance,Enum.ToObject(kind.PropertyType,1),null);
                }
                var setPhase=AccessTools.Method(phone,"SetPhase");
                var sample=AccessTools.Method(phone,"Sample");
                Action read=()=>sample.Invoke(null,new object[]{target,tick()});
                Action<int,int> ack=(seq,code)=>AccessTools.Method(phone,"Ack").Invoke(null,new object[]{seq,code});
                setPhase.Invoke(null,new object[]{3});
                AccessTools.Field(game,"TempMaxTrackCount").SetValue(null,(uint)4);
                AccessTools.Field(game,"MusicTrackNumber").SetValue(null,(uint)1);
                set("PhoneBeat",tick());read();
                int first=get("GameSession");
                need(first>0 && get("GamePlayer")==1 && name(0)=="" && name(1)=="☆P2" &&
                     get("GameTrack")==1 && get("GameLimit")==4,"second side login");
                AccessTools.Property(data,"IsEntry").SetValue(users.GetValue(0),true,null);read();
                int session=get("GameSession");
                need(session!=first && get("GamePlayer")==0 && name(0)=="☆P1" && name(1)=="☆P2","two active players");
                AccessTools.Method(bridge,"SetPlayerName").Invoke(target,new object[]{1,""});
                read();need(name(1)=="☆P2" && session==get("GameSession"),"fast web restart");
                set("PhoneId",10825);set("PhonePlayer",1);set("PhoneSeq",102);
                AccessTools.Method(phone,"Browsing").Invoke(null,new object[]{true});read();
                var current=AccessTools.Method(phone,"Current");
                Func<bool> valid=()=>(bool)current.Invoke(null,new object[]{target,102,10825,1});
                need(get("GamePage")==1 && valid(),"standalone selection");
                set("Beat",tick());set("Stage",2);set("Room",77);need(!valid(),"LAN priority");
                set("Room",0);set("Stage",0);set("PhoneBeat",tick()-5000);need(!valid(),"offline command");
                set("PhoneBeat",tick());ack(101,4);need(valid(),"old ACK ignored");ack(102,1);ack(102,2);
                need(!valid() && get("PhoneAck")==102 && get("PhoneResult")==1,"single consumption");
                var diagnostic=AccessTools.Method(bridge,"ReadPhone").Invoke(target,null);
                need(diagnostic!=null && (int)AccessTools.Field(diagnostic.GetType(),"Seq").GetValue(diagnostic)==102 &&
                     (int)AccessTools.Field(diagnostic.GetType(),"Id").GetValue(diagnostic)==10825 &&
                     (int)AccessTools.Field(diagnostic.GetType(),"Result").GetValue(diagnostic)==1,"picker diagnostics");
                // Run only the timestamp publication methods on the private map.
                const int room=287;
                const long planned=0x123456789L;
                AccessTools.Method(bridge,"Put64").Invoke(target,new object[]{idx("Target"),planned});
                set("Commit",room);
                AccessTools.Field(gate,"readyAt").SetValue(null,planned-1);
                AccessTools.Method(gate,"Finish").Invoke(null,new object[]{room,0});
                Func<object> gateSample=()=>AccessTools.Method(bridge,"ReadGate").Invoke(target,null);
                object before=gateSample();
                Func<object,string,long> field64=(obj,k)=>(long)AccessTools.Field(obj.GetType(),k).GetValue(obj);
                need(field64(before,"Ready")==planned-1 && field64(before,"Target")==planned &&
                     field64(before,"Audio")==0,"pending StartMusic");
                AccessTools.Method(gate,"MarkAudio").Invoke(null,null);
                object after=gateSample();
                need(field64(after,"Actual")==field64(before,"Actual") && field64(after,"Audio")>=field64(after,"Actual") &&
                     get("AudioTag")==room,"StartMusic marker");
                set("Commit",0);
                Console.WriteLine("PASS MAI picker ACK, release and StartMusic telemetry on private map");
                setPhase.Invoke(null,new object[]{2});read();need(get("GamePage")==2,"in song");
                AccessTools.Field(game,"MusicTrackNumber").SetValue(null,(uint)2);
                AccessTools.Field(game,"TempMaxTrackCount").SetValue(null,(uint)3);
                setPhase.Invoke(null,new object[]{3});read();
                need(get("GameSession")==session && get("GameTrack")==2 && get("GameLimit")==3,"next track and adjusted limit");
                AccessTools.Method(phone,"Clear").Invoke(null,null);
                need(get("GameSession")==0 && get("GamePage")==0 && name(0)=="" && name(1)=="","logout");
                Console.WriteLine("PASS solo P2, dual names, track/limit, stale ACK, one-shot and logout cleanup");
            }finally{
                AccessTools.Field(gate,"Pipe").SetValue(null,null);singleton.SetValue(null,original);
            }
        }
    }
}
