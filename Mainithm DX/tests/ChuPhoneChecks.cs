using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Mainithm
{
    internal static class ChuPhoneChecks
    {
        [DllImport("TestChu.dll", CallingConvention=CallingConvention.Cdecl)]
        static extern int exercise(int state,int next);
        [DllImport("TestChu.dll", CallingConvention=CallingConvention.Cdecl)]
        static extern int panel(int menu,int position,int id,int key);
        [DllImport("TestChu.dll", CallingConvention=CallingConvention.Cdecl)]
        static extern void phoneTest(int track,int limit,byte[] name,int size);
        [DllImport("TestChu.dll", CallingConvention=CallingConvention.Cdecl)]
        static extern void promptUnavailable(int fail);
        [DllImport("TestChu.dll", CallingConvention=CallingConvention.Cdecl)]
        static extern int testChart();

        static void Need(bool ok,string reason)
        {
            if(!ok)throw new Exception("CHU picker: "+reason);
        }
        static void Profile(int track,int max,string text)
        {
            var bytes=Encoding.UTF8.GetBytes(text);
            phoneTest(track,max,bytes,bytes.Length);
            panel(0,3,2399,-1);
        }
        static void Issue(Bridge bus,int tag,int id,bool ask)
        {
            bus[Bridge.PhoneBeat]=Bridge.GetTickCount();
            bus[Bridge.PhoneId]=id;
            bus[Bridge.PhoneAsk]=ask?1:0;
            bus[Bridge.PhonePlayer]=0;
            bus[Bridge.PhoneSeq]=tag;
        }
        static void Result(Bridge bus,int tag,int result)
        {
            Need(bus[Bridge.PhoneAck]==tag && bus[Bridge.PhoneResult]==result,"reply "+tag);
            var sample=bus.ReadPhone();
            Need(sample!=null && sample.Seq==tag && sample.Result==result && sample.Id==bus[Bridge.PhoneId] &&
                sample.Ask==bus[Bridge.PhoneAsk],"stable request diagnostics "+tag);
            bus[Bridge.PhoneSeq]=0;
        }
        static void CheckGate(Bridge bus){
            bus.ResetDiagnostics();
            Need(bus.ReadGate()==null && bus.ReadPhone()==null,"no stale diagnostics");
            bus[Bridge.Beat]=Bridge.GetTickCount();bus[Bridge.Stage]=1;
            int tag=bus[Bridge.Done]==998?999:998;
            bus[Bridge.Arm]=tag;
            Need(exercise(11,13)==13 && exercise(13,14)==-1,"waiting before release");
            long target=Bridge.Counter;
            bus.Put64(Bridge.Target,target);bus[Bridge.Commit]=tag;
            Need(exercise(13,14)==14,"release");
            var gate=bus.ReadGate();
            Need(gate!=null && gate.Tag==tag && gate.Result==0 && gate.Target==target && gate.Ready>0 &&
                gate.Ready<=target && gate.Actual==bus.Read64(Bridge.Actual) && gate.Actual>=target &&
                gate.Audio==0,"coherent pre-marker release");
            exercise(14,15);
            gate=bus.ReadGate();
            Need(gate.Tag==tag && gate.Audio==bus.Read64(Bridge.Audio) && gate.Audio>=gate.Actual,"SmpWait marker");
            bus[Bridge.Arm]=tag+1;
            exercise(11,12);
            gate=bus.ReadGate();
            Need(gate.Tag==tag+1 && gate.Result==3 && gate.Target==0 && gate.Ready==0 &&
                gate.Audio==0,"rejected room has no stale marker");
            bus.Clear();
            bus[Bridge.Ready]=bus[Bridge.Done]=bus[Bridge.AudioTag]=bus[Bridge.Result]=0;
            Console.WriteLine("PASS x86 ReadyGo release, first SmpWait timestamp and rejected room diagnostics");
        }

        internal static void Run()
        {
            using(var bus=new Bridge(false,"_Test"))
            {
                bus.Clear();
                bus[Bridge.PhoneSeq]=bus[Bridge.PhoneBeat]=bus[Bridge.PhoneAck]=0;
                Need(exercise(11,13)==13,"test bus");
                int request=bus[Bridge.Request];
                const string player="\uff26\uff34\u65b0\u2606\U0001f3b5";
                try
                {
                    promptUnavailable(0);
                    bus[Bridge.PhoneBeat]=Bridge.GetTickCount();
                    Profile(1,4,player);
                    int session=bus[Bridge.GameSession];
                    Need(session>0 && bus[Bridge.GamePage]==1 && bus[Bridge.GameTrack]==1 &&
                         bus[Bridge.GameLimit]==4 && bus.GetPlayerName(0)==player,"profile");
                    bus[Bridge.PhoneMaster]=1;
                    Issue(bus,101,2477,false);
                    Need(panel(0,3,2399,-1)==-1 && bus[Bridge.Focus]==2477,"direct, no LAN");
                    Need(panel(0,3,2399,5)==5,"completed command cannot consume again");
                    Need(testChart()==3,"MASTER selected without rewriting original row");
                    bus[Bridge.PhoneMaster]=0;
                    Result(bus,101,1);
                    Issue(bus,102,99999,false);
                    panel(0,3,2399,-1);Result(bus,102,3);
                    Issue(bus,103,2399,true);bus[Bridge.PhoneAsk]=2;
                    panel(0,3,2477,-1);
                    Need(bus[Bridge.Focus]==2477 && bus[Bridge.PhoneAck]!=103 && bus[Bridge.Mode]==16,"phone title and no move before consent");
                    Need(panel(0,3,2477,5)==-1,"native choice codes only");
                    Need(panel(0,3,2477,22)==-1 && bus[Bridge.Focus]==2477,"cancel");
                    Result(bus,103,2);
                    Issue(bus,104,2399,true);
                    panel(0,3,2477,-1);
                    Need(panel(0,3,2477,21)==-1 && bus[Bridge.Focus]==2399,"accept");
                    Result(bus,104,1);
                    Issue(bus,105,2477,true);
                    promptUnavailable(1);
                    panel(0,3,2399,-1);Result(bus,105,4);promptUnavailable(0);
                    Issue(bus,106,2477,true);
                    panel(0,3,2399,-1);
                    bus[Bridge.PhoneSeq]=0;
                    Need(panel(0,3,2399,21)==-1 && bus[Bridge.PhoneAck]!=106 &&
                         panel(0,3,2399,5)==5,"withdrawal restores input");
                    Issue(bus,107,2477,true);
                    panel(0,3,2399,-1);
                    bus[Bridge.Beat]=bus[Bridge.UiBeat]=Bridge.GetTickCount();
                    bus[Bridge.Room]=428;bus[Bridge.ChuId]=2477;bus[Bridge.Stage]=2;
                    panel(0,3,2399,21);Result(bus,107,4);
                    Need(bus[Bridge.Focus]==2399 && bus[Bridge.Request]==request,"room preempts queue");
                    panel(0,3,2399,-1);
                    Need(bus[Bridge.NativeBar]==1,"room receives stock dialog");
                    bus[Bridge.Room]=0;bus[Bridge.Stage]=1;panel(0,3,2399,-1);
                    bus[Bridge.ManualRoom]=bus[Bridge.Room]=429;bus[Bridge.Owner]=1;bus[Bridge.Stage]=2;
                    panel(0,3,2399,-1);Need(bus[Bridge.Focus]==2477,"manual invite locates owner once");
                    panel(0,3,2399,-1);Need(bus[Bridge.Focus]==2399,"manual invite does not lock cursor");
                    bus.Clear();
                    Issue(bus,108,2477,false);
                    panel(1,3,2399,-1);Result(bus,108,4);
                    Need(bus[Bridge.GamePage]==3 && bus[Bridge.GameSession]==session,"submenu");
                    exercise(11,13);Need(bus[Bridge.GamePage]==2,"in play");
                    Profile(2,5,player);
                    Need(bus[Bridge.GameSession]==session && bus[Bridge.GameTrack]==2 &&
                         bus[Bridge.GameLimit]==5,"next track, updated maximum");
                    Profile(1,1,player);
                    Need(bus[Bridge.GameSession]!=session,"new credit");
                    session=bus[Bridge.GameSession];
                    exercise(11,13);Profile(1,1,player);
                    Need(bus[Bridge.GameSession]!=session,"consecutive one-track credits");
                    const string longName="\u4e2d\u4e8c\u8282\u594f\u2606\u2606";
                    Profile(1,3,longName);
                    Need(bus.GetPlayerName(0)==longName,"long display override");
                    Issue(bus,201,2477,true);panel(0,3,2399,-1);
                    Issue(bus,202,2399,false);panel(0,3,2399,21);
                    Need(bus[Bridge.PhoneAck]==108,"stale key cannot accept the replacement");
                    panel(0,3,2399,-1);Result(bus,202,1);
                    Profile(1,0,player);
                    Need(bus[Bridge.GamePage]==0 && bus[Bridge.GameLimit]==0 &&
                         bus.GetPlayerName(0)=="","unknown limit");
                    phoneTest(1,4,new byte[]{65,0xe5,0xa4},3);panel(0,3,2399,-1);
                    Need(bus.GetPlayerName(0)=="","no partial display names");
                    Profile(1,4,player);
                    Issue(bus,109,2477,true);panel(0,3,2399,-1);
                    bus[Bridge.PhoneBeat]=unchecked(Bridge.GetTickCount()-5000);
                    panel(0,3,2399,21);
                    Need(bus[Bridge.PhoneAck]!=109 && bus[Bridge.GameBeat]==0 &&
                         bus.GetPlayerName(0)=="" && panel(0,3,2399,5)==5,"service timeout");
                    Need(bus[Bridge.Request]==request,"no room action");
                    CheckGate(bus);
                    Console.WriteLine("PASS CHU offline picker, stock queue prompt, room priority and credit tracking");
                }
                finally
                {
                    bus.Clear();
                    bus[Bridge.PhoneSeq]=bus[Bridge.PhoneBeat]=0;
                    panel(0,3,2399,-1);
                    phoneTest(0,0,null,0);
                    promptUnavailable(0);
                    bus[Bridge.PhoneId]=bus[Bridge.PhoneAsk]=bus[Bridge.PhoneAck]=bus[Bridge.PhoneResult]=0;
                }
            }
        }
    }
}
