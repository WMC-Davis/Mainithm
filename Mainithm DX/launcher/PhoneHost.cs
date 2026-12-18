using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Mainithm
{
    // One explicitly chosen private IPv4 address per cabinet. The URL fragment
    // never enters the HTTP request line, browser referrer or launcher log.
    internal sealed partial class PhoneHost : IDisposable
    {
        readonly bool mai;
        readonly Bridge bus;
        readonly CabinetArt phoneArt;
        internal void RefreshArt(string path){
            if(phoneArt!=null)phoneArt.Refresh(Bridge.GetTickCount(),path,true);
        }
        readonly PhoneQueue queue;
        readonly object gate=new object();
        readonly TcpListener listener;
        readonly Thread accept,pulse;
        readonly string authority;
        readonly byte[] page;
        readonly Action<string> log;
        readonly Dictionary<string,Window> failures=new Dictionary<string,Window>();
        readonly Dictionary<string,Window> rates=new Dictionary<string,Window>();
        volatile bool stopped;
        int clients,revision;
        Catalog catalog,other;
        CatalogMatch paired;
        bool trials;
        readonly Dictionary<string,Window> images=new Dictionary<string,Window>();
        readonly Dictionary<CatalogTrack,byte[]> covers=new Dictionary<CatalogTrack,byte[]>();
        readonly Queue<CatalogTrack> coverOrder=new Queue<CatalogTrack>();
        readonly object imageGate=new object();
        internal void SetOther(Catalog alternate,CatalogMatch match,bool enabled){
            if(alternate!=null && alternate.Mai==mai)throw new ArgumentException("另一机种曲库不匹配");
            lock(gate){
                if(other==alternate && paired==match && trials==enabled)return;
                other=alternate;paired=match;trials=enabled;listing=null;revision++;
            }
        }
        List<Song> snapshot;
        byte[] listing;
        public string Status {get{lock(gate)return queue.Status;}}
        public int Waiting {get{lock(gate)return queue.Waiting;}}
        public int Limit {get{lock(gate)return queue.Limit;}}
        public int ManualLimit {
            get{lock(gate)return queue.ManualLimit;}
            set{lock(gate)queue.ManualLimit=Math.Max(0,Math.Min(9,value));}
        }
        public void Next(){lock(gate)queue.Next();}
        public void Finish(){lock(gate)queue.Finish();}
        public void Skip(){lock(gate)queue.Skip();}
        public void OfferNext(){lock(gate)queue.OfferNext();}
        public void SetCatalog(Catalog c){
            if(c==null || c.Mai!=mai)return;
            lock(gate){catalog=c;queue.SetCatalog(c);listing=null;revision++;}
        }
        internal static bool Private(IPAddress ip) {
            if(ip==null||ip.AddressFamily!=AddressFamily.InterNetwork)return false;
            byte[] a=ip.GetAddressBytes();
            return IPAddress.IsLoopback(ip)||a[0]==10||(a[0]==172&&a[1]>=16&&a[1]<=31)||(a[0]==192&&a[1]==168);
        }
        internal PhoneHost(bool mai,string localIP,Catalog catalog,Action<string> log,string suffix="",int port=39271,AdminSettings settings=null) {
            this.mai=mai;this.log=log;
            IPAddress ip;
            if(!IPAddress.TryParse(localIP,out ip)||!Private(ip))throw new ArgumentException("请选择本机的局域网 IPv4 或 127.0.0.1");
            page=Package.Resource("Mainithm.Phone.html");
            adminPage=Package.Resource("Mainithm.Admin.html");
            this.settings=settings??new AdminSettings(null);
            bindAddress=ip;
            publicToken=this.settings.PlayerKey(mai);
            permissionGeneration=this.settings.Generation;codeGate=this.settings.RequireCode;
            RotateCode();
            listener=new TcpListener(ip,port);
            try {
                listener.Server.ExclusiveAddressUse=true;
                listener.Start(32);
                authority=listener.LocalEndpoint.ToString();
                NewMarker();
                AdminUrl="http://"+authority+"/admin";
                AdminQr=PhoneQr.Draw(AdminUrl);
                this.catalog=catalog??Catalog.None(mai);
                bus=new Bridge(mai,suffix);
                if(!mai)phoneArt=new CabinetArt(bus,log??delegate{});
                queue=new PhoneQueue(mai,bus,this.catalog);
                snapshot=Song.List;
                revision=1;
                accept=new Thread(Listen){IsBackground=true,Name="Mainithm Phone"};
                pulse=new Thread(Poll){IsBackground=true,Name="Mainithm Queue"};
                accept.Start();pulse.Start();
            } catch {
                stopped=true;listener.Stop();
                if(bus!=null)bus.Dispose();if(AdminQr!=null)AdminQr.Dispose();throw;
            }
        }
        static readonly Lazy<byte[]> UiFont=new Lazy<byte[]>(()=>Package.Resource("Mainithm.Round.woff2"));
        static readonly Lazy<byte[]> UiBoldFont=new Lazy<byte[]>(()=>Package.Resource("Mainithm.Round-Bold.woff2"));
        static byte[] Json(object obj){
            return Encoding.UTF8.GetBytes(new JavaScriptSerializer{MaxJsonLength=16777216}.Serialize(obj));
        }
        int clockSeen,clockLogged,lastFps,lastUnity,lastNative,lastScale;
        void ReadClock(int now){
            int tag=bus[Bridge.ClockStamp];
            if(tag==0 || tag==clockSeen || unchecked((uint)(now-tag))>6000)return;
            clockSeen=tag;
            int fps=bus[Bridge.ClockFps],unity=bus[Bridge.ClockUnity],native=bus[Bridge.ClockNative],scale=bus[Bridge.ClockScale];
            if(clockLogged!=0 && unchecked((uint)(now-clockLogged))<600000 &&
               Math.Abs(fps-lastFps)<15 && Math.Abs(unity-lastUnity)<150 &&
               Math.Abs(native-lastNative)<150 && scale==lastScale)return;
            lastFps=fps;lastUnity=unity;lastNative=native;lastScale=scale;clockLogged=now;
            log(String.Format(CultureInfo.InvariantCulture,
                "舞萌选曲计时  {0} FPS  Unity {1:F2}×  舞萌 {2:F2}×  timeScale {3:F2}",
                fps,unity/1000.0,native/1000.0,scale/1000.0));
        }
        void Poll(){
            while(!stopped){
                try{
                    lock(gate){
                        if(stopped)break;
                        int now=Bridge.GetTickCount();
                        queue.Tick(now);
                        if(mai && log!=null)ReadClock(now);
                        var current=Song.List;
                        if(!Object.ReferenceEquals(snapshot,current)){
                            snapshot=current;revision++;listing=null;
                        }
                    }
                }catch(Exception e){
                    if(log!=null)log("手机点歌暂停  "+e.GetType().Name);
                    Thread.Sleep(650);
                }
                Thread.Sleep(100);
            }
        }
        static object[] Library(Catalog source,Dictionary<int,string> status,bool hasPeer=false){
            if(source==null || !source.Valid)return new object[0];
            return source.AllTracks.Select(t=>(object)new {
                id=t.Id,groupId=t.GroupId,title=t.Title,artist=t.Artist,aliases=t.Aliases,genre=t.Genre,
                version=t.Version,pack=t.Pack,bpm=t.Bpm,type=t.Type,levels=t.Levels,cost=t.Cost,
                constants=t.Constants,special=t.Special,specialLabel=t.SpecialLabel,jacket=t.HasJacket || hasPeer,
                match=!t.Special && status.ContainsKey(t.Id)?status[t.Id]:"none"
            }).ToArray();
        }
        byte[] Songs(){
            Catalog c,alt;CatalogMatch match;int rev;bool allow,hasPeer;
            lock(gate){if(listing!=null)return listing;c=catalog;alt=other;rev=revision;match=paired;allow=trials;hasPeer=remoteMarker!=0;}
            var left=PairStates(true,match,allow);var right=PairStates(false,match,allow);
            var encoded=Json(new{revision=rev,game=mai?"mai":"chu",songs=Library(c,mai?left:right),
                other=Library(alt,mai?right:left,hasPeer),otherScanned=alt!=null && alt.Valid});
            lock(gate){if(revision==rev)listing=encoded;}
            return encoded;
        }
        internal static Dictionary<int,string> PairStates(bool mai,CatalogMatch match,bool allow){
            var left=new Dictionary<int,string>();var right=new Dictionary<int,string>();
            foreach(var s in match==null?Song.BuiltIn:match.Shared){
                string state=s.Blocked?"cut":s.Audio=="ok"||s.Audio=="tail"?"ok":"review";
                left[s.A]=left[s.B]=right[s.Chu]=state;
            }
            if(match!=null)foreach(var s in match.NewSongs)
                left[s.A]=left[s.B]=right[s.Chu]=allow?"trial":"review";
            return mai?left:right;
        }
        byte[] Cover(string path){
            var parts=path.Split('/');
            int id;
            if(parts.Length!=5 || (parts[3]!="mai" && parts[3]!="chu") ||
                !Int32.TryParse(parts[4],NumberStyles.None,CultureInfo.InvariantCulture,out id) || id<1)
                throw new PhoneError("无曲绘",404);
            Catalog library;
            lock(gate)library=(parts[3]=="mai")==mai?catalog:other;
            var song=library==null||!library.Valid?null:library.AllTracks.FirstOrDefault(t=>t.Id==id);
            if(song==null)throw new PhoneError("无曲绘",404);
            if(!song.HasJacket){
                PeerService target;long stamp;
                lock(gate){target=peer;stamp=remoteMarker;}
                if(library.Mai==mai || target==null || stamp==0)throw new PhoneError("无曲绘",404);
                byte[] cached;
                lock(imageGate)if(covers.TryGetValue(song,out cached))return cached;
                var remote=target.Read("/peer/jacket/"+id.ToString(CultureInfo.InvariantCulture),stamp);
                if(remote==null || remote.Length<4 || remote[0]!=255 || remote[1]!=216)throw new PhoneError("暂无对端曲绘",404);
                lock(imageGate){
                    if(!covers.ContainsKey(song)){
                        if(coverOrder.Count>=128)covers.Remove(coverOrder.Dequeue());
                        coverOrder.Enqueue(song);covers[song]=remote;
                    }
                }
                return remote;
            }
            // Only serve a bounded thumbnail for a scanned ID. The HTTP client
            // cannot supply file paths. Never hold the queue lock while decoding.
            lock(imageGate){
                byte[] bytes;
                if(!covers.TryGetValue(song,out bytes)){
                    using(var bmp=Jacket.Thumbnail(song,144))
                    using(var ms=new MemoryStream()){
                        if(bmp==null)throw new PhoneError("无曲绘",404);
                        bmp.Save(ms,ImageFormat.Jpeg);bytes=ms.ToArray();
                    }
                    if(coverOrder.Count>=128)covers.Remove(coverOrder.Dequeue());
                    coverOrder.Enqueue(song);covers[song]=bytes;
                }
                return bytes;
            }
        }
        sealed class Window {internal int Start,Count;}
        static void Throttle(Dictionary<string,Window> limits,string ip,int max,int ms) {
            int t=Bridge.GetTickCount();
            Window w;
            if(!limits.TryGetValue(ip,out w)){
                if(limits.Count>512)limits.Clear();
                limits[ip]=w=new Window{Start=t};
            }
            if((uint)(t-w.Start)>ms){w.Count=0;w.Start=t;}
            if(++w.Count>max)throw new PhoneError("操作过于频繁，请稍后再试",429);
        }
        void Listen(){
            while(!stopped) {
                TcpClient c=null;
                try{
                    c=listener.AcceptTcpClient();
                    if(stopped||!Private(((IPEndPoint)c.Client.RemoteEndPoint).Address)||
                       Interlocked.CompareExchange(ref clients,0,0)>=16){c.Close();continue;}
                    Interlocked.Increment(ref clients);
                    ThreadPool.QueueUserWorkItem(Serve,c);
                }catch(SocketException){if(c!=null)c.Close();if(!stopped)Thread.Sleep(250);}
                catch(ObjectDisposedException){if(c!=null)c.Close();if(stopped)return;}
            }
        }
        static readonly UTF8Encoding Strict=new UTF8Encoding(false,true);
        static string Field(Dictionary<string,string> h,string key){
            string v;return h.TryGetValue(key,out v)?v:"";
        }
        static bool Same(string a,string b){
            if(a.Length!=b.Length)return false;
            int diff=0;for(int i=0;i<a.Length;i++)diff|=a[i]^b[i];return diff==0;
        }
        static Dictionary<string,string> Form(byte[] body) {
            var form=new Dictionary<string,string>();
            foreach(string pair in Strict.GetString(body).Split('&')){
                int p=pair.IndexOf('=');
                if(p<=0)continue;
                string key=pair.Substring(0,p);
                if(form.ContainsKey(key))throw new PhoneError("参数重复",400);
                form[key]=Uri.UnescapeDataString(pair.Substring(p+1).Replace('+',' '));
            }
            return form;
        }
        byte[] Request(NetworkStream stream,string ip,out string mime){
            mime="application/json";
            int t=Bridge.GetTickCount();
            byte[] buf=new byte[12288];int n=0,boundary=-1;
            while(boundary<0){
                if(n>=8192 || (uint)(Bridge.GetTickCount()-t)>3500)throw new PhoneError("请求过长",400);
                int size=stream.Read(buf,n,8192-n);
                if(size==0)throw new EndOfStreamException();
                for(int j=Math.Max(0,n-3);j<n+size-3;j++)
                    if(buf[j]==13&&buf[j+1]==10&&buf[j+2]==13&&buf[j+3]==10){boundary=j+4;break;}
                n+=size;
            }
            var lines=Encoding.ASCII.GetString(buf,0,boundary-4).Split(new[]{"\r\n"},StringSplitOptions.None);
            var first=lines[0].Split(' ');
            if(first.Length!=3||first[2]!="HTTP/1.1")throw new PhoneError("请求格式错误",400);
            var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string s in lines.Skip(1)){
                int p=s.IndexOf(':');
                if(p<1 || headers.ContainsKey(s.Substring(0,p)))throw new PhoneError("无效请求头",400);
                headers[s.Substring(0,p)]=s.Substring(p+1).Trim();
            }
            string path=first[1],method=first[0],host=Field(headers,"Host"),origin=Field(headers,"Origin");
            bool loopback=authority.StartsWith("127.0.0.1:")&&host=="localhost"+authority.Substring(9);
            if((host!=authority&&!loopback) || (origin!="" && origin!="http://"+host) ||
               Field(headers,"Sec-Fetch-Site")=="cross-site" && path!="/" && path!="/admin")throw new PhoneError("请使用启动器显示的地址",403);
            if(headers.ContainsKey("Transfer-Encoding"))throw new PhoneError("不支持分块请求",400);
            bool manager=path.StartsWith("/api/admin/",StringComparison.Ordinal);
            bool artwork=method=="GET" && path.StartsWith("/api/jacket/",StringComparison.Ordinal);
            if(method=="GET" && path.StartsWith("/peer/",StringComparison.Ordinal)){
                PeerService p;
                lock(gate)p=peer;
                if(p==null || !p.Validate(ip,path,Field(headers,"X-Cabinet")))throw new PhoneError("需要配对",403);
                if(path=="/peer/player"){lock(gate)return Encoding.ASCII.GetBytes(publicToken);}
                if(!path.StartsWith("/peer/jacket/",StringComparison.Ordinal))throw new PhoneError("未知资源",404);
                var data=Cover("/api/jacket/"+(mai?"mai":"chu")+"/"+path.Substring(13));
                mime="image/jpeg";return data;
            }
            lock(gate){if(artwork)Throttle(images,ip,400,10000);else Throttle(rates,ip,100,10000);}
            if(path=="/ui-round.woff2" && method=="GET"){mime="font/woff2";return UiFont.Value;}
            if(path=="/ui-round-bold.woff2" && method=="GET"){mime="font/woff2";return UiBoldFont.Value;}
            if(path=="/" && method=="GET"){mime="text/html";return page;}
            if(path=="/admin" && method=="GET"){mime="text/html";return adminPage;}
            if(manager && method=="GET")return AdminGet(path,ip,Field(headers,"X-Admin"),out mime);
            if(path=="/favicon.ico")throw new PhoneError("",404);
            if(path=="/api/jump" && method=="POST")DiagnosticLog.Phone("http_jump",0,0,0);
            if(!manager && path!="/api/login")lock(gate)AuthorizePlayer(Field(headers,"X-Mainithm"));
            string device=Field(headers,"X-Device");
            if(!manager && path!="/api/login" && (device.Length!=32||device.Any(c=>!Uri.IsHexDigit(c))))throw new PhoneError("请重新打开点歌页面",400);
            if(artwork){byte[] bytes=Cover(path);mime="image/jpeg";return bytes;}
            if(method=="GET" && path=="/api/songs")return Songs();
            if(method=="GET" && path=="/api/state"){
                lock(gate){if(stopped)throw new PhoneError("服务已关闭",503);return Json(queue.State(device,revision,settings.AllowQueue,settings.AllowJump));}
            }
            if(method!="POST")throw new PhoneError("没有这个页面",404);
            int length;
            if(!Field(headers,"Content-Type").StartsWith("application/x-www-form-urlencoded",StringComparison.OrdinalIgnoreCase)||
               !Int32.TryParse(Field(headers,"Content-Length"),NumberStyles.None,CultureInfo.InvariantCulture,out length)||
               length<0 || length>4096)throw new PhoneError("表单无效",400);
            while(n<boundary+length){
                if((uint)(Bridge.GetTickCount()-t)>4000)throw new PhoneError("请求超时",408);
                int got=stream.Read(buf,n,boundary+length-n);if(got==0)throw new EndOfStreamException();n+=got;
            }
            var body=new byte[length];Buffer.BlockCopy(buf,boundary,body,0,length);
            var form=Form(body);
            if(manager)return AdminPost(path,ip,Field(headers,"X-Admin"),form);
            lock(gate){
                if(stopped)throw new PhoneError("服务已关闭",503);
                if(path=="/api/login"){
                    Throttle(failures,ip,8,60000);
                    if(!Same(Code,Field(form,"code")))throw new PhoneError("授权码不正确",401);
                    failures.Remove(ip);RefreshPolicy();return Json(new{token=codeGate?loginToken:publicToken});
                }
                AuthorizePlayer(Field(headers,"X-Mainithm"));
                if(path=="/api/queue" && !settings.AllowQueue)throw new PhoneError("本机暂停预约");
                if(path=="/api/jump" && !settings.AllowJump){
                    DiagnosticLog.Phone("jump_disabled",0,0,0);throw new PhoneError("本机暂停手机选曲");
                }
                string message;
                switch(path){
                    case "/api/queue":message=queue.Enqueue(device,Field(form,"nick"),Field(form,"player"),Field(form,"ids"));break;
                    case "/api/cancel":message=queue.Cancel(device,Field(form,"ticket"));break;
                    case "/api/jump":
                        if(Field(form,"game")!=(mai?"mai":"chu")){
                            DiagnosticLog.Phone("wrong_cabinet",0,0,0);throw new PhoneError("请连接对应机台的手机助手");
                        }
                        message=queue.Jump(device,Field(form,"id"));break;
                    default:throw new PhoneError("无效操作",404);
                }
                return Json(new{ok=true,message=message});
            }
        }

        void Serve(object state){
            try {
                using(var client=(TcpClient)state){
                    client.ReceiveTimeout=4000;client.SendTimeout=4000;
                    using(var stream=client.GetStream()){
                        byte[] result;string mime="application/json";int status=200;
                        try {
                            result=Request(stream,((IPEndPoint)client.Client.RemoteEndPoint).Address.ToString(),out mime);
                        }catch(PhoneError e){status=e.Http;result=Json(new{error=e.Message});}
                        catch(IOException){return;}
                        catch(Exception){status=400;result=Json(new{error="请求无效，请刷新重试"});}
                        if(status>=400)DiagnosticLog.HttpError(status);
                        string head="HTTP/1.1 "+status+(status==200?" OK":" Error")+"\r\nContent-Type: "+
                            mime+(mime=="font/woff2" || mime.StartsWith("image/",StringComparison.Ordinal)?"":"; charset=utf-8")+"\r\nContent-Length: "+result.Length+
                            "\r\nConnection: close\r\nCache-Control: "+(mime=="font/woff2"?"private, max-age=86400":"no-store")+"\r\nX-Frame-Options: DENY\r\n"+
                            "X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n"+
                            "Content-Security-Policy: default-src 'none';script-src 'unsafe-inline';style-src 'unsafe-inline';"+
                            "img-src data: blob:;font-src 'self';connect-src 'self';base-uri 'none';frame-ancestors 'none';form-action 'none'\r\n\r\n";
                        byte[] header=Encoding.ASCII.GetBytes(head);
                        stream.Write(header,0,header.Length);stream.Write(result,0,result.Length);
                    }
                }
            } catch(IOException){}catch(SocketException){}catch(ObjectDisposedException){}
            finally{Interlocked.Decrement(ref clients);}
        }
        public void Dispose(){
            lock(gate){if(stopped)return;stopped=true;}
            listener.Stop();accept.Join(500);pulse.Join(500);
            lock(gate){
                if(connection!=null)Interlocked.Exchange(ref connection.PhoneMarker,0);
                queue.Close();bus.Dispose();
                if(playerBitmap!=null)playerBitmap.Dispose();
                AdminQr.Dispose();sessions.Clear();
            }
        }
    }
}

