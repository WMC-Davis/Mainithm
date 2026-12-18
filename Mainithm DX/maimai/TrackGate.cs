using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using Manager;
using MelonLoader;
using Process;

namespace Mainithm.Maimai
{
    [HarmonyPatch(typeof(GameProcess), "OnUpdate")]
    internal static class TrackGate
    {
        internal static Bridge Pipe;
        static bool installed;
        internal static bool HasCard;
        static int waiting, since, released;
        static long readyAt;
        static readonly System.Reflection.MethodInfo Party = AccessTools.Method(typeof(GameProcess), "IsPartyPlay");

        internal static void Open()
        {
            try
            {
                Pipe = new Bridge(true);
                Pipe.ResetDiagnostics();
                Pipe[Bridge.Pid] = System.Diagnostics.Process.GetCurrentProcess().Id;
                Pipe[Bridge.Plugin] = installed ? 2 : 1;
                Pipe[Bridge.Card] = HasCard ? 1 : 0;
            }
            catch (Exception ex) { MelonLogger.Warning("[Mainithm] " + ex.Message); }
        }
        internal static void Close()
        {
            if (Pipe == null) return;
            Pipe[Bridge.Plugin] = 0;
            Pipe.Dispose();
            Pipe = null;
        }

        // Only delay the transition before StartPlay, never audio alone.
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var start = AccessTools.Method(typeof(NotesManager), "StartPlay", new[] { typeof(float) });
            var audio = AccessTools.Method(typeof(SoundManager), "StartMusic", System.Type.EmptyTypes);
            int i = code.FindIndex(x => x.Calls(start)), a = code.FindIndex(x => x.Calls(audio));
            if (Party == null || i < 6 || a <= i || code.Count(x => x.Calls(start)) != 1 ||
                code[i-1].opcode != OpCodes.Ldc_R4 || code[i-2].opcode != OpCodes.Stfld ||
                code[i-3].opcode != OpCodes.Ldc_I4_3 || code[i-4].opcode != OpCodes.Ldarg_0 ||
                code[i-5].opcode != OpCodes.Ble || code[i-4].labels.Count != 0 ||
                code[i-4].blocks.Count != 0)
            {
                MelonLogger.Warning("[Mainithm] Unsupported OnUpdate. Timing gate disabled.");
                return code;
            }
            code.Insert(a + 1, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TrackGate), "MarkAudio")));
            code.InsertRange(i-4, new [] {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TrackGate), "Hold")),
                new CodeInstruction(OpCodes.Brtrue, code[i-5].operand)
            });
            installed = true;
            if (Pipe != null) Pipe[Bridge.Plugin] = 2;
            return code;
        }

        static bool Hold(GameProcess game)
        {
            if (Pipe == null) return false;
            try
            {
                int tag = Pipe[Bridge.Arm];
                if (tag == 0 || Pipe[Bridge.Done] == tag) { waiting = 0; return false; }
                if (waiting != tag)
                {
                    waiting = tag;
                    readyAt = 0;
                    since = Bridge.GetTickCount();
                    var song = GameManager.SelectMusicID[0];
                    Pipe[Bridge.Observed] = song;
                    if ((bool)Party.Invoke(game,null) || GameManager.IsCourseMode || GameManager.IsFreedomMode)
                        return Finish(tag, 3);
                    if (song <= 0 || (song != Pipe[Bridge.Mai1] && song != Pipe[Bridge.Mai2]))
                        return Finish(tag, 2);
                    readyAt = Bridge.Counter;
                    Pipe[Bridge.Ready] = tag;
                }
                if ((uint)(Bridge.GetTickCount()-since) >= 20000U) return Finish(tag, 1);
                if (Pipe[Bridge.Commit] == tag)
                {
                    long t = Pipe.Read64(Bridge.Target);
                    if (Bridge.Counter >= t) return Finish(tag, 0);
                }
                else if (!Pipe.Live) return Finish(tag, 1);
                return Pipe[Bridge.Arm] == tag;
            }
            catch (Exception ex)
            {
                MelonLogger.Warning("[Mainithm] Gate released: " + ex.Message);
                return Finish(waiting, 4);
            }
        }
        static bool Finish(int tag, int result)
        {
            long actual=Bridge.Counter;
            Pipe.Put64(Bridge.Actual, actual);
            Pipe[Bridge.Result] = result;
            Pipe.PublishGate(tag,result,readyAt,actual);
            Pipe[Bridge.Done] = tag;
            released = result == 0 ? tag : 0;
            waiting = 0;
            return false;
        }
        static void MarkAudio()
        {
            if (Pipe == null || released == 0) return;
            long audio=Bridge.Counter;
            Pipe.Put64(Bridge.Audio, audio);
            Pipe[Bridge.AudioTag] = released;
            Pipe.PublishAudio(released,audio);
            released = 0;
        }
    }
}

