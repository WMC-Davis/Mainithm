using System;
using System.Reflection;
using UnityEngine;
using MelonLoader;

namespace Mainithm.Maimai
{
    // SelectionDetail uses independent OnGUI components per player. Only
    // suspend an enabled detail component belonging to the covered monitor.
    // Do not toggle the config, the monitor itself or other mods' OnGUI.
    internal static class DetailGuard
    {
        internal const int Invite=1,Ready=2;
        static readonly int[] Reasons=new int[2];
        static readonly Behaviour[] Muted=new Behaviour[2];
        static FieldInfo windows;
        static bool searched;
        internal static bool PhoneDialog {get;set;}
        static void Resolve()
        {
            searched=true;
            foreach(var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                foreach(var name in new[]{"AquaMai.Mods.UX.SelectionDetail","MCM.Mods.UX.SelectionDetail","MaiChartManager.Mods.UX.SelectionDetail"})
                {
                    var type=asm.GetType(name,false);
                    if(type==null) continue;
                    var field=type.GetField("window",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
                    if(field==null || !field.FieldType.IsArray) continue;
                    var entry=field.FieldType.GetElementType();
                    if(!typeof(Behaviour).IsAssignableFrom(entry) ||
                        entry.GetMethod("OnGUI",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)==null) continue;
                    windows=field;
                    MelonLogger.Msg("[Mainithm] Found "+name+" for dialog visibility");
                    return;
                }
            }
        }
        internal static int Mask(int current,int reason,bool show)
        {
            return show ? current | reason : current & ~reason;
        }
        internal static void Set(int i,int reason,bool show)
        {
            if((uint)i>=2U) return;
            Reasons[i]=Mask(Reasons[i],reason,show);
            Update(i);
            if((Reasons[0]|Reasons[1])==0 && windows==null) searched=false;
        }
        static void Restore(int i)
        {
            var w=Muted[i];
            Muted[i]=null;
            if(w) w.enabled=true;
        }
        static void Update(int i)
        {
            try
            {
                if(Reasons[i]==0){Restore(i);return;}
                if(!searched) Resolve();
                if(windows==null)return;
                var list=windows.GetValue(null) as Array;
                Behaviour w=list!=null && list.Length>i?list.GetValue(i) as Behaviour:null;
                if(w!=Muted[i])Restore(i);
                if(w && w.enabled){Muted[i]=w;w.enabled=false;}
            }
            catch(Exception e) {
                Restore(i);windows=null;
                MelonLogger.Warning("[Mainithm] SelectionDetail: "+e.Message);
            }
        }
        internal static void Tick()
        {
            if((Reasons[0]|Reasons[1])==0)return;
            if(TrackGate.Pipe==null || (!TrackGate.Pipe.Live && !PhoneDialog)){Reset();return;}
            for(int i=0;i<2;i++)if(Reasons[i]!=0)Update(i);
        }
        internal static void Reset()
        {
            for(int i=0;i<2;i++){Reasons[i]=0;Restore(i);}
        }
    }
}
