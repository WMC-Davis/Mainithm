// Portable component test, separate from the game and its original assemblies.
using System;
namespace UnityEngine {
    public class Behaviour {
        public bool enabled=true;
        public static implicit operator bool(Behaviour obj){return obj!=null;}
    }
}
namespace MelonLoader {
    public class MelonLogger {
        public static void Msg(string s) {Console.WriteLine(s);}
        public static void Warning(string s) {throw new Exception(s);}
    }
}
namespace AquaMai.Mods.UX {
    public class SelectionDetail {
        public class Window:UnityEngine.Behaviour {void OnGUI(){}}
        public static Window[] window=new Window[2];
    }
}
namespace Mainithm.Maimai {
    using Detail=AquaMai.Mods.UX.SelectionDetail;
    class TrackGate {
        public static TrackGate Pipe=new TrackGate();
        public bool Live=true;
    }
    class DetailChecks {
        static void Need(bool value) {if(!value)throw new Exception("SelectionDetail state");}
        static void Main(){
            var list=Detail.window;
            var first=list[0]=new Detail.Window();
            var second=list[1]=new Detail.Window();
            DetailGuard.Set(0,DetailGuard.Invite,true);
            Need(!first.enabled && second.enabled);
            DetailGuard.Set(0,DetailGuard.Ready,true);
            DetailGuard.Set(0,DetailGuard.Invite,false);
            Need(!first.enabled);
            list[0]=new Detail.Window();
            DetailGuard.Tick();
            Need(first.enabled && !list[0].enabled);
            DetailGuard.Set(0,DetailGuard.Ready,false);
            Need(list[0].enabled);
            second.enabled=false;
            DetailGuard.Set(1,DetailGuard.Invite,true);
            DetailGuard.Set(0,DetailGuard.Invite,true);
            TrackGate.Pipe.Live=false;
            DetailGuard.Tick();
            Need(list[0].enabled && !second.enabled);
            Console.WriteLine("PASS SelectionDetail per player, nested dialogs, replacement, disconnect and pre-disabled");
        }
    }
}
