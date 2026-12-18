using System;
using System.Threading;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        // Hidden TEST_HOST window. Neither real adapters nor listeners are used.
        internal static void CheckAdapters()
        {
            using(var f=new MainWindow())
            using(var release=new ManualResetEventSlim(false)){
                const string first="10.1.0.2",saved="192.168.2.17",loop="127.0.0.1",peer="10.1.0.88";
                string[] next={first,saved,"192.0.2.1",loop};
                int ui=Thread.CurrentThread.ManagedThreadId,worker=0,calls=0,starts=0;
                string started="";
                f.readTestAdapters=delegate{
                    Interlocked.Increment(ref calls);
                    worker=Thread.CurrentThread.ManagedThreadId;
                    if(!release.Wait(5000))throw new TimeoutException("Adapter read blocked");
                    return next;
                };
                f.startTestPhone=address=>{
                    if(Thread.CurrentThread.ManagedThreadId!=ui)throw new Exception("Worker changed UI state");
                    starts++;started=address;
                };
                Action complete=delegate{
                    if(f.adapterRead==null || !f.adapterRead.Wait(5000))throw new TimeoutException("Adapter task");
                    f.PollAdapters();
                };
                f.ips=new string[0];
                f.mode.SelectedIndex=0;
                f.listenAddress=saved;
                f.SetAddress();
                f.admin.SetStartup(true,saved);
                f.SetPhoneAddresses();f.RefreshState();
                if(f.connect.Enabled || f.webToggle.Enabled)throw new Exception("Pending adapter treated as loopback");
                f.AutoStartPhone();
                var read=f.adapterRead;
                f.RefreshAdapters();f.PollAdapters();
                if(read==null || f.adapterRead!=read)throw new Exception("Duplicate adapter read");
                f.mode.SelectedIndex=1;f.ip.Text=peer;f.pin.Text="12345678";
                release.Set();complete();
                if(worker==ui || calls!=1 || started!=saved || starts!=1 || f.webIp.Items.Count!=3 ||
                    f.ip.Text!=peer || f.pin.Text!="12345678")throw new Exception("Late scan overwrote client input");
                f.mode.SelectedIndex=0;
                if(f.ip.Text!=saved)throw new Exception("Lost saved listener");
                next=new[]{saved,first,loop};
                f.RefreshAdapters();
                f.ip.SelectedIndex=f.ip.Items.IndexOf(first);
                f.webIp.SelectedIndex=f.webIp.Items.IndexOf(first);
                complete();
                if(f.ip.Text!=first || f.webIp.Text!=first || f.admin.Adapter!=first)
                    throw new Exception("Adapter refresh replaced a newer selection");
                f.mode.SelectedIndex=1;
                if(f.ip.Text!=peer)throw new Exception("Lost saved client");
                f.admin.SetStartup(true,saved);
                next=new[]{first,loop};
                f.AutoStartPhone();complete();f.AutoStartPhone();
                if(!f.waitingForAdapter || !f.adapterMissing || f.admin.Adapter!=saved ||
                    f.adapterRead!=null || starts!=1)throw new Exception("DHCP fallback or premature retry");
                next=new[]{first,saved,loop};f.lastAdapterPoll=unchecked(f.lastAdapterPoll-10001);
                f.AutoStartPhone();complete();
                if(starts!=2 || started!=saved || f.waitingForAdapter)throw new Exception("DHCP recovery");
                next=new[]{loop};f.admin.SetStartup(true,"");
                f.AutoStartPhone();complete();
                if(starts!=2 || !f.waitingForAdapter)throw new Exception("Implicit loopback startup");
                f.admin.SetStartup(true,loop);f.lastAdapterPoll=unchecked(f.lastAdapterPoll-10001);
                f.AutoStartPhone();complete();
                if(starts!=3 || started!=loop)throw new Exception("Explicit loopback startup");
                f.AutoStartPhone();f.admin.SetStartup(false,loop);complete();
                if(starts!=3 || f.waitingForAdapter)throw new Exception("Disabled while reading adapters");
                f.admin.SetStartup(true,loop);f.AutoStartPhone();f.closing=true;complete();
                if(starts!=3 || f.phone!=null)throw new Exception("Late startup after shutdown");
            }
            Console.WriteLine("PASS shared background adapter lookup, saved addresses, late edits, DHCP, shutdown");
        }
    }
}
