using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using HarmonyLib;

internal static partial class CheckIL
{
    static string managed,loader;
    static Assembly Resolve(object who,ResolveEventArgs e)
    {
        var loaded=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x=>x.FullName==e.Name);
        if(loaded!=null)return loaded;
        string name=new AssemblyName(e.Name).Name+".dll";
        foreach(string dir in new[]{loader,managed})
        {
            string f=Path.Combine(dir,name);
            if(File.Exists(f))return dir==managed ? ReadUnityIL(f) : Assembly.LoadFrom(f);
        }
        return null;
    }
    // Use a memory-only IL copy for desktop CLR reflection. Never write game files.
    static Assembly ReadUnityIL(string file)
    {
        var resolver=new Mono.Cecil.DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managed);
        resolver.AddSearchDirectory(loader);
        using (var a=Mono.Cecil.AssemblyDefinition.ReadAssembly(file,new Mono.Cecil.ReaderParameters{AssemblyResolver=resolver}))
        using (var mem=new MemoryStream())
        {
            a.MainModule.Attributes |= Mono.Cecil.ModuleAttributes.ILOnly;
            a.Write(mem);
            return Assembly.Load(mem.ToArray());
        }
    }
    static int Main(string[] args)
    {
        managed=Path.Combine(args[0],@"Sinmai_Data\Managed");
        loader=Path.Combine(args[0],@"MelonLoader\net35");
        AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
        try
        {
            var app=ReadUnityIL(Path.Combine(managed,"Assembly-CSharp.dll"));
            var mod=Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Mainithm.Mai.dll"));
            CheckTiming(app,mod);
            Inspect(app,mod,"Process.SubSequence.MenuSelectSequence","Update","MenuUpdate","HandlePreview");
            CheckFolder(app);
            CheckInvite(app,mod);
            CheckPhone(app,mod);
            CheckRecruitGenre(app,mod);
            CheckDialog(app,mod);
            Inspect(app,mod,"Process.GameProcess","OnUpdate","TrackGate","Hold");
            return 0;
        }
        catch(Exception e) {Console.WriteLine(e);return 1;}
    }
    static void CheckTiming(Assembly app,Assembly mod)
    {
        // Verify the selector clock on the supported build without starting
        // Unity. Input locks and chain animations use elapsed time.
        var game=app.GetType("Manager.GameManager",true);
        var timer=PatchProcessor.GetOriginalInstructions(AccessTools.Method(game,"UpdateGameTimer"));
        var elapsed=AccessTools.PropertyGetter(typeof(System.Diagnostics.Stopwatch),"ElapsedMilliseconds");
        var ms=AccessTools.Method(game,"GetGameMSecAdd");
        var chain=app.GetType("UI.DaisyChainList.DaisyChainList",true);
        var animation=PatchProcessor.GetOriginalInstructions(AccessTools.Method(chain,"ViewUpdate"));
        if(!timer.Any(i=>i.Calls(elapsed)) || animation.Count(i=>i.Calls(ms))<2 ||
           !animation.Any(i=>i.operand is MethodInfo && ((MethodInfo)i.operand).Name=="get_deltaTime"))
            throw new Exception("Review native timing on this build");
        var invite=mod.GetType("Mainithm.Maimai.Invite",true);
        var ticks=AccessTools.Method(mod.GetType("Mainithm.Bridge",true),"GetTickCount");
        if(!PatchProcessor.GetOriginalInstructions(AccessTools.Method(invite,"Tick")).Any(i=>i.Calls(ticks)))
            throw new Exception("Invite timeout should be independent of render rate");
        using(var assembly=Mono.Cecil.AssemblyDefinition.ReadAssembly(mod.Location)){
            foreach(var type in assembly.MainModule.GetTypes())
            foreach(var method in type.Methods.Where(m=>m.HasBody))
            foreach(var op in method.Body.Instructions){
                var call=op.Operand as Mono.Cecil.MethodReference;
                if(call==null || !call.DeclaringType.FullName.StartsWith("UnityEngine.",StringComparison.Ordinal))continue;
                switch(call.Name){
                    case "set_timeScale":case "set_captureFramerate":case "set_fixedDeltaTime":
                    case "set_vSyncCount":case "set_targetFrameRate":case "set_speed":
                        throw new Exception("Unexpected game timing override in "+method.FullName);
                }
            }
        }
        Console.WriteLine("PASS elapsed-time selection animation and invite timing, no Unity clock or FPS overrides");
    }
    static void CheckFolder(Assembly app)
    {
            var select=app.GetType("Process.MusicSelectProcess");
            foreach(var name in new[]{"SetConnectData","IsConnectStart","reinputConnectCombineData","IsConnectionFolder"})
                if(AccessTools.Method(select,name)==null)throw new Exception(name);
            foreach(var name in new[]{"RecruitData","IsConnectingMusic"})
                if(AccessTools.PropertySetter(select,name)==null)throw new Exception(name);
            var monitor=app.GetType("Monitor.MusicSelectMonitor");
            foreach(var name in new[]{"SetBlur","OnBackMenuSelect","PressedButton"})
                if(AccessTools.Method(monitor,name)==null) throw new Exception(name);
            if(AccessTools.Field(monitor,"_infoButtonController")==null || AccessTools.Field(select,"container")==null)
                throw new Exception("Modal dependencies");
            var button=app.GetType("ButtonControllerBase").GetNestedType("FlatButtonType",BindingFlags.Public|BindingFlags.NonPublic);
            if(Convert.ToInt32(Enum.Parse(button,"Cancel"))!=3) throw new Exception("Button 4 Cancel");
            Console.WriteLine("PASS native middle window, info controls and cancel symbol");
            Console.WriteLine("PASS native recruit folder accessors");
    }
    static void CheckRecruitGenre(Assembly app,Assembly mod)
    {
        var local=mod.GetType("Mainithm.Maimai.RecruitFolder");
        var filter=mod.GetType("Mainithm.Maimai.RecruitGenre");
        var targets=((IEnumerable<MethodBase>)AccessTools.Method(filter,"TargetMethods").Invoke(null,null)).ToArray();
        if(targets.Length!=4) throw new Exception("Missing genre hooks");
        var count=AccessTools.Method(filter,"HiddenCount");
        var card=AccessTools.Method(filter,"HiddenCard");
        var patch=AccessTools.Method(filter,"Transpiler");
        foreach(var target in targets)
        {
            var src=PatchProcessor.GetOriginalInstructions(target);
            var dst=((IEnumerable<CodeInstruction>)patch.Invoke(null,new object[]{src,target})).ToList();
            var hook=target.Name=="SetObjectData"?card:count;
            var expected=target.Name=="Update"?2:1;
            if(dst.Count(x=>x.Calls(hook))!=expected || dst.Count-src.Count!=3*expected)
                throw new Exception("Recruit genre filter "+target.Name);
        }
        var process=app.GetType("Process.MusicSelectProcess");
        if(AccessTools.Method(process,"SyncNext")==null || AccessTools.Field(process,"_connectCombineMusicDataList")==null)
            throw new Exception("Missing Party row or SyncNext");
        // Exercise the real filter with a pending row. No Unity runtime or
        // Party peer is started. A native takeover must restore both guards.
        var p=System.Runtime.Serialization.FormatterServices.GetUninitializedObject(process);
        var rowType=process.GetNestedType("CombineMusicSelectData");
        var row=Activator.CreateInstance(rowType);
        var listType=typeof(List<>).MakeGenericType(rowType);
        var one=(System.Collections.IList)Activator.CreateInstance(listType);
        one.Add(row);
        var foldersField=AccessTools.Field(process,"_combineMusicDataList");
        var folders=(System.Collections.IList)Activator.CreateInstance(foldersField.FieldType);
        folders.Add(listType.GetMethod("AsReadOnly").Invoke(one,null));
        foldersField.SetValue(p,folders);
        Action<bool> verify=hidden=>{
            if((bool)card.Invoke(null,new object[]{true,p})!=hidden ||
               (bool)card.Invoke(null,new object[]{false,p}) ||
               (int)count.Invoke(null,new object[]{1,p})!=(hidden?1:0))
                throw new Exception("Wrong visibility for local/native room");
        };
        verify(true);
        var table=AccessTools.Field(local,"states").GetValue(null);
        var state=Activator.CreateInstance(local.GetNestedType("State",BindingFlags.NonPublic),true);
        AccessTools.Field(state.GetType(),"Local").SetValue(state,row);
        table.GetType().GetMethod("Add").Invoke(table,new object[]{p,state});
        verify(false);
        AccessTools.PropertySetter(process,"IsConnectingMusic").Invoke(p,new object[]{true});
        verify(true);
        AccessTools.PropertySetter(process,"IsConnectingMusic").Invoke(p,new object[]{false});
        one[0]=Activator.CreateInstance(rowType);
        verify(true);
        Console.WriteLine("PASS five genre exclusions, local folder only, native takeover and replacement");

        // The chart lookup must ignore a previous Party card even if it is
        // still present while the other cabinet changes its requested song.
        var entryType=process.GetNestedType("MusicSelectData");
        var dataType=app.GetType("Manager.MaiStudio.MusicData",true);
        Func<int,object> entry=id=>{
            var e=System.Runtime.Serialization.FormatterServices.GetUninitializedObject(entryType);
            var music=Activator.CreateInstance(dataType);
            var name=AccessTools.PropertyGetter(dataType,"name").Invoke(music,null);
            AccessTools.PropertySetter(name.GetType(),"id").Invoke(name,new object[]{id});
            AccessTools.Field(entryType,"MusicData").SetValue(e,music);
            AccessTools.Field(entryType,"isEnableMusic").SetValue(e,true);
            return e;
        };
        var songs=(System.Collections.IList)Activator.CreateInstance(listType);
        songs.Add(row);
        folders.Insert(0,listType.GetMethod("AsReadOnly").Invoke(songs,null));
        var entries=AccessTools.Field(rowType,"musicSelectData");
        var chart=(System.Collections.IList)entries.GetValue(row);
        var standard=entry(825);
        var deluxe=entry(10825);
        chart.Add(standard); chart.Add(deluxe);
        ((System.Collections.IList)entries.GetValue(one[0])).Add(entry(999));
        var find=AccessTools.Method(local,"Find");
        var scoreKind=AccessTools.Property(process,"ScoreType");
        foreach(int kind in new[]{0,1})
        {
            scoreKind.SetValue(p,Enum.ToObject(scoreKind.PropertyType,kind),null);
            object[] args={p,825,10825,0,0};
            if(find.Invoke(null,args)!=chart[kind] || (int)args[3]!=0 || (int)args[4]!=0 ||
               find.Invoke(null,new object[]{p,999,0,0,0})!=null)
                throw new Exception("Wrong STD/DX choice or reused an old recruit row");
        }
        AccessTools.Field(entryType,"isEnableMusic").SetValue(deluxe,false);
        if(find.Invoke(null,new object[]{p,825,10825,0,0})!=standard)
            throw new Exception("Selected disabled chart");
        Console.WriteLine("PASS exact invite song, STD/DX preference, disabled and stale chart rejection");
        var resolve=AccessTools.Method(local,"ResolveTarget");
        object[] focusArgs={p,825,-1,-1};
        if(!(bool)resolve.Invoke(null,focusArgs) || (int)focusArgs[2]!=0 || (int)focusArgs[3]!=0 ||
            (bool)resolve.Invoke(null,new object[]{p,999,0,0}))
            throw new Exception("Missing ordinary target or stale category when Party slot unavailable");
        var activeField=AccessTools.Field(state.GetType(),"Local");
        activeField.SetValue(state,one[0]);
        AccessTools.Field(state.GetType(),"Song").SetValue(state,999);
        focusArgs[1]=999;
        if(!(bool)resolve.Invoke(null,focusArgs) || (int)focusArgs[2]!=1 || (int)focusArgs[3]!=0 ||
           (bool)resolve.Invoke(null,new object[]{p,825,0,0}))
            throw new Exception("Incorrect invite was focused after a replacement");
        activeField.SetValue(state,null);
        Console.WriteLine("PASS direct song fallback when Party slot unavailable, live slot and replacement");
        var cursor=AccessTools.Method(local,"PrepareCursor");
        var category=AccessTools.Property(process,"CurrentCategorySelect");
        foreach(int next in new[]{0,825,999})
        {
            category.SetValue(p,1,null);
            if(!(bool)cursor.Invoke(null,new object[]{p,825,next}) ||
               (int)category.GetValue(p,null)!=(next==825?1:0))
                throw new Exception("Wrong cursor after room replacement or withdrawal");
        }
        if((bool)cursor.Invoke(null,new object[]{p,825,0}) || (int)category.GetValue(p,null)!=0)
            throw new Exception("Guest's unrelated browsing cursor was moved");
        Console.WriteLine("PASS selected invite replaced, cancelled, unchanged and ordinary browsing");
    }
    static void CheckDialog(Assembly app,Assembly mod)
    {
        var menu=mod.GetType("Mainithm.Maimai.MenuUpdate");
        var guest=AccessTools.Method(menu,"GuestAction");
        var light=menu.GetNestedType("Indicator",BindingFlags.NonPublic);
        var buttons=(Array)AccessTools.Field(light,"CancelButton").GetValue(null);
        if(buttons.Length!=1 || buttons.GetValue(0).ToString()!="Button04")
            throw new Exception("Ready dialog must show only Button04");
        var monitor=app.GetType("Monitor.MusicSelectMonitor");
        var pair=AccessTools.Method(monitor,"SetConnectCancelWarning");
        var show=PatchProcessor.GetOriginalInstructions(AccessTools.Method(light,"Show"));
        if(show.Any(x=>x.Calls(pair)) || !show.Any(x=>x.Calls(AccessTools.Method(monitor,"SetBlur"))))
            throw new Exception("Ready dialog must not activate the native Yes/No pair");
        Console.WriteLine("PASS single Button04 dialog with native blur");
        Func<bool,bool,bool,bool,bool,int> action=(go,pending,ready,four,five)=>
            (int)guest.Invoke(null,new object[]{go,pending,ready,four,five});
        foreach(bool five in new[]{false,true})
        {
            if(action(false,false,true,false,five)!=1 || action(false,false,true,true,five)!=-4 ||
               action(false,true,true,false,five)!=1 || action(false,true,false,true,five)!=1 ||
               action(true,false,true,false,five)!=2)
                throw new Exception("Button05 leaked through ready dialog or disrupted remote start");
        }
        if(action(false,false,false,false,true)!=-1 || action(false,false,false,true,false)!=-2 ||
           action(false,false,false,false,false)!=0)
            throw new Exception("Normal menu dispatch changed");
        Console.WriteLine("PASS ready, pending and host start ignore Button05, normal back retained");
    }
    static void Inspect(Assembly game,Assembly mod,string type,string method,string component,string hook)
    {
        MethodInfo m=AccessTools.Method(game.GetType(type),method);
        ILGenerator il;
        var code=PatchProcessor.GetOriginalInstructions(m,out il);
        var target=mod.GetType("Mainithm.Maimai."+component);
        var patch=AccessTools.Method(target,"Transpiler");
        var patched=((IEnumerable<CodeInstruction>)patch.Invoke(null,
            component=="TrackGate"?new object[]{code}:new object[]{code,il})).ToList();
        var fn=AccessTools.Method(target,hook);
        if(patched.Count(x=>x.Calls(fn))!=1) throw new Exception("Pattern failed: "+hook);
        if(component=="TrackGate" && patched.Count(x=>x.Calls(AccessTools.Method(target,"MarkAudio")))!=1)
            throw new Exception("Missing audio marker");
        if(component=="MenuUpdate")
        {
            var i=patched.FindIndex(x=>x.Calls(fn));
            var native=(Label)patched[i+8].operand;
            var n=patched.FindIndex(x=>x.labels.Contains(native));
            var back=patched.FindIndex(x=>x.operand is MethodInfo && ((MethodInfo)x.operand).Name=="OnBackMenuSelect" && patched.IndexOf(x)>n);
            if(n<=i || patched[n+2].opcode!=OpCodes.Ldc_I4_3 || back<=n ||
                !patched.Skip(n).Take(back-n).Any(x=>x.opcode==OpCodes.Ldc_I4_4))
                throw new Exception("Native Button05 return branch missing");
            Console.WriteLine("PASS native Button05 dispatch retained");
        }
        foreach(var instr in patched)
            if(instr.operand is Label && patched.Count(x=>x.labels.Contains((Label)instr.operand))!=1)
                throw new Exception("Orphaned jump");
        Console.WriteLine("PASS {0} {1} -> {2} instructions",type,code.Count,patched.Count);
    }
}

