using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Linq;
using System.Text;
using System.Threading;

namespace Mainithm
{
    internal static class PhoneChecks
    {
        static void Check(bool ok,string test){
            if(!ok)throw new Exception("Phone: "+test);
            Console.WriteLine("PASS phone "+test);
        }
        static void Wait(Bridge bus,Func<bool> done,string test){
            for(int k=0;k<180;k++){
                bus[Bridge.GameBeat]=Bridge.GetTickCount();
                if(done()){Check(true,test);return;}
                Thread.Sleep(15);
            }
            Check(false,test);
        }
        static string Request(PhoneHost host,string path,string form=null,int code=200,char user='a',string origin=null,string admin=null,string player=null){
            var uri=new Uri(host.Url);
            using(var c=new TcpClient()){
                c.Connect(IPAddress.Loopback,uri.Port);c.ReceiveTimeout=5000;
                var output=c.GetStream();
                var text=(form==null?"GET ":"POST ")+path+" HTTP/1.1\r\nHost: "+uri.Authority+"\r\nX-Device: "+new String(user,32)+"\r\n";
                if(admin!=null)text+="X-Admin: "+admin+"\r\n";
                else if(user!='0')text+="X-Mainithm: "+(player??uri.Fragment.Substring(1))+"\r\n";
                if(origin!=null)text+="Origin: "+origin+"\r\n";
                if(form!=null)text+="Content-Type: application/x-www-form-urlencoded;charset=UTF-8\r\nContent-Length: "+Encoding.UTF8.GetByteCount(form)+"\r\n";
                byte[] data=Encoding.UTF8.GetBytes(text+"\r\n"+form);
                output.Write(data,0,data.Length);
                using(var r=new StreamReader(output,Encoding.UTF8)){
                    var result=r.ReadToEnd();
                    if(!result.StartsWith("HTTP/1.1 "+code+" "))throw new Exception(path+" expected "+code+", received "+result.Split('\r')[0]);
                    return result.Substring(result.IndexOf("\r\n\r\n",StringComparison.Ordinal)+4);
                }
            }
        }
        static void WebAssets(PhoneHost host,string mode){
            var origin=new Uri(host.Url).GetLeftPart(UriPartial.Authority);
            foreach(string path in new[]{"/","/admin","/ui-round.woff2","/ui-round-bold.woff2"}){
                var req=(HttpWebRequest)WebRequest.Create(origin+path);
                req.Proxy=null;req.AllowAutoRedirect=false;req.KeepAlive=false;
                req.Timeout=req.ReadWriteTimeout=5000;
                using(var response=(HttpWebResponse)req.GetResponse())
                using(var input=response.GetResponseStream())
                using(var body=new MemoryStream()){
                    input.CopyTo(body);
                    if(response.StatusCode!=HttpStatusCode.OK)throw new Exception("Unexpected asset response");
                    if(path.EndsWith(".woff2")){
                        var data=body.ToArray();
                        Check(response.ContentType=="font/woff2" && response.ContentLength==data.Length &&
                            data.Length>48 && Encoding.ASCII.GetString(data,0,4)=="wOF2" &&
                            data.SequenceEqual(Package.Resource(path=="/ui-round.woff2"?"Mainithm.Round.woff2":"Mainithm.Round-Bold.woff2")),
                            mode+" anonymous WOFF2 response and embedded font match");
                    }else{
                        string html=Encoding.UTF8.GetString(body.ToArray());
                        string csp=response.Headers["Content-Security-Policy"]??"";
                        Check(csp.Contains("default-src 'none'") && csp.Contains("font-src 'self'") &&
                            html.Contains("font-src 'self'") && html.Contains("/ui-round.woff2") && html.Contains("/ui-round-bold.woff2"),
                            mode+" "+path+" page and HTTP policy permit local fonts");
                    }
                }
            }
        }
        static void Ack(Bridge b,int value){
            b[Bridge.PhoneResult]=value;b[Bridge.PhoneAck]=b[Bridge.PhoneSeq];
            Wait(b,()=>b[Bridge.PhoneSeq]==0,"ack "+value);
        }
        static string Token(string json){
            var data=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,string>>(json);
            return data["token"];
        }
        static int Port(){
            var tcp=new TcpListener(IPAddress.Loopback,0);
            tcp.Start();
            try{return ((IPEndPoint)tcp.LocalEndpoint).Port;}finally{tcp.Stop();}
        }
        // The HTTP server only binds loopback in tests. The only credentials
        // used here are randomly generated, temporary test values.
        internal static void Management(){
            string scratch=Path.Combine(Path.GetTempPath(),"MainithmChecks-"+Guid.NewGuid().ToString("N"));
            string suffix=Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(scratch);
            var local=new Catalog(true,new CatalogTrack(70,"Fixture","Test"){Constants="4/7/9/14.4/14.2"});
            try{
                string secret=AdminSettings.Secret(),oldKey,adminKey;
                var cfg=new AdminSettings(scratch);
                Check(!cfg.Enabled && !cfg.HasPassword && cfg.KeepAlive,"unlocked first launch and persistent assistant default");
                cfg.SetStartup(true,"127.0.0.1");cfg.SetDetails(2);
                cfg.SetPassword("",secret);
                cfg.SetEnabled(true,secret);
                cfg.SetAccess(cfg.AccessRevision,true,true,true);
                var restored=new AdminSettings(scratch);
                Check(restored.Enabled && restored.Verify(secret) && restored.Adapter=="127.0.0.1" && restored.DetailFlags==2 &&
                    restored.RequireCode && restored.PlayerKey(true)==cfg.PlayerKey(true) && restored.PlayerKey(false)!=cfg.PlayerKey(true),
                    "protected configuration and separate permanent player keys");
                string address;
                int port=Port();
                using(var h=new PhoneHost(true,"127.0.0.1",local,Console.WriteLine,suffix,port,restored)){
                    address=h.Url;oldKey=new Uri(address).Fragment.Substring(1);
                    WebAssets(h,"locked");
                    Check(!h.AdminUrl.Contains(oldKey) && Request(h,"/admin",null,200,'0').Contains("Mainithm"),"independent admin QR");
                    Request(h,"/api/state",null,401);
                    Request(h,"/api/admin/state",null,401);
                    Request(h,"/api/admin/login","password=invalid",401);
                    adminKey=Token(Request(h,"/api/admin/login","password="+secret));
                    Check(Request(h,"/api/admin/state",admin:adminKey).Contains(oldKey),"admin sees player card");
                    Check(Request(h,"/api/admin/qr/mai",admin:adminKey).Length>200,"admin QR image");
                    Request(h,"/api/admin/action","name=rotateQr",401);
                    string userToken=Token(Request(h,"/api/login","code="+h.Code));
                    string state=Request(h,"/api/state",player:userToken);
                    Check(userToken!=oldKey && state.Contains("allowQueue") && !state.Contains("\"code\":") && !state.Contains(oldKey),
                        "extra code grants only player access");
                    Request(h,"/api/admin/state",null,401,admin:userToken);
                    h.ManualLimit=3;
                    Request(h,"/api/queue","player=DX42&ids=70",player:userToken);
                    Check(Request(h,"/api/state",player:userToken).Contains("\"nick\":\"DX42\""),"nickname defaults to player");
                    var js=new System.Web.Script.Serialization.JavaScriptSerializer();
                    Func<string> queueRevision=()=>((System.Collections.Generic.Dictionary<string,object>)js.DeserializeObject(
                        Request(h,"/api/admin/state",admin:adminKey)))["queueRevision"].ToString();
                    string stale=queueRevision();
                    Request(h,"/api/queue","player=DX42&ids=70,70",player:userToken);
                    Request(h,"/api/admin/action","name=clear&revision="+stale,409,admin:adminKey);
                    Check(h.Waiting==1,"outdated clear does not erase changed request");
                    string edit="name=remove&ticket=1&revision="+queueRevision();
                    Request(h,"/api/admin/action",edit,admin:adminKey);
                    Request(h,"/api/admin/action",edit,409,admin:adminKey);
                    string change="allowJump=0&allowQueue=0&requireCode=1&revision=";
                    int before=restored.AccessRevision;
                    restored.ToggleAccess(0);
                    Request(h,"/api/state");
                    string direct=Token(Request(h,"/api/login","code="+h.Code));
                    Request(h,"/api/admin/action","name=rotateCode",admin:adminKey);
                    Check(direct==oldKey && Request(h,"/api/state",player:direct).Contains("allowQueue"),
                        "manual access preserved after code rotation without extra verification");
                    Request(h,"/api/admin/access",change+before,409,admin:adminKey);
                    Check(!restored.RequireCode && restored.AllowQueue,"player security change preserves admin session, rejects stale policy");
                    Request(h,"/api/admin/access",change+restored.AccessRevision,admin:adminKey);
                    Request(h,"/api/state",null,401,player:userToken);
                    userToken=Token(Request(h,"/api/login","code="+h.Code));
                    Request(h,"/api/queue","player=DX42&ids=70",409,player:userToken);
                    Request(h,"/api/jump","game=mai&id=70",409,player:userToken);
                    Check(h.Waiting==0 && !restored.AllowQueue && !restored.AllowJump,"restrictions apply on server");
                    var oldCode=h.Code;
                    Request(h,"/api/admin/action","name=rotateCode",admin:adminKey);
                    Check(oldCode!=h.Code && address==h.Url,"access code rotation preserves print");
                    Request(h,"/api/state",null,401,player:userToken);
                    Request(h,"/api/admin/logout","",admin:adminKey);
                    Request(h,"/api/admin/state",null,401,admin:adminKey);
                }
                cfg=new AdminSettings(scratch);
                using(var h=new PhoneHost(true,"127.0.0.1",local,Console.WriteLine,suffix,port,cfg)){
                    Check(address==h.Url,"same printed QR after restart");
                    adminKey=Token(Request(h,"/api/admin/login","password="+secret));
                    Request(h,"/api/admin/action","name=rotateQr",admin:adminKey);
                    Check(address!=h.Url,"manual player QR revocation");
                    cfg.SetEnabled(false,secret);
                    Request(h,"/api/admin/state",null,403,admin:adminKey);
                    Request(h,"/api/state",null,401,player:oldKey);
                    Check(Request(h,"/api/state").Contains("\"allowQueue\":true") && cfg.AllowJump,"free mode restores features");
                    Request(h,"/peer/player",null,403);
                }
            }finally{
                string file=Path.Combine(scratch,"Cabinet.dat");
                if(File.Exists(file))File.Delete(file);
                Directory.Delete(scratch);
            }
        }
        static void PeerArtwork(Catalog mai,Catalog chu){
            var one=new AdminSettings(null);
            string password=AdminSettings.Secret();
            one.SetPassword("",password);one.SetEnabled(true,password);
            string suffix=Guid.NewGuid().ToString("N");
            int tcp=Port();
            using(var a=new Link(true,true,"127.0.0.1","56789012",delegate{},mai,suffix,tcp))
            using(var b=new Link(false,false,"127.0.0.1","56789012",delegate{},chu,suffix,tcp))
            using(var h=new PhoneHost(true,"127.0.0.1",mai,Console.WriteLine,suffix,0,one))
            using(var j=new PhoneHost(false,"127.0.0.1",chu,Console.WriteLine,suffix,0)){
                for(int i=0;i<450;i++){
                    h.SetLink(a);j.SetLink(b);
                    if(a.Connected && b.Connected && a.Peer.Marker!=0 && b.Peer.Marker!=0)break;
                    Thread.Sleep(25);
                }
                Check(a.Connected && b.Connected && a.Peer.Marker!=0 && b.Peer.Marker!=0,"two connected phone services");
                h.SetLink(a);j.SetLink(b);
                h.SetOther(a.RemoteCatalog,a.Match,false);j.SetOther(b.RemoteCatalog,b.Match,false);
                Check(Request(h,"/api/jacket/chu/144").Length>200 && Request(j,"/api/jacket/mai/70").Length>200,"remote art both directions");
                string key=Token(Request(h,"/api/admin/login","password="+password));
                string state=Request(h,"/api/admin/state",admin:key);
                Check(state.Contains(new Uri(j.Url).Fragment) && Request(h,"/api/admin/qr/chu",admin:key).Length>200,"paired player QRs");
                j.RotateQr();
                for(int i=0;i<80 && a.Peer.Marker!=b.PhoneMarker;i++)Thread.Sleep(10);
                h.SetLink(a);
                Check(Request(h,"/api/admin/state",admin:key).Contains(new Uri(j.Url).Fragment),"partner QR refresh");
                j.SetLink(null);
                for(int i=0;i<80 && a.Peer.Marker!=0;i++)Thread.Sleep(10);
                h.SetLink(a);
                Request(h,"/api/admin/qr/chu",null,404,admin:key);
            }
        }
        internal static void Libraries(Catalog mai,Catalog chu,CatalogMatch pairs){
            PeerArtwork(mai,chu);
            using(var host=new PhoneHost(true,"127.0.0.1",mai,Console.WriteLine,Guid.NewGuid().ToString("N"),0)){
                host.SetOther(chu,pairs,false);
                string data=Request(host,"/api/songs");
                if(data.Contains("JacketPath") || data.Contains(":\\\\") || !data.Contains("圣诞") || !data.Contains("Aragami"))
                    throw new Exception("Phone catalog data");
                Check(Request(host,"/api/jacket/mai/70").Length>200 && Request(host,"/api/jacket/chu/144").Length>200,
                    "real local thumbnails and two full catalogs");
            }
        }
        // Drive both sides of the bridge synchronously to cover the interval
        // between the plugin's publish and the host's next 100 ms poll.
        static void RequestLifetime(bool mai){
            string label=mai?"maimai":"CHU";
            var a=new CatalogTrack(825,"First","Test");
            var b=new CatalogTrack(123,"Second","Test");
            var library=new Catalog(mai,a,b);
            using(var bus=new Bridge(mai,Guid.NewGuid().ToString("N"))){
                var queue=new PhoneQueue(mai,bus,library);
                Action sample=delegate{queue.Tick(bus[Bridge.GameBeat]=Bridge.GetTickCount());};
                Action stale=delegate{
                    try{queue.Jump("phone","825");throw new Exception("Issued jump on stale cabinet state");}
                    catch(PhoneError e){if(e.Http!=409)throw;}
                };
                bus[Bridge.GameLimit]=3;bus[Bridge.GamePage]=bus[Bridge.GameTrack]=1;
                bus[Bridge.GameSession]=11;sample();
                string revision=queue.ManagementRevision;
                bus[Bridge.GameSession]=12;stale();sample();
                bus[Bridge.GamePage]=2;stale();
                bus[Bridge.GamePage]=1;bus[Bridge.GameTrack]=2;stale();
                Check(!queue.Busy && revision!=queue.ManagementRevision,label+" stale page, track and credit refused");
                sample();queue.Jump("phone","825");
                int old=bus[Bridge.PhoneSeq];
                var js=new System.Web.Script.Serialization.JavaScriptSerializer();
                Func<string,string> readState=who=>js.Serialize(queue.State(who,1));
                bus[Bridge.GamePage]=3;sample();
                Check(readState("phone").Contains("\"pendingMine\":true") &&
                      readState("other").Contains("\"pendingMine\":false") &&
                      readState("phone").Contains("\"canJump\":false") && queue.Busy,
                      label+" pending prompt takes precedence over transient page changes");
                bus[Bridge.GamePage]=1;
                bus[Bridge.GameTrack]=3;sample();
                Check(!queue.Busy && bus[Bridge.PhoneSeq]==0 && readState("phone").Contains("\"canJump\":true"),
                    label+" abandoned jump withdrawn at track change");
                queue.Jump("phone","825");
                bus[Bridge.PhoneAck]=old;bus[Bridge.PhoneResult]=1;sample();
                Check(queue.Busy && bus[Bridge.PhoneSeq]!=old,label+" late reply cannot complete a new request");
                var reduced=new Catalog(mai,b);
                queue.SetCatalog(reduced);
                Check(!queue.Busy && bus[Bridge.PhoneSeq]==0,label+" withdrawn chart closes pending prompt");
                queue.SetCatalog(library);
                int future=unchecked(Bridge.GetTickCount()+26000);
                queue.Jump("phone","825");
                bus[Bridge.GameBeat]=future;queue.Tick(future);
                Check(!queue.Busy && bus[Bridge.PhoneSeq]==0 && readState("phone").Contains("超时"),
                      label+" prompt timeout clears the request and explains why");
                sample();
                string first=queue.Enqueue("phone","","DX42","825,123,825");
                revision=queue.ManagementRevision;
                Check(queue.Enqueue("phone","","DX42","825,123,825")==first &&
                    queue.Waiting==1 && queue.ManagementRevision==revision,label+" idempotent booking retry");
                queue.SetCatalog(reduced);
                bus[Bridge.GameSession]=13;bus[Bridge.GameTrack]=1;bus.SetPlayerName(0,"DX42");sample();
                Check(!queue.Busy && queue.Waiting==0,label+" removed first song not sent");
                bus[Bridge.GameTrack]=2;sample();
                Check(queue.Busy && bus[Bridge.PhoneId]==123 && bus[Bridge.PhoneAsk]==1,
                    label+" next valid reservation still offered");
                bus[Bridge.PhoneResult]=1;bus[Bridge.PhoneAck]=bus[Bridge.PhoneSeq];sample();
                queue.SetCatalog(library);queue.Jump("phone","123");
                int live=bus[Bridge.PhoneSeq];queue.Skip();
                Check(live!=0 && queue.Busy && bus[Bridge.PhoneSeq]==live && bus[Bridge.PhoneAsk]==2,
                    label+" queue skip preserves independent live selection");
                queue.Close();
            }
        }
        internal static void Run(){
            RequestLifetime(true);RequestLifetime(false);
            var local=new Catalog(true,new CatalogTrack(825,"雷切","kanone"){Aliases="Raikiri",Constants="3/7/10/14.0/-"},new CatalogTrack(123,"LONG","A"){Cost=2});
            string suffix="phone-test"+Guid.NewGuid().ToString("N");
            using(var b=new Bridge(true,suffix)){
                using(var host=new PhoneHost(true,"127.0.0.1",local,Console.WriteLine,suffix,0)){
                    WebAssets(host,"unlocked");
                    Check(host.Qr!=null && host.Code.Length==6 && Request(host,"/",null,200,'0').Contains("Mainithm"),"HTML and pairing");
                    Request(host,"/api/state",null,401,'0');Request(host,"/api/login","code=wrong",401);
                    Request(host,"/api/state",null,403,'a',"http://unrelated.invalid");
                    Check(Request(host,"/api/login","code="+host.Code,200,'0').Contains(new Uri(host.Url).Fragment.Substring(1)),"code and origin");
                    Check(Request(host,"/api/songs").Contains("Raikiri"),"local metadata");
                    host.SetOther(new Catalog(false,new CatalogTrack(2399,"Peer only","kanone")),null,false);
                    Check(Request(host,"/api/songs").Contains("Peer only"),"other game is searchable");
                    Request(host,"/api/jacket/mai/825",null,404);
                    Request(host,"/api/jacket/mai/825",null,401,'0');
                    foreach(int fps in new[]{60,120})
                    foreach(int multiplier in new[]{1,2}){
                        var sample=new Bridge.ClockSample();
                        for(int i=0;i<=fps*5;i++){
                            int ms=i*1000/fps,prev=(i-1)*1000/fps;
                            sample.Record(b,10000+ms,1f/fps,(ms-prev)*multiplier,1);
                        }
                        Check(b[Bridge.ClockFps]==fps && b[Bridge.ClockUnity]==1000 &&
                              b[Bridge.ClockNative]==multiplier*1000 && b[Bridge.ClockScale]==1000,
                              "read-only timing sample "+fps+" fps / "+multiplier+"x native");
                    }
                    var order="nick=visitor&player=DX42&ids=825,123";
                    Request(host,"/api/queue",order,409);
                    b[Bridge.GameLimit]=3;b[Bridge.GamePage]=3;b[Bridge.GameTrack]=1;b[Bridge.GameSession]=11;
                    Wait(b,()=>host.Limit==3,"real track limit");
                    host.ManualLimit=5;
                    Request(host,"/api/queue",order+",825",409);
                    Request(host,"/api/queue",order);
                    Request(host,"/api/queue",order,409,'b');
                    Request(host,"/api/cancel","ticket=1",404,'b');
                    Check(!Request(host,"/api/state",null,200,'b').Contains("DX42"),"player name kept private");
                    host.Skip();Check(host.Waiting==1,"idle skip preserves queue");
                    b.SetPlayerName(0,"other");b.SetPlayerName(1,"ＤＸ４２");b[Bridge.GamePage]=1;
                    Wait(b,()=>b[Bridge.PhoneSeq]>0,"login matches 2P");
                    Check(b[Bridge.PhoneId]==825 && b[Bridge.PhoneMaster]==1 && b[Bridge.PhoneAsk]==0 && b[Bridge.PhonePlayer]==1,"first song immediate");
                    b[Bridge.GamePage]=2;Ack(b,1);
                    Request(host,"/api/jump","game=mai&id=825",409);
                    b[Bridge.GameTrack]=2;b[Bridge.GamePage]=1;
                    Wait(b,()=>b[Bridge.PhoneSeq]>0,"second track");
                    Check(b[Bridge.PhoneId]==123&&b[Bridge.PhoneAsk]==1,"confirmation required");Ack(b,2);
                    Thread.Sleep(220);Check(b[Bridge.PhoneSeq]==0,"no repeat after cancel");
                    b[Bridge.GameLimit]=2;
                    Wait(b,()=>Request(host,"/api/state").Contains("\"currentLimit\":2"),"current long-chart budget");
                    Request(host,"/api/jump","game=mai&id=123",409);
                    Request(host,"/api/queue","nick=second&player=next&ids=825,123",200,'b');
                    Check(host.Limit==3 && host.Waiting==1,"next PC retains full budget");
                    Request(host,"/api/cancel","ticket=2",200,'b');
                    Request(host,"/api/jump","game=mai&id=825",409,'b');
                    Request(host,"/api/jump","game=chu&id=825",409);
                    Request(host,"/api/jump","game=mai&id=825");
                    Check(b[Bridge.PhonePlayer]==1 && b[Bridge.PhoneAsk]==2,"live jump prompts on correct side");Ack(b,1);
                    b[Bridge.Beat]=Bridge.GetTickCount();b[Bridge.Stage]=1;b[Bridge.Room]=1;
                    Request(host,"/api/jump","game=mai&id=825",409);
                    b[Bridge.Room]=0;b[Bridge.GameLimit]=3;b[Bridge.GameSession]=12;b[Bridge.GamePage]=3;
                    Wait(b,()=>Request(host,"/api/state").Contains("\"mine\":null"),"PC change ends ticket");
                    Request(host,"/api/queue",order);
                    b.SetPlayerName(1,"old");b[Bridge.GameTrack]=1;
                    host.Next();Check(host.Waiting==0,"manual call");
                    b[Bridge.GamePage]=1;
                    Wait(b,()=>Request(host,"/api/state").Contains("\"page\":1"),"prior player leaving submenu");
                    Check(b[Bridge.PhoneSeq]==0 && Request(host,"/api/state").Contains("\"called\":true"),"no takeover of prior player");
                    host.Finish();b.SetPlayerName(1,"DX42");
                    b[Bridge.GamePage]=2;b[Bridge.GameTrack]=3;
                    Wait(b,()=>Request(host,"/api/state").Contains("\"page\":2"),"previous credit playing");
                    host.Next();b[Bridge.GameSession]=13;b[Bridge.GamePage]=1;b[Bridge.GameTrack]=1;
                    Wait(b,()=>b[Bridge.PhoneSeq]>0,"early call retains ticket across credits");
                    Check(b[Bridge.PhonePlayer]==1 && b[Bridge.PhoneAsk]==0,"called player selected on 2P");
                    Ack(b,1);host.Finish();
                    b[Bridge.GamePlayer]=b[Bridge.GameSession]=b[Bridge.GamePage]=0;b.SetPlayerName(1,"");
                    Wait(b,()=>Request(host,"/api/state").Contains("\"page\":0"),"no player before manual call");
                    Request(host,"/api/queue",order);host.Next();
                    b.SetPlayerName(1,"DX42");b[Bridge.GamePlayer]=1;b[Bridge.GameSession]=14;b[Bridge.GamePage]=1;
                    Wait(b,()=>b[Bridge.PhoneSeq]>0,"manual call before login");
                    Check(b[Bridge.PhonePlayer]==1,"late single 2P binding");Ack(b,1);host.Finish();
                    b[Bridge.GameSession]=15;b[Bridge.GamePage]=3;
                    Wait(b,()=>Request(host,"/api/state").Contains("\"page\":3"),"another credit");
                    b[Bridge.GamePage]=1;
                    Wait(b,()=>Request(host,"/api/state").Contains("\"page\":1"),"live before booking");
                    Request(host,"/api/jump","game=mai&id=825");
                    Request(host,"/api/queue",order);
                    Ack(b,1);
                    Check(host.Waiting==1 && b[Bridge.PhoneSeq]==0,"booking cannot overwrite confirmed live selection");
                    b[Bridge.GameSession]=16;
                    Wait(b,()=>b[Bridge.PhoneSeq]!=0,"booking claimed on next credit");
                    Ack(b,1);host.Finish();
                    host.SetCatalog(Catalog.None(true));Request(host,"/api/queue",order,409);
                    Check(Request(host,"/api/state").Contains("\"scanned\":false"),"fallback cannot enqueue");
                }
                Check(b[Bridge.PhoneBeat]==0&&b[Bridge.PhoneSeq]==0,"shutdown");
            }
        }
    }
}
