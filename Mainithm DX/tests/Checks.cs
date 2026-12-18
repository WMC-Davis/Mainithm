using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Mainithm
{
    internal static class Checks
    {
        [DllImport("TestChu.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int exercise(int state,int next);
        [DllImport("TestChu.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int panel(int menu,int position,int id,int key);
        [DllImport("TestChu.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int verifySelect(IntPtr data);
        [DllImport("TestChu.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int verifyPrompt(IntPtr data);
        [DllImport("TestChu.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern void promptUnavailable(int fail);
        [DllImport("TestChu.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern uint drawing(uint index);
        [DllImport("TestChu.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern void testMenuNotice(int on);
        static void VerifySelect(string path)
        {
            byte[] exe=File.ReadAllBytes(path);
            Check(exe.Length>0x132b400 && BitConverter.ToUInt16(exe,0)==0x5a4d,"MATE text fixture");
            IntPtr data=Marshal.AllocHGlobal(0x132c000);
            try
            {
                Marshal.Copy(exe,0x400,IntPtr.Add(data,0x1000),0x132b000);
                Check(verifyPrompt(data)==1,"stock song dialog callback restored");
                Check(verifySelect(data)==1,"selection input bindings in private copy");
                foreach(int offset in new[]{0x8cbd38,0x8bd69d,0x8bd810,0x8cbebc,0xa576a6})
                    Check(Marshal.ReadInt32(data,offset+1)==BitConverter.ToInt32(exe,offset-0xc00+1),"original input restored");
                int first=Marshal.ReadInt32(data,0x8cf8f0);
                Marshal.WriteInt32(data,0x8cf8f0,0);
                Check(verifySelect(data)==0,"unexpected renderer rejected");
                Marshal.WriteInt32(data,0x8cf8f0,first);
                Marshal.WriteByte(data,0x8cbebc,0);
                Check(verifySelect(data)==0,"modified selection code rejected");
            }
            finally { Marshal.FreeHGlobal(data); }
        }
        static void TestSolips(Bridge a,Bridge b,Link mai,Link chu)
        {
            const int dx=11379,standard=2477,worldsEnd=8314;
            var song=Song.Find(dx);
            Check(song!=null && song.Title=="sølips" && song.A==dx && song.Chu==standard &&
                  Song.FromChu(standard)==song && Song.FromChu(worldsEnd)==null,
                  "solips 11379 maps to CHU 2477, never WORLD'S END 8314");
            chu.UiBeat=Bridge.GetTickCount();
            a.RequestAction(dx);
            Wait(()=>chu.Phase==2 && !chu.Owner && b[Bridge.UiBeat]==chu.UiBeat &&
                b[Bridge.ChuId]==standard && b[Bridge.Mai1]==dx,"solips DX invite reaches CHU");
            Check(panel(0,3,2399,-1)==-1 && b[Bridge.Mode]==13 && b[Bridge.NativeBar]==1,
                  "solips opens song confirmation");
            Check(panel(0,3,2399,21)==-1 && b[Bridge.Focus]==standard && b[Bridge.View]==2 &&
                  panel(0,3,standard,5)==5,"solips resolves regular track with a preceding special edition");
            a.RequestAction(Bridge.Cancel);
            Wait(()=>mai.Current==0 && chu.Current==0,"solips forward room closed");
            b.RequestAction(standard);
            Wait(()=>mai.Phase==2 && chu.Phase==2 && !mai.Owner && chu.Owner &&
                a[Bridge.Mai1]==dx && a[Bridge.ChuId]==standard,"solips CHU invite reaches DX");
            b.RequestAction(Bridge.Cancel);
            Wait(()=>mai.Current==0 && chu.Current==0,"solips reverse room closed");
        }
        static void TestLeave(Bridge a,Bridge b,Link mai,Link chu)
        {
            chu.UiBeat=Bridge.GetTickCount();
            Wait(()=>b[Bridge.UiBeat]==chu.UiBeat && b.Live,"exit card UI online");
            a.RequestAction(825);
            Wait(()=>b[Bridge.Stage]==2 && b[Bridge.ChuId]==2399 && !chu.Owner,"leave fixture");
            Check(panel(0,3,464,-1)==-1 && b[Bridge.Mode]==13 && panel(0,3,464,21)==-1 &&
                b[Bridge.Focus]==2399 && panel(0,3,2399,5)==5,"leave after native accept and difficulty");
            int room=chu.Current, req=b[Bridge.Request];
            Check(panel(1,1,464,-1)==-1 && b[Bridge.Mode]==0,"exit tile is song specific");
            Check(panel(1,3,2399,-1)==-1 && b[Bridge.Mode]==4,"game start retains ready hint");
            Check(panel(1,2,2399,-1)==-1 && b[Bridge.Mode]==15 && b[Bridge.Pos]==2,"exit tile visible by character");
            Check(panel(1,1,2399,2)==-1 && panel(1,1,2399,-1)==-1 &&
                b[Bridge.Mode]==15 && b[Bridge.Pos]==4 && b[Bridge.View]==10 && drawing(26)==1,
                "exit tile between matching and skill, both arrows enabled");
            chu.RefreshArt();
            Check(b[Bridge.Painted]==15 && b[Bridge.DrawId]==2399 && b[Bridge.Width]==420 &&
                b[Bridge.Height]==570,"leave artwork is a full native-size card");
            testMenuNotice(1);
            Check(panel(1,1,2399,5)==5 && b[Bridge.Mode]==0 && b[Bridge.Request]==req,"stock popup owns decide");
            testMenuNotice(0);
            Check(panel(1,1,2399,-1)==-1 && b[Bridge.Mode]==15 && panel(1,1,2399,2)==2 &&
                panel(1,0,2399,3)==-1 && panel(1,0,2399,3)==3 && b[Bridge.Request]==req,
                "browse exit from either side without leaving");
            Check(panel(1,3,2399,-1)==-1 && panel(1,3,2399,4)==-1,"ready before exit");
            Wait(()=>b[Bridge.Arm]==room && a[Bridge.Arm]==room,"ready remains locked");
            Check(panel(1,3,2399,2)==-1 && b[Bridge.Mode]==5,"exit cannot bypass ready");
            Thread.Sleep(205);
            Check(panel(1,3,2399,27)==-1,"unready before exit");
            Wait(()=>b[Bridge.Stage]==2 && a[Bridge.Stage]==2 && b[Bridge.Arm]==0 && a[Bridge.Arm]==0,
                "unready retains current invite");
            chu.UiBeat=Bridge.GetTickCount();
            Check(panel(1,3,2399,-1)==-1 && panel(1,0,2399,3)==-1 && panel(1,0,2399,-1)==-1 &&
                b[Bridge.Mode]==15 && chu.Current==room,"exit available again after unready");
            req=b[Bridge.Request];
            Check(panel(1,0,2399,5)==-1 && b[Bridge.Music]==Bridge.Cancel && b[Bridge.ForRoom]==room &&
                b[Bridge.Focus]==2399 && b[Bridge.Kind]==3 && b[Bridge.Mode]==0,"leave keeps song, selects native GAME START without triggering it");
            Wait(()=>mai.Current==0 && chu.Current==0 && b[Bridge.Stage]==1 && a[Bridge.Stage]==1,"guest leave clears only this room");
            Check(panel(1,3,2399,4)==-1 && panel(1,3,2399,77)==-1 && b[Bridge.Request]==req+1 &&
                b[Bridge.Arm]==0 && b[Bridge.Go]==0 && mai.Connected && chu.Connected,"held leave cannot launch or re-recruit");
            Check(panel(1,3,2399,-1)==-1 && panel(1,3,2399,4)==4 && b[Bridge.Request]==req+1 &&
                exercise(11,13)==13 && exercise(13,14)==14,"fresh native start plays solo with no gate");
            a.RequestAction(825);
            Wait(()=>b[Bridge.Stage]==2 && b[Bridge.Room]!=room && b[Bridge.ChuId]==2399,"new invite after solo");
            Check(panel(1,1,2399,2)==-1 && panel(1,1,2399,-1)==-1 && b[Bridge.Mode]==15,"focus exit before host withdrawal");
            a.RequestAction(Bridge.Cancel);
            Wait(()=>b[Bridge.Room]==0 && b[Bridge.Stage]==1,"host withdraw while on exit");
            Check(panel(1,1,2399,5)==-1 && panel(1,1,2399,5)==-1 && b[Bridge.Request]==req+1 &&
                panel(1,1,2399,-1)==-1 && b[Bridge.Mode]==1,"withdrawal cannot turn leave into a new offer");
            Check(drawing(23)==0,"exit keeps original slot data");
        }
        static void TestMenus(Bridge a,Bridge b,Link mai,Link chu)
        {
            chu.UiBeat=Bridge.GetTickCount();
            Wait(()=>b[Bridge.UiBeat]==chu.UiBeat && b.Live,"cabinet UI heartbeat");
            Check(panel(0,1,0,-1)==-1 && b[Bridge.Mode]==10,"empty notice at real matching");
            Check(panel(0,1,0,3)==3 && panel(0,6,2399,2)==2,"no invisible extra stop without invite");
            Check(panel(1,0,2399,-1)==-1 && b[Bridge.Mode]==1,"show additional menu item");
            Check(panel(1,0,2399,5)==5 && b[Bridge.Mode]==0,"yield before native confirmation");
            testMenuNotice(1);
            Check(panel(1,0,2399,-1)==-1 && b[Bridge.Mode]==0,"stock popup not covered");
            testMenuNotice(0);
            Check(panel(1,0,2399,-1)==-1 && b[Bridge.Mode]==1,"restore after notification");
            Check(panel(1,0,2399,3)==-1 && panel(1,0,2399,-1)==-1 && drawing(26)==1,"left arrow restored");
            Check(panel(1,0,2399,-1)==-1 && drawing(27)>0 && panel(1,0,2399,2)==-1,"keep left arrow across frames");
            Check(panel(1,1,2399,2)==-1 && panel(1,1,2399,2)==2,"native matching still reachable");
            a.RequestAction(825);
            Wait(()=>chu.Phase==2 && b[Bridge.ChuId]==2399 && b[Bridge.Owner]==0,"RAIKIRI 825 to 2399");
            Check(panel(0,3,464,-1)==-1 && b[Bridge.Mode]==13 && b[Bridge.NativeBar]==1,"automatic native invite while browsing");
            Check(panel(0,3,464,2)==-1 && panel(0,3,464,5)==-1 && b[Bridge.Focus]==464,"old keys cannot change selection during dialog");
            Check(panel(0,3,464,22)==-1 && b[Bridge.NativeBar]==0 && b[Bridge.Focus]==464,"blue cancel preserves focus");
            Wait(()=>mai.Current==0 && chu.Current==0,"declined invitation cleared");
            a.RequestAction(825);
            Wait(()=>chu.Phase==2 && b[Bridge.ChuId]==2399,"second invitation");
            promptUnavailable(1);
            Check(panel(0,1,0,-1)==-1 && b[Bridge.Mode]==8 && b[Bridge.NativeBar]==1,"image fallback retains native keys");
            chu.RefreshArt();
            Check(b[Bridge.Painted]==8 && b[Bridge.Width]==1024 && b[Bridge.Height]==640,"fallback full panel");
            promptUnavailable(0);
            a.RequestAction(Bridge.Cancel);
            Wait(()=>mai.Current==0 && chu.Current==0,"invite revoked while dialog active");
            Check(panel(0,1,0,-1)==-1 && b[Bridge.Mode]==10 && b[Bridge.NativeBar]==0,"clear panel and restore keys");
            a.RequestAction(825);
            Wait(()=>chu.Phase==2 && b[Bridge.ChuId]==2399,"another invitation");
            Check(panel(0,1,0,-1)==-1 && b[Bridge.Mode]==13,"invite over original matching");
            chu.RefreshArt();
            Check(b[Bridge.Painted]==13 && b[Bridge.DrawId]==2399 && b[Bridge.Width]>0,"native invite header drawn");
            Check(panel(0,1,0,21)==-1 && b[Bridge.Focus]==2399 && b[Bridge.View]==2 && b[Bridge.NativeBar]==0,"red confirm resolves local song");
            Check(drawing(18)>0 && b[Bridge.Mode]==9,"song confirmation");
            Check(panel(0,3,2399,5)==5,"native difficulty confirm passthrough");
            Check(panel(1,3,464,4)==4 && b[Bridge.View]==9,"unrelated track does not join");
            Check(panel(1,3,2399,-1)==-1 && b[Bridge.Mode]==4,"guest ready prompt");
            Check(panel(1,3,2399,4)==-1,"native start becomes ready");
            Wait(()=>mai.Phase==3 && a[Bridge.Arm]!=0,"maimai host sees ready");
            Check(panel(1,3,2399,-1)==-1 && b[Bridge.Go]==0,"guest waits for host");
            Check(b[Bridge.Mode]==5 && b[Bridge.Pos]==4,"ready modal in center");
            int reserved=mai.Current;
            Check(panel(1,3,2399,2)==-1 && panel(1,3,2399,3)==-1 && b[Bridge.Arm]==reserved,"arrows locked");
            Check(drawing(28)>0,"native guest cancel remains across frames");
            Thread.Sleep(205);
            Check(b[Bridge.NativeBar]==1 && panel(1,3,2399,27)==-1 && b[Bridge.Mode]==4 && b[Bridge.NativeBar]==0,"whole red bar removes OK");
            Wait(()=>mai.Phase==2 && chu.Phase==2 && a[Bridge.Arm]==0 && b[Bridge.Arm]==0,"unready disarms both");
            Check(mai.Current==reserved && chu.Current==reserved && panel(1,3,2399,2)==2,"same room unlocked");
            a.RequestAction(Bridge.Start);
            Thread.Sleep(210);
            Check(panel(1,3,2399,4)==-1 && panel(1,3,2399,4)==-1,"one join for held decide");
            Wait(()=>mai.Phase==3 && b[Bridge.Arm]==reserved,"ready again");
            Check(a[Bridge.Go]==0 && b[Bridge.Go]==0,"no stale start");
            a.RequestAction(Bridge.Start);
            Wait(()=>b[Bridge.Go]==mai.Current && mai.Current!=0,"forward go");
            Check(panel(1,3,2399,-1)==4,"native guest auto start");
            int old=mai.Current;
            a.RequestAction(Bridge.Cancel);
            chu.UiBeat=Bridge.GetTickCount();
            Wait(()=>mai.Current==0 && chu.Current==0 && b[Bridge.Stage]==1 && a[Bridge.Stage]==1 &&
                 b[Bridge.UiBeat]==chu.UiBeat && b.Live,"clear before reverse");
            Check(panel(1,1,2399,2)==-1 && panel(1,1,2399,4)==-1,"CHU cabinet invites");
            Check(b[Bridge.SlideFrom]==3 && b[Bridge.SlideTo]==4 && drawing(25)>0,"virtual menu plays native timeline");
            Check(drawing(12)==0 && drawing(13)==7 && drawing(14)==1 && b[Bridge.Mode]==2 && drawing(26)==0,"recruit between matching and character");
            Wait(()=>mai.Phase==2 && chu.Phase==2 && chu.Owner && !mai.Owner && a[Bridge.Mai1]==825,"reverse mapped room");
            Check(panel(1,1,2399,4)==-1 && b[Bridge.Music]==2399,"held confirm cannot cancel");
            Check(panel(1,1,2399,2)==-1 && panel(1,1,2399,3)==-1 && b[Bridge.Mode]==2 && b[Bridge.Music]==2399,"horizontal inputs locked during recruitment");
            Check(panel(1,1,2399,5)==-1 && b[Bridge.Music]==Bridge.Cancel,"second decide cancels recruitment");
            Wait(()=>mai.Current==0 && chu.Current==0 && b[Bridge.Stage]==1 && b.Live,"recruitment cancelled for both");
            Check(panel(1,1,2399,-1)==-1 && b[Bridge.Mode]==1 && drawing(26)==1,"card returns to idle");
            Check(panel(1,1,2399,4)==-1,"host advertises again");
            Wait(()=>mai.Phase==2 && chu.Phase==2 && chu.Owner,"second reverse mapped room");
            a[Bridge.ForRoom]=old;a[Bridge.Music]=Bridge.Join;a[Bridge.Request]++;
            Thread.Sleep(100);
            Check(a[Bridge.Arm]==0 && b[Bridge.Go]==0,"reject stale room ready");
            a.RequestAction(Bridge.Join);
            Wait(()=>a[Bridge.Arm]!=0 && a[Bridge.Arm]==b[Bridge.Arm] && b[Bridge.Stage]==3,"reverse armed");
            Check(panel(1,1,2399,-1)==-1 && b[Bridge.Mode]==3,"host sees OK");
            a.RequestAction(Bridge.Unready);
            Wait(()=>b[Bridge.Arm]==0 && chu.Phase==2 && mai.Phase==2,"reverse unready");
            Check(panel(1,1,2399,-1)==-1 && b[Bridge.Mode]==2,"host sees unready");
            a.RequestAction(Bridge.Join);
            Wait(()=>b[Bridge.Stage]==3 && a[Bridge.Arm]==b[Bridge.Arm],"reverse rejoin");
            Check(panel(1,1,2399,5)==-1,"CHU host confirms");
            Wait(()=>a[Bridge.Go]!=0 && a[Bridge.Go]==b[Bridge.Go],"reverse start delivered");
            Check(panel(1,1,2399,-1)==4 && b[Bridge.View]==0,"host selects native Start");
            Check(drawing(23)==0,"no carousel data mutation");
            b.RequestAction(Bridge.Cancel);
            Wait(()=>mai.Current==0 && chu.Current==0 && a[Bridge.Go]==0 && b[Bridge.Go]==0,"reverse cancel clears both");
            // An UNREADY may cross a host START in flight. A guest that already saw
            // the start must follow it. Otherwise both stay in the same open room.
            a.RequestAction(825);
            Wait(()=>mai.Phase==2 && chu.Phase==2,"race fixture");
            b.RequestAction(Bridge.Join);
            Wait(()=>mai.Phase==3 && chu.Phase==3,"race armed");
            int raceTag=mai.Current;
            a.RequestAction(Bridge.Start);
            b.RequestAction(Bridge.Unready);
            Wait(()=>(a[Bridge.Go]==raceTag && b[Bridge.Go]==raceTag) ||
                (mai.Phase==2 && chu.Phase==2 && a[Bridge.Go]==0 && b[Bridge.Go]==0),"concurrent start and unready agree");
            Check(mai.Current==raceTag && chu.Current==raceTag,"race preserves room");
            a.RequestAction(Bridge.Cancel);
            Wait(()=>mai.Current==0 && chu.Current==0,"race cleared");
            chu.UiBeat=Bridge.GetTickCount()-2000;
            Wait(()=>b[Bridge.UiBeat]==chu.UiBeat,"stale UI test");
            Check(panel(1,1,2399,2)==2,"no hidden menu with stale launcher");
        }
        [DllImport("Mainithm.Chu.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int chumod_init(IntPtr api,IntPtr cfg);
        static void Check(bool ok,string message)
        {
            if(!ok)throw new Exception(message);
            Console.WriteLine("PASS "+message);
        }
        static void Wait(Func<bool> predicate,string message,int ms=5000)
        {
            long until=Clock.Now+ms*1000L;
            while(!predicate() && Clock.Now<until)Thread.Sleep(5);
            Check(predicate(),message);
        }
        static int FreePort()
        {
            var server=new TcpListener(IPAddress.Loopback,0);
            server.Start();
            int port=((IPEndPoint)server.LocalEndpoint).Port;
            server.Stop();
            return port;
        }
        static void Devices(Bridge a,Bridge b)
        {
            a[Bridge.Pid]=b[Bridge.Pid]=Process.GetCurrentProcess().Id;
            a[Bridge.Plugin]=b[Bridge.Plugin]=2;
        }
        static void Log(string s){Console.WriteLine(s);}
        static void TestNative(Bridge b)
        {
            Check(chumod_init(IntPtr.Zero,IntPtr.Zero)==1,"x86 production DLL rejects wrong process");
            Check(exercise(11,13)==13 && exercise(13,14)==14,"unarmed solo");
            b[Bridge.Stage]=3;b[Bridge.Beat]=Bridge.GetTickCount();b[Bridge.Arm]=4;
            Check(exercise(11,12)==12 && exercise(13,14)==14 && b[Bridge.Result]==3,"party bypass");
            b[Bridge.Arm]=5;
            Check(exercise(11,13)==13 && exercise(13,14)==-1 && b[Bridge.Ready]==5,"armed hold");
            b[Bridge.Beat]=Bridge.GetTickCount()-2000;
            Check(exercise(13,14)==14 && b[Bridge.Result]==1,"stale heartbeat");
            b.Clear();
        }
        static void TestRound()
        {
            var c=new Clock();
            for(int i=0;i<8;i++) c.Sample(500,10600,10620,720);
            c.Sample(0,500000,500100,1000000);
            Check(c.Locked && c.Offset==10000 && c.Rtt==200,"clock outlier rejection");
            int port=FreePort();
            using(var a=new Bridge(true,"_Test"))
            using(var b=new Bridge(false,"_Test"))
            {
                TestNative(b);
                Devices(a,b);
                using(var host=new Link(true,"127.0.0.1","12345678",Log,"_Test",port))
                {
                    using(var wrong=new Link(false,"127.0.0.1","00000000",Log,"_Test",port))
                    {
                        Thread.Sleep(550);
                        Check(!wrong.Connected && !host.Connected,"wrong code");
                    }
                    using(var guest=new Link(false,"127.0.0.1","12345678",Log,"_Test",port))
                    {
                        Wait(()=>host.Connected && guest.Connected,"loopback");
                        host.Invite(0,true);
                        Wait(()=>guest.Phase==2,"invitation");
                        guest.Join();
                        Wait(()=>host.Completed==1 && guest.Completed==1,"simulation");
                        Check(a[Bridge.Arm]==0 && b[Bridge.Arm]==0,"simulation isolates plugins");
                        Wait(()=>host.Current==0 && guest.Current==0,"reset after simulation");
                        TestMenus(a,b,host,guest);
                        TestLeave(a,b,host,guest);
                        TestSolips(a,b,host,guest);
                        a.RequestAction(736);
                        Wait(()=>a[Bridge.CutId]==736 && host.Phase==5,"World Vanquisher blocked in maimai");
                        b.RequestAction(3067);
                        Wait(()=>b[Bridge.CutId]==3067 && guest.Phase==5,"A102 edited version blocked in CHU");
                        Check(a[Bridge.Room]==0 && b[Bridge.Room]==0 && a[Bridge.Arm]==0 && b[Bridge.Arm]==0,"audio rejection stays outside room");
                        host.Invite(12056,false);guest.Invite(464,false);
                        Wait(()=>a[Bridge.CutId]==12056 && b[Bridge.CutId]==464,"both directions reject incompatible recordings");
                        int song=Song.Find(11683).A;
                        host.Invite(song,false);
                        Wait(()=>guest.Phase==2,"song received");
                        guest.Abort();
                        Wait(()=>host.Current==0 && guest.Current==0,"remote cancel");
                        a[Bridge.Music]=song;a[Bridge.Request]++;
                        Wait(()=>guest.Phase==2,"menu request");
                        guest.Join();
                        Wait(()=>a[Bridge.Arm]!=0 && a[Bridge.Arm]==b[Bridge.Arm],"both games armed");
                        int tag=a[Bridge.Arm];
                        Check(exercise(11,13)==13 && exercise(13,14)==-1,"native ReadyGo held");
                        Thread.Sleep(200);
                        Check(b[Bridge.Commit]==0 && a[Bridge.Commit]==0,"no early commit");
                        a[Bridge.Ready]=tag;
                        Thread.Sleep(175);
                        Check(a[Bridge.Commit]==0 && b[Bridge.Commit]==0,"no release without explicit host start");
                        host.StartTrack();
                        Wait(()=>a[Bridge.Commit]==tag && b[Bridge.Commit]==tag,"two-phase scheduled release");
                        long ta=Clock.Us(a.Read64(Bridge.Target)),tb=Clock.Us(b.Read64(Bridge.Target));
                        Check(Math.Abs(tb-ta-100000)<10000 && ta>Clock.Now,"100 ms baseline");
                        while(Clock.Now<ta) Thread.Sleep(1);
                        a.Put64(Bridge.Actual,Bridge.Counter);a[Bridge.Result]=0;a[Bridge.Done]=tag;
                        WaitGate(tb);
                        exercise(14,15);
                        Check(b[Bridge.Done]==tag && b[Bridge.AudioTag]==tag && b[Bridge.Result]==0,"native released, marker written");
                        Wait(()=>host.Completed==2 && guest.Completed==2,"completed live bridge cycle");
                        Wait(()=>host.Current==0 && guest.Current==0,"second reset");
                        guest.Invite(258,false);
                        Wait(()=>host.Phase==2 && guest.Owner,"TiamaT reverse");
                        host.Join();
                        Wait(()=>guest.Phase==3 && a[Bridge.Arm]!=0 && a[Bridge.Arm]==b[Bridge.Arm],"tail-only version joins");
                        int tail=a[Bridge.Arm];
                        Check(exercise(11,13)==13 && exercise(13,14)==-1,"tail-only native ReadyGo held");
                        a[Bridge.Ready]=tail;
                        guest.StartTrack();
                        Wait(()=>a[Bridge.Commit]==tail && b[Bridge.Commit]==tail,"TiamaT scheduled");
                        ta=Clock.Us(a.Read64(Bridge.Target)); tb=Clock.Us(b.Read64(Bridge.Target));
                        Check(Math.Abs(tb-ta-100000)<12000 && ta>Clock.Now,"TiamaT uses only the 100 ms baseline");
                        while(Clock.Now<ta) Thread.Sleep(1);
                        a.Put64(Bridge.Actual,Bridge.Counter);a[Bridge.Result]=0;a[Bridge.Done]=tail;
                        WaitGate(tb);
                        exercise(14,15);
                        Check(b[Bridge.Done]==tail && b[Bridge.Result]==0,"tail-only native release");
                        Wait(()=>host.Completed==3 && guest.Completed==3,"tail-only release");
                        Wait(()=>host.Current==0 && guest.Current==0,"tail-only reset");
                        host.Invite(song,false);
                        Wait(()=>guest.Phase==2,"next round");
                        guest.Join();
                        Wait(()=>a[Bridge.Arm]!=0 && b[Bridge.Arm]!=0,"next arm");
                        a[Bridge.Result]=2;a[Bridge.Done]=a[Bridge.Arm];
                        Wait(()=>host.Current==0 && guest.Current==0 && b[Bridge.Arm]==0,"wrong song cancels");
                        host.Invite(song,false);
                        Wait(()=>guest.Phase==2,"new invitation");
                        guest.Join();
                        Wait(()=>a[Bridge.Arm]!=0 && b[Bridge.Arm]!=0,"last arm");
                    }
                    Wait(()=>!host.Connected && a[Bridge.Arm]==0,"disconnect clears arm");
                }
            }
        }
        static void WaitGate(long target)
        {
            while(exercise(13,14)==-1 && Clock.Now<target+300000) Thread.Sleep(1);
            Check(Clock.Now>=target,"native clock deadline");
        }
        static void TestInstaller()
        {
            string root=Path.Combine(Path.GetTempPath(),"Mainithm-Sandbox-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root,"mods"));
            File.WriteAllText(Path.Combine(root,"chusanApp.exe"),"test");
            string file=Path.Combine(root,"mods","Mainithm.Chu.dll");
            File.WriteAllText(file,"foreign");
            bool blocked=false;
            try{Package.Install(root,false,true);}catch(IOException){blocked=true;}
            Check(blocked && File.ReadAllText(file)=="foreign","preserve foreign DLL");
            File.WriteAllBytes(file,Package.Resource("Mainithm.Chu.dll"));
            Package.Install(root,false,true);
            Check(!File.Exists(file),"remove own DLL only");
            File.Delete(Path.Combine(root,"chusanApp.exe"));
            Directory.Delete(Path.Combine(root,"mods"));Directory.Delete(root);
        }
        static void Upgrade(string oldExe,string mai,string chu)
        {
            var old=System.Reflection.Assembly.Load(File.ReadAllBytes(oldExe));
            foreach(bool isMai in new[]{true,false})
            {
                string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"upgrade-"+Guid.NewGuid().ToString("N"));
                string src=isMai?mai:chu;
                string entry=isMai?"Sinmai.exe":"chusanApp.exe";
                string name=isMai?"Mainithm.Mai.dll":"Mainithm.Chu.dll";
                string file=Path.Combine(dir,"Mods",name);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                string[] need=isMai?new[]{entry,@"Sinmai_Data\Managed\Assembly-CSharp.dll",@"MelonLoader\net35\0Harmony.dll",@"MelonLoader\net35\MelonLoader.dll"}:
                    new[]{entry,"AppleChu.toml","winhttp.dll"};
                foreach(var f in need)
                {
                    string path=Path.Combine(dir,f);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    if(f=="AppleChu.toml") File.WriteAllText(path,"# test");
                    else File.Copy(Path.Combine(src,f),path);
                }
                using(var s=old.GetManifestResourceStream(name))
                using(var dest=File.Create(file)) s.CopyTo(dest);
                byte[] previous=File.ReadAllBytes(file);
                Package.Install(dir,isMai,false);
                Check(File.ReadAllBytes(file).SequenceEqual(Package.Resource(name)),"upgrade "+name);
                string backup=Directory.GetFiles(Path.GetDirectoryName(file),"*.bak").Single();
                Check(File.ReadAllBytes(backup).SequenceEqual(previous),"backup "+name);
                Package.Install(dir,isMai,true);
                Check(!File.Exists(file) && File.Exists(backup),"uninstall with backup "+name);
                File.Delete(backup);
                foreach(var f in need) File.Delete(Path.Combine(dir,f));
                foreach(var sub in Directory.GetDirectories(dir,"*",SearchOption.AllDirectories).OrderByDescending(x=>x.Length))
                    Directory.Delete(sub);
                Directory.Delete(dir);
            }
        }
        [STAThread] static int Main(string[] args)
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                if(args.Length==1 && args[0]=="admin"){PhoneChecks.Management();return 0;}
                if(args.Length==1 && args[0]=="style"){Application.EnableVisualStyles();StyleChecks.Run();return 0;}
                if(args.Length==1 && args[0]=="draw") { Draw.Run();return 0; }
                if(args.Length==4 && args[0]=="upgrade") { Upgrade(args[1],args[2],args[3]);return 0; }
                if((args.Length==4 || args.Length==5) && args[0]=="library"){
                    Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                    MainWindow.CheckLocalData(args[1],args[2],args[3],args.Length==5?Int32.Parse(args[4]):144);return 0;
                }
                if(args.Length==1 && args[0]=="diagnostics"){
                    Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                    MainWindow.CheckDiagnostics(true);return 0;
                }
                if(args.Length==1 && args[0]=="motion"){MainWindow.CheckMotionWindow();return 0;}
                if(args.Length==1 && args[0]=="dashboard"){
                    Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                    MainWindow.CheckDashboard(true);return 0;
                }
                bool headless=args.Length==1 && args[0]=="headless";
                if(!headless && args.Length!=0) {foreach(string file in args) VerifySelect(file);return 0;}
                for(int mode=1;mode<=15;mode++)
                using(var bitmap=CabinetArt.Render(mode,"雷切-RAIKIRI-"))
                {
                    Check(bitmap.Width<=1024 && bitmap.Height<=640 && bitmap.GetPixel(30,30).A>0,"sprite "+mode);
                    bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"panel"+mode+".png"));
                }
                Check(Song.ByTitle("solips")==Song.Find(11379) && Song.ByTitle("  SØLIPS ")==Song.FromChu(2477) &&
                      Song.ByTitle("ＳＯＬＩＰＳ")==Song.Find(11379) && Song.ByTitle("solips")==Song.ByTitle("sølips") &&
                      Song.ByTitle("solips-different")==null,"plain, original and full-width solips search");
                Check(Song.Find(736).Blocked && Song.FromChu(464).Blocked && Song.Find(12056).Blocked &&
                      Song.FromChu(3067).Blocked && Song.Find(852).Audio=="tail",
                      "mid-song cuts vs TiamaT trailing extension");
                Check(!Song.Find(366).Blocked && Song.Find(366)==Song.Find(10366) && Song.FromChu(3081)==Song.Find(366) &&
                      Song.FromChu(3083)==Song.Find(11823) && Song.FromChu(3080)==Song.Find(11683) && !Song.Find(11683).Blocked &&
                      !Song.Find(11823).Blocked && !Song.Find(11379).Blocked,"A112 and solips compatibility");
                Check(Link.ClampTrim(-2050)==-2000 && Link.ClampTrim(2500)==2000 &&
                      Link.ClampTrim(25)==25,"cabinet compensation only");
                Check(Song.List.Count>500 && Song.Find(736).Chu==464 && Song.Find(592).Chu==326,"catalog");
                Check(Song.List.All(x=>x.A>0 && x.B>0 && x.Chu>0 && Song.Find(x.A)==x &&
                    Song.Find(x.B)==x && Song.FromChu(x.Chu)==x),"catalog IDs round-trip for both games");
                TestRound();TestInstaller();
                CatalogChecks.Run();AliasChecks.Run();PeerChecks.Run();PhoneChecks.Run();PhoneChecks.Management();ChuPhoneChecks.Run();
                SkinBookChecks.Run();
                if(headless){StyleChecks.CheckBuiltins();return 0;}
                Application.EnableVisualStyles();
                MainWindow.CheckDashboard(false);
                MainWindow.CheckDiagnostics(false);
                StyleChecks.Run();
                using(var form=new MainWindow())
                using(var bmp=new Bitmap(form.Width,form.Height))
                {
                    form.ShowInTaskbar=false; form.Opacity=0; form.Show(); form.PerformLayout(); Application.DoEvents();
                    form.DrawToBitmap(bmp,new Rectangle(0,0,bmp.Width,bmp.Height));
                    bmp.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"gui.png"));
                    Check(form.Text.Contains(BuildVersion.Number),"visible launcher version");
                    var role=(ComboBox)form.Controls.Find("role",true).Single();
                    var mode=(ComboBox)form.Controls.Find("mode",true).Single();
                    var action=(Button)form.Controls.Find("action",true).Single();
                    var home=(Panel)form.Controls.Find("pageHome",true).Single();
                    var track=(Label)form.Controls.Find("track",true).Single();
                    Check(home.Visible && role.Visible && mode.Visible && !action.Visible &&
                        !form.Controls.Find("sim",true).Single().Visible,"launcher home and developer tools separated");
                    Check(role.Items.Count==2 && mode.Items.Count==2,"independent game and network choices");
                    role.SelectedIndex=1;
                    mode.SelectedIndex=0;
                    Application.DoEvents();
                    form.DrawToBitmap(bmp,new Rectangle(0,0,bmp.Width,bmp.Height));
                    bmp.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"guest.png"));
                    Check(role.SelectedIndex==1 && mode.SelectedIndex==0 && action.Text.Contains("发起招募"),"CHU host UI");
                    role.SelectedIndex=0;
                    mode.SelectedIndex=1;
                    Check(role.SelectedIndex==0 && mode.SelectedIndex==1 && track.Left>0,"Mai client UI");
                    foreach(string key in new[]{"Local","Library","Phone","Dev","Home"}) {
                        ((Button)form.Controls.Find("nav"+key,true).Single()).PerformClick();
                        Application.DoEvents();
                        Check(action.Visible==(key=="Library") && form.Controls.Find("page"+key,true).Single().Visible,"navigation "+key);
                    }
                }
                return 0;
            }
            catch(Exception ex){Console.WriteLine(ex);return 1;}
        }
    }
}
