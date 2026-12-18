using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Manager;
using MelonLoader;
using Monitor;
using Monitor.MusicSelect.ChainList;
using Process;
using Process.SubSequence;
using UI.DaisyChainList;
using UnityEngine;

[assembly: MelonInfo(typeof(Mainithm.Maimai.MenuPreview), "Mainithm Link", Mainithm.BuildVersion.Number, "Mainithm")]

namespace Mainithm.Maimai
{
    public sealed class MenuPreview : MelonMod
    {
        public override void OnInitializeMelon()
        {
            TrackGate.Open();
            LoggerInstance.Msg("Mainithm loaded. Start the launcher to link a track.");
        }
        public override void OnDeinitializeMelon()
        {
            PreviewCard.ReleaseSkins();
            Invite.CloseAll();
            DetailGuard.Reset();
            WindowFonts.Release();
            PhoneSession.Clear();
            TrackGate.Close();
        }
        public override void OnLateUpdate()
        {
            PhoneSession.Tick();
            PreviewCard.CheckSkins();
            DetailGuard.Tick();
        }
    }

    [HarmonyPatch(typeof(MenuSelectSequence), "Update")]
    internal static class MenuUpdate
    {
        private const int Center = 5;
        // Use the game's own notification queue and the separate confirmation
        // buttons that MusicSelect already places above its blur canvas.
        private sealed class Indicator
        {
            static readonly FieldInfo Container=AccessTools.Field(typeof(MusicSelectProcess),"container");
            static readonly FieldInfo Info=AccessTools.Field(typeof(MusicSelectMonitor),"_infoButtonController");
            internal int AwaitRoom, UndoRoom, Since;
            MusicSelectMonitor visible;
            ProcessManager manager;
            ButtonSelectController buttons;
            int index, tag;
            static readonly InputManager.ButtonSetting[] CancelButton={InputManager.ButtonSetting.Button04};
            static readonly InputManager.ButtonSetting[] Underlying={
                InputManager.ButtonSetting.Button03, InputManager.ButtonSetting.Button04,
                InputManager.ButtonSetting.Button05, InputManager.ButtonSetting.Button06
            };
            readonly bool[] shown=new bool[Underlying.Length];
            internal void Hide()
            {
                if (tag==0) return;
                tag=0;
                DetailGuard.Set(index,DetailGuard.Ready,false);
                try { manager.CloseWindow(index,DB.WindowPositionID.Middle); }
                finally
                {
                    if (buttons)
                    {
                        buttons.SetVisible(false,CancelButton);
                        buttons.ChangeButtonImage(InputManager.ButtonSetting.Button04,0);
                    }
                    if (visible)
                    {
                        visible.SetBlur(false);
                        for(int i=0;i<Underlying.Length;i++)
                            if(shown[i]) visible.SetVisibleButton(true,Underlying[i]);
                    }
                    visible=null; buttons=null; manager=null;
                }
            }
            internal void CancelFeedback()
            {
                if (buttons) buttons.Pressed(InputManager.ButtonSetting.Button04);
            }
            internal void Show(MusicSelectProcess process,MusicSelectMonitor monitor,int player,int room)
            {
                if (tag==room && visible==monitor) return;
                Hide();
                manager=((ProcessDataContainer)Container.GetValue(process)).processManager;
                buttons=(ButtonSelectController)Info.GetValue(monitor);
                if (!buttons || manager==null) return;
                visible=monitor;index=player;tag=room;
                try
                {
                    var param = new WindowParam {
                        changePosition=true,positionID=DB.WindowPositionID.Middle,
                        changeSize=true,sizeID=DB.WindowSizeID.Middle,
                        insertImage=false,imageName=WindowFonts.ReadyMarker,
                        replaceTitle=true,title="中二 × 舞萌",
                        replaceText=true,text="已准备联机，等待房主开始"
                    };
                    for(int i=0;i<Underlying.Length;i++)
                    {
                        shown[i]=monitor.GetVisibleButton(Underlying[i]);
                        if(shown[i]) monitor.SetVisibleButton(false,Underlying[i]);
                    }
                    // SetConnectCancelWarning starts both 04 and 05 animations.
                    // Hiding 05 in that frame is ignored while its animator is idle.
                    monitor.SetBlur(true);
                    buttons.ChangeButtonImage(InputManager.ButtonSetting.Button04,3); // FlatButtonType.Cancel
                    buttons.SetVisible(true,CancelButton);
                    DetailGuard.Set(player,DetailGuard.Ready,true);
                    manager.EnqueueMessage(player,DB.WindowMessageID.MusicSelectWaitToHost,DB.WindowPositionID.Middle,param);
                    MelonLogger.Msg("[Mainithm] Ready dialog open P"+(player+1));
                }
                catch { Hide(); throw; }
            }
        }
        private static readonly ConditionalWeakTable<MenuChainList, Indicator> Indicators =
            new ConditionalWeakTable<MenuChainList, Indicator>();
        private static readonly FieldInfo PlayerIndex = AccessTools.Field(typeof(SequenceBase), "PlayerIndex");
        private static readonly FieldInfo Processing = AccessTools.Field(typeof(SequenceBase), "ProcessProcessing");
        private static readonly FieldInfo MenuChain = AccessTools.Field(typeof(MusicSelectMonitor), "_menuChainList");
        private static readonly FieldInfo Spots = AccessTools.Field(typeof(DaisyChainList), "SpotArray");
        private static readonly FieldInfo Prefab = AccessTools.Field(typeof(DaisyChainList), "_originalChainObject");
        private static readonly FieldInfo View = AccessTools.Field(typeof(DaisyChainList), "_viewTransform");
        private static readonly FieldInfo MenuObjects = AccessTools.Field(typeof(MenuCardObject), "_menuObjectList");
        private static readonly MethodInfo SetSpot = AccessTools.Method(typeof(DaisyChainList), "SetSpot");
        private static readonly MethodInfo Remove = AccessTools.Method(typeof(DaisyChainList), "Remove");
        private static readonly MethodInfo MatchingEnabled = AccessTools.Method(typeof(MenuSelectSequence), "IsMatchingEnable");
        private static readonly MethodInfo ButtonCheck = AccessTools.Method(typeof(MenuSelectSequence), "ButtonCheck");
        private static readonly ConditionalWeakTable<MenuChainList, PreviewCard> Cards =
            new ConditionalWeakTable<MenuChainList, PreviewCard>();

        // Insert after the native input lock, start confirmation and player-ready checks.
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            var ready = AccessTools.PropertyGetter(typeof(IMusicSelectProcessProcessing), "IsPreparationCompletes");
            var input = AccessTools.Method(typeof(InputManager), "GetButtonDown",
                new[] { typeof(int), typeof(InputManager.ButtonSetting) });
            var menu = AccessTools.PropertyGetter(typeof(IMusicSelectProcessProcessing), "CurrentSelectMenu");
            var insertion = -1;

            for (var index = 0; index + 19 < code.Count; index++)
            {
                if (!code[index].Calls(ready) || code[index + 3].opcode != OpCodes.Ldelem_U1 ||
                    code[index + 6].opcode != OpCodes.Ret || code[index + 7].opcode != OpCodes.Ldarg_0 ||
                    code[index + 9].opcode != OpCodes.Ldc_I4_3 || !code[index + 10].Calls(input) ||
                    !code[index + 14].Calls(menu))
                    continue;
                if (insertion >= 0)
                    return code;
                insertion = index + 7;
            }

            if (insertion < 0 || code[insertion].blocks.Count != 0)
            {
                MelonLogger.Warning("[Mainithm] Menu layout did not match maimai 1.70. Preview disabled.");
                return code;
            }

            var dispatch = code.Skip(insertion).Take(22).FirstOrDefault(x => x.opcode == OpCodes.Switch);
            var choices = dispatch == null ? null : dispatch.operand as Label[];
            if (choices == null || choices.Length != 6) return code;
            var consumed = generator.DefineLabel();
            var consume = new CodeInstruction(OpCodes.Pop);
            consume.labels.Add(consumed);
            var entry = code[insertion];
            var native = generator.DefineLabel();
            var load = new CodeInstruction(OpCodes.Ldarg_0);
            load.labels.AddRange(entry.labels);
            entry.labels.Clear();
            entry.labels.Add(native);
            code.InsertRange(insertion, new[]
            {
                load,
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(MenuUpdate), "HandlePreview")),
                new CodeInstruction(OpCodes.Dup),
                new CodeInstruction(OpCodes.Brfalse, consumed),
                new CodeInstruction(OpCodes.Ldc_I4_2),
                new CodeInstruction(OpCodes.Beq, choices[2]),
                new CodeInstruction(OpCodes.Ldc_I4_0),
                new CodeInstruction(OpCodes.Ret),
                consume,
                new CodeInstruction(OpCodes.Br, native)
            });
            TrackGate.HasCard = true;
            if (TrackGate.Pipe != null) TrackGate.Pipe[Bridge.Card] = 1;
            return code;
        }

        // 0 resumes the original dispatch, 1 consumes the input, 2 enters native GameStart.
        private static int HandlePreview(MenuSelectSequence sequence)
        {
            try { return CardInput(sequence); }
            catch (Exception ex)
            {
                if (TrackGate.HasCard) MelonLogger.Warning("[Mainithm] Card disabled: " + ex.Message);
                TrackGate.HasCard = false;
                if (TrackGate.Pipe != null) TrackGate.Pipe[Bridge.Card] = 0;
                return 0;
            }
        }
        // 0 resumes native input, 1 consumes the frame, 2 jumps to GameStart.
        // Negative values issue a room command. Both the native Start tile and
        // Mainithm's tile must honour this decision before dispatching Back.
        private static int GuestAction(bool start, bool pending, bool ready, bool confirm, bool back)
        {
            if (start) return 2;
            if (pending) return 1;
            if (ready) return confirm ? Bridge.Unready : 1;
            if (back) return Bridge.Cancel;
            return confirm ? Bridge.Join : 0;
        }

        private static int CardInput(MenuSelectSequence sequence)
        {
            var pipe = TrackGate.Pipe;
            if (!TrackGate.HasCard || pipe == null || pipe[Bridge.Plugin] != 2) return 0;
            var player = (int)PlayerIndex.GetValue(sequence);
            var process = (IMusicSelectProcessProcessing)Processing.GetValue(sequence);
            var monitor = process.MonitorArray[player];
            var chain = (MenuChainList)MenuChain.GetValue(monitor);
            if (!chain) return 0;
            if (!chain.IsListEnable) { CloseNotice(chain); return 0; }

            PreviewCard preview;
            Cards.TryGetValue(chain, out preview);
            var light = Indicators.GetValue(chain, delegate(MenuChainList c) { return new Indicator(); });
            var spots = (ChainObject[])Spots.GetValue(chain);
            var selected = preview != null && preview.Card && spots[Center] == preview.Card;
            bool leftNeighbor = preview != null && preview.Card && spots[Center - 1] == preview.Card;
            bool incoming = pipe.Live && pipe[Bridge.Owner]==0 && pipe[Bridge.Room]!=0 && pipe[Bridge.Stage]>=2;
            if (!incoming)
            {
                light.Hide();
                light.UndoRoom=light.AwaitRoom=0;
            }
            bool back = InputManager.GetButtonDown(player, InputManager.ButtonSetting.Button05);
            if (selected && back && !incoming)
            {
                if (pipe.Live && pipe[Bridge.Room]!=0) pipe.RequestAction(Bridge.Cancel);
                preview.Show(false,false);
                // Preserve the native OnBackMenuSelect branch outside the modal.
                return 0;
            }
            if (!pipe.Live || !(bool)MatchingEnabled.Invoke(sequence, null))
            {
                light.Hide();
                if (selected)
                    LeavePreview(sequence, monitor, chain, preview);
                if (preview != null) RemovePreview(chain, preview);
                if (leftNeighbor) ButtonCheck.Invoke(sequence, new object[] { monitor });
                return selected ? 1 : 0;
            }

            var current = (int)process.CurrentSelectMenu[player];
            var row = process.GetMusic(0);
            if (row == null) {light.Hide();return 0;}
            var music = row.MusicData;
            int id = music == null ? 0 : music.GetID();
            int stage = pipe[Bridge.Stage], room = pipe[Bridge.Room];
            bool match = room!=0 && id > 0 && (id == pipe[Bridge.Mai1] || id == pipe[Bridge.Mai2]);
            // An incomplete publication must not leave an invisible tile that
            // can claim input. Native Start/Ready below works independently.
            if (preview != null && preview.Card && Array.IndexOf(spots, preview.Card) >= 0 &&
                !preview.Show(selected, selected && match && stage >= 2,id))
            {
                if (selected)
                {
                    light.Hide();
                    LeavePreview(sequence, monitor, chain, preview);
                }
                RemovePreview(chain, preview);
                if (leftNeighbor) ButtonCheck.Invoke(sequence, new object[] { monitor });
                if (selected) return 1;
            }
            bool confirm = InputManager.GetButtonDown(player, InputManager.ButtonSetting.Button04);
            bool startTile = current==(int)MusicSelectProcess.MenuType.GameStart;
            if (incoming && match && (selected || startTile))
            {
                pipe[Bridge.Focus]=id;
                pipe[Bridge.View]=stage==2?10:11;
                pipe[Bridge.ViewTick]=Bridge.GetTickCount();
                if (stage==2) light.UndoRoom=0;
                if (stage==3 || (uint)(Bridge.GetTickCount()-light.Since)>1200U) light.AwaitRoom=0;
                bool ready = (stage==3 && light.UndoRoom!=room) || light.AwaitRoom==room;
                bool pending=light.UndoRoom==room || light.AwaitRoom==room;
                bool go=stage==3 && pipe[Bridge.Arm]==room && pipe[Bridge.Go]==room;
                int action=GuestAction(go,pending,ready,confirm,back);
                if (action==2) { light.Hide(); return 2; }
                if (action==Bridge.Cancel)
                {
                    light.Hide();
                    if(selected) preview.Show(false,false);
                    pipe.RequestAction(Bridge.Cancel);
                    return 0;
                }
                if (action==Bridge.Join || action==Bridge.Unready)
                {
                    pipe.RequestAction(action);
                    if (ready) { light.CancelFeedback();light.UndoRoom=room; }
                    else { monitor.PressedButton(InputManager.ButtonSetting.Button04);light.AwaitRoom=room;light.Since=Bridge.GetTickCount(); }
                    ready=!ready;
                }
                if (ready) light.Show((MusicSelectProcess)process,monitor,player,room);
                else light.Hide();
                if (action!=0) return 1;
            }
            else light.Hide();
            if (selected && back)
            {
                // An invite for a different song never owns this menu.
                if (room!=0) pipe.RequestAction(Bridge.Cancel);
                preview.Show(false,false);
                return 0;
            }
            if ((selected || startTile) && match && !incoming && stage==3 && pipe[Bridge.Arm]==room)
            {
                if (pipe[Bridge.Go]==room) return 2;
                if (confirm) {pipe.RequestAction(Bridge.Start); return 1;}
            }
            var matchingSpot = Center - current;
            if (!selected && matchingSpot > 0 && spots[matchingSpot] is MenuCardObject &&
                ((MenuCardObject)spots[matchingSpot]).GetMenuType() == MusicSelectProcess.MenuType.Matching)
            {
                if (!spots[matchingSpot - 1])
                {
                    if (preview == null || !preview.Card)
                    {
                        Cards.Remove(chain);
                        preview = Cards.GetValue(chain, CreateCard);
                    }
                    if (!preview.Show(false, false,id)) return 0;
                    preview.Card.SetChainActive(true);
                    SetSpot.Invoke(chain, new object[] { matchingSpot - 1, preview.Card });
                    chain.Positioning(true, false);
                }

                if (matchingSpot == Center && preview != null && preview.Card && spots[Center - 1] == preview.Card)
                {
                    monitor.SetVisibleButton(true, InputManager.ButtonSetting.Button06);
                    if (Pressed(player, InputManager.ButtonSetting.Button06, InputManager.TouchPanelArea.A6))
                    {
                        if (!preview.Show(true, false,id))
                        {
                            RemovePreview(chain, preview);
                            ButtonCheck.Invoke(sequence, new object[] { monitor });
                            return 0;
                        }
                        monitor.ScrollRight();
                        monitor.SetVisibleButton(false, InputManager.ButtonSetting.Button06);
                        monitor.SetVisibleButton(true, InputManager.ButtonSetting.Button03);
                        monitor.SetVisibleButton(incoming || TrackPolicy.CanOffer(id), InputManager.ButtonSetting.Button04);
                        monitor.SetVisibleButton(true, InputManager.ButtonSetting.Button05);
                        return 1;
                    }
                }
                return 0;
            }

            if (!selected)
                return 0;
            if (Pressed(player, InputManager.ButtonSetting.Button03, InputManager.TouchPanelArea.A3))
            {
                if (stage >= 2 && match && !incoming) pipe.RequestAction(Bridge.Cancel);
                LeavePreview(sequence, monitor, chain, preview);
            }
            else if (confirm && id > 0)
            {
                if ((stage == 1 || stage == 5) && TrackPolicy.CanOffer(id)) pipe.RequestAction(id);
            }
            return 1;
        }

        private static void CloseNotice(MenuChainList chain)
        {
            Indicator light;
            if(chain && Indicators.TryGetValue(chain,out light))
            {
                light.UndoRoom=light.AwaitRoom=0;
                light.Hide();
            }
        }
        [HarmonyPatch(typeof(MusicSelectMonitor),"OnBackMenuSelect")]
        internal static class ExitMenu
        {
            // Forced transitions can bypass MenuSelectSequence's input dispatch.
            private static void Prefix(MusicSelectMonitor __instance)
            {
                CloseNotice((MenuChainList)MenuChain.GetValue(__instance));
            }
        }
        [HarmonyPatch(typeof(MusicSelectProcess),"OnRelease")]
        internal static class EndMenu
        {
            private static void Prefix(MusicSelectProcess __instance)
            {
                PreviewCard.ReleaseSkins();
                if(__instance.MonitorArray==null) return;
                foreach(var m in __instance.MonitorArray)
                    if(m) CloseNotice((MenuChainList)MenuChain.GetValue(m));
            }
        }

        private static bool Pressed(int player, InputManager.ButtonSetting button, InputManager.TouchPanelArea area)
        {
            return InputManager.GetButtonDown(player, button) || InputManager.GetTouchPanelAreaDown(player, area);
        }

        private static void LeavePreview(MenuSelectSequence sequence, MusicSelectMonitor monitor,
            MenuChainList chain, PreviewCard preview)
        {
            monitor.ScrollLeft();
            preview.Show(false, false);
            ButtonCheck.Invoke(sequence, new object[] { monitor });
        }

        private static void RemovePreview(MenuChainList chain, PreviewCard preview)
        {
            preview.ReleaseSkin();
            var spots = (ChainObject[])Spots.GetValue(chain);
            var index = Array.IndexOf(spots, preview.Card);
            if (index < 0)
                return;
            Remove.Invoke(chain, new object[] { preview.Card });
            spots[index] = null;
        }

        private static PreviewCard CreateCard(MenuChainList chain)
        {
            var prototype = (MenuCardObject)Prefab.GetValue(chain);
            var card = UnityEngine.Object.Instantiate(prototype, (Transform)View.GetValue(chain));
            card.name = "MainithmCrossPlayCard";
            card.Initialize(MusicSelectProcess.MenuType.Matching, 0);
            card.SetChainActive(false);
            foreach (var child in (List<GameObject>)MenuObjects.GetValue(card))
                child.SetActive(false);
            return new PreviewCard(card);
        }
    }
}
