using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Manager;
using Monitor;
using Monitor.MusicSelect.ChainList;
using Process;
using Process.SubSequence;

namespace Mainithm.Maimai
{
    // In SDEZ 1.70 the music list includes the Party row but genre browsing
    // explicitly drops it. Adjust the five local exclusions, never the game's
    // Freedom flag or the size/order of its arrays.
    [HarmonyPatch]
    internal static class RecruitGenre
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(GenreSelectSequence),"Update");
            yield return AccessTools.Method(typeof(GenreSelectSequence),"CheckButton");
            yield return AccessTools.Method(typeof(MusicSelectMonitor),"OnStartGenreSelect");
            yield return AccessTools.Method(typeof(GenreSelectChainList),"SetObjectData");
        }

        // Both the hidden row count (1) and the hide predicate (bool) are
        // adjusted only while this exact process owns a local invite row.
        static int HiddenCount(int native,object process)
        {
            return RecruitFolder.Active(process as MusicSelectProcess) ? 0 : native;
        }
        static bool HiddenCard(bool native,object process)
        {
            return native && !RecruitFolder.Active(process as MusicSelectProcess);
        }

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,MethodBase original)
        {
            var code=instructions.ToList();
            var type=original.DeclaringType;
            bool card=type==typeof(GenreSelectChainList);
            var field=AccessTools.Field(type,card?"SelectProcess":type==typeof(MusicSelectMonitor)?"_musicSelect":"ProcessProcessing");
            var filter=AccessTools.Method(typeof(RecruitGenre),card?"HiddenCard":"HiddenCount");
            var equals=AccessTools.Method(typeof(string),"op_Equality",new[]{typeof(string),typeof(string)});
            var freedom=AccessTools.PropertyGetter(typeof(GameManager),"IsFreedomMode");
            var points=new List<int>();
            for(int i=3;i+3<code.Count;i++)
            {
                if(card)
                {
                    // Only the category 198 comparison followed by assigning
                    // null to the GenreSelectData. Other genre checks stay put.
                    if(code[i-3].LoadsConstant(198) && code[i].Calls(equals) &&
                       (code[i+1].opcode==OpCodes.Brfalse_S || code[i+1].opcode==OpCodes.Brfalse) && code[i+2].opcode==OpCodes.Ldnull &&
                       code[i+3].opcode==OpCodes.Stloc_0) points.Add(i);
                }
                else if(code[i-3].Calls(freedom) && (code[i-2].opcode==OpCodes.Brtrue_S || code[i-2].opcode==OpCodes.Brtrue) &&
                        code[i].opcode==OpCodes.Ldc_I4_1 && code[i+1].opcode==OpCodes.Sub)
                    points.Add(i);
            }
            int expected=original.Name=="Update" ? 2 : 1;
            if(field==null || points.Count!=expected) return code;
            for(int i=points.Count-1;i>=0;i--)
                code.InsertRange(points[i]+1,new[]{
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Ldfld,field),
                    new CodeInstruction(OpCodes.Call,filter)
                });
            return code;
        }
    }
}

