using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Mainithm
{
    internal static class PeerChecks
    {
        static void Check(bool ok,string name)
        {
            if(!ok)throw new Exception("Peer test: "+name);
            Console.WriteLine("PASS "+name);
        }
        static void Wait(Func<bool> predicate,string name)
        {
            long end=Clock.Now+6500000;
            bool passed=predicate();
            while(!passed && Clock.Now<end){Thread.Sleep(5);passed=predicate();}
            Check(passed,name);
        }
        static int FreePort()
        {
            var l=new TcpListener(IPAddress.Loopback,0);
            l.Start();
            try{return ((IPEndPoint)l.LocalEndpoint).Port;}
            finally{l.Stop();}
        }
        static Catalog Demo(bool mai,bool includeExtra)
        {
            var songs=new[]{
                new CatalogTrack(mai?736:464,"World Vanquisher","void"),
                new CatalogTrack(mai?852:258,"TiamaT:F minor","xi"),
                new CatalogTrack(mai?19543:4159,"Mainithm fixture","Test Artist"),
                new CatalogTrack(mai?825:2399,"雷切-RAIKIRI-","kanone")
            };
            return new Catalog(mai,songs.Take(includeExtra?4:3).ToArray());
        }
        static void Trace(string message){Console.WriteLine("Peer "+message);}
#if PEER_STANDALONE
        static int Main()
        {
            try {Run();return 0;}
            catch(Exception e){Console.WriteLine(e);return 1;}
        }
#endif
        internal static void Run()
        {
            string suffix="_PeerTest"+Guid.NewGuid().ToString("N");
            const string ip="127.0.0.1",pin="12345678";
            int port=FreePort();
            using(var maiBus=new Bridge(true,suffix))
            using(var chuBus=new Bridge(false,suffix))
            using(var host=new Link(false,true,ip,pin,Trace,Demo(false,false),suffix,port))
            {
                using(var pid=Process.GetCurrentProcess())
                    maiBus[Bridge.Pid]=chuBus[Bridge.Pid]=pid.Id;
                maiBus[Bridge.Plugin]=chuBus[Bridge.Plugin]=2;
                using(var rejected=new ManualResetEvent(false))
                using(var same=new Link(false,false,ip,pin,s=>{if(s.Contains("同一款游戏"))rejected.Set();},
                                        null,suffix+"Same",port))
                    Check(rejected.WaitOne(4500) && !host.Connected && !same.Connected,"same game pair rejected before sync");
                int revision=0;
                bool changed;
                using(var guest=new Link(true,false,ip,pin,Trace,Demo(true,true),suffix,port))
                {
                    Wait(()=>host.Connected && guest.Connected && host.Phase==1 && guest.Phase==1,
                         "CHUNITHM listener + maimai client connected");
                    Check(host.Listening && !guest.Listening && host.Match.Shared.Length==2 &&
                          host.Match.NewSongs.Length==1 && guest.Match.NewSongs.Length==1 &&
                          host.RemoteCatalog.Mai && !guest.RemoteCatalog.Mai,
                          "paired game manifests and new song");
                    int[] ids=maiBus.ReadAvailability(ref revision,out changed);
                    Check(changed && ids.SequenceEqual(new[]{852}),"policy excludes cut, unavailable and unconfirmed songs");
                    guest.Invite(825,false);
                    Wait(()=>guest.Phase==5 && host.Current==0,"older CHU missing song rejected");
                    guest.AllowNew(true);
                    host.Invite(4159,false);
                    Wait(()=>host.Phase==5 && !guest.NewEnabled && guest.Current==0,"unconfirmed bidirectional trial blocked");
                    host.AllowNew(true);
                    Wait(()=>host.NewEnabled && guest.NewEnabled,"listener temporarily enables trial songs");
                    ids=maiBus.ReadAvailability(ref revision,out changed);
                    Check(changed && ids.SequenceEqual(new[]{852,19543}),"dynamic maimai availability excludes blocked songs");
                    var prior=host.RemoteCatalog;
                    host.SetCatalog(Demo(false,false));
                    // Await the freshly published availability revision, even when the
                    // effective set of routes did not change.
                    Wait(()=>{maiBus.ReadAvailability(ref revision,out changed);return changed;},"identical host scan completed");
                    Check(host.NewEnabled && guest.NewEnabled && host.RemoteCatalog==prior,"host rescan keeps permission");
                    guest.SetCatalog(Demo(true,true));
                    Wait(()=>{maiBus.ReadAvailability(ref revision,out changed);return changed;},"identical client scan completed");
                    Check(host.NewEnabled && guest.NewEnabled,"client rescan keeps permission");
                    host.Invite(464,false);
                    Wait(()=>chuBus[Bridge.CutId]==464 && host.Current==0 && guest.Current==0,
                         "temporary access cannot override cuts");
                    host.InviteManual(4159);
                    Wait(()=>guest.Phase==2 && host.Owner && !guest.Owner &&
                          maiBus[Bridge.Mai1]==19543 && chuBus[Bridge.ChuId]==4159,
                          "CHU listener initiates trial track");
                    int trial=host.Current;
                    Check(chuBus[Bridge.ManualRoom]==trial && maiBus[Bridge.ManualRoom]==trial,"manual room from listener");
                    guest.Join();
                    Wait(()=>host.Phase==3 && guest.Phase==3 && maiBus[Bridge.Arm]==trial,"trial track ready");
                    guest.SetCatalog(Demo(true,false));
                    Thread.Sleep(140);
                    Check(host.Current==trial && guest.Current==trial && host.NewEnabled,"rescan deferred while room active");
                    guest.Abort();
                    Wait(()=>host.Current==0 && guest.Current==0 && !host.NewEnabled && !guest.NewEnabled &&
                         host.RemoteCatalog.Tracks.Length==3,"client rescan removes expired trial permissions");
                    guest.Trim=85;host.Trim=-2000;
                    guest.InviteManual(852);
                    Wait(()=>host.Phase==2 && guest.Owner && !host.Owner && chuBus[Bridge.ChuId]==258,
                         "maimai client recruits by maimai ID");
                    Check(maiBus[Bridge.ManualRoom]==host.Current && chuBus[Bridge.ManualRoom]==host.Current,"manual room from client");
                    host.Join();
                    Wait(()=>guest.Phase==3 && host.Current!=0 && chuBus[Bridge.Arm]==host.Current &&
                        maiBus[Bridge.Arm]==host.Current,"CHU listener accepts as song guest");
                    int tag=host.Current;
                    maiBus[Bridge.Ready]=chuBus[Bridge.Ready]=tag;
                    guest.StartTrack();
                    Wait(()=>maiBus[Bridge.Commit]==tag && chuBus[Bridge.Commit]==tag,"reversed scheduler commits");
                    long a=Clock.Us(maiBus.Read64(Bridge.Target)),b=Clock.Us(chuBus.Read64(Bridge.Target));
                    Check(a>Clock.Now && Math.Abs(b-a-15000)<10000,"maimai 85 ms trim against 100 ms baseline, no song shift");
                    while(Clock.Now<a) Thread.Sleep(1);
                    maiBus.Put64(Bridge.Actual,Bridge.Counter);maiBus[Bridge.Done]=tag;
                    while(Clock.Now<b) Thread.Sleep(1);
                    chuBus.Put64(Bridge.Actual,Bridge.Counter);chuBus[Bridge.Done]=tag;
                    Wait(()=>host.Completed==1 && guest.Completed==1 && host.Current==0 && guest.Current==0,
                         "CHU listener completed and reset round");
                    guest.Invite(0,true);
                    Wait(()=>host.Simulating && guest.Owner,"client simulation accepted");
                    host.Join();
                    Wait(()=>host.Completed==2 && guest.Completed==2,"client simulation completed");
                }
                Wait(()=>!host.Connected && host.Match==null,"disconnect forgets paired catalog");
                var restored=maiBus.ReadAvailability(ref revision,out changed);
                Check(changed && restored==null,"disconnect restores built-in maimai policy");
            }
        }
    }
}

