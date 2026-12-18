using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

namespace Mainithm
{
    internal sealed partial class PhoneHost
    {
        readonly AdminSettings settings;
        readonly Dictionary<string,Window> adminFailures=new Dictionary<string,Window>();
        readonly Dictionary<string,Session> sessions=new Dictionary<string,Session>();
        sealed class Session {
            public string IP;
            public int Tick,Generation;
        }
        readonly object signingIn=new object();
        readonly byte[] adminPage;
        readonly IPAddress bindAddress;
        string publicToken,loginToken,qrFor;
        volatile string code;
        int permissionGeneration;
        bool codeGate;
        Bitmap playerBitmap;
        long stationMarker;
        Link connection;
        PeerService peer;
        long remoteMarker;
        string peerUrl;
        internal string AdminUrl {get;private set;}
        internal Bitmap AdminQr {get;private set;}
        public string Code {get{return code;}}
        public string Url {get{lock(gate)return "http://"+authority+"/#"+publicToken;}}
        // QR bitmap ownership stays with the desktop thread, even if a phone
        // rotates the secret during a repaint.
        public Bitmap Qr {get{
            string url=Url;
            if(url!=qrFor){
                Bitmap next=PhoneQr.Draw(url);
                if(playerBitmap!=null)playerBitmap.Dispose();
                playerBitmap=next;qrFor=url;
            }
            return playerBitmap;
        }}
        internal int DetailFlags {set{bus[Bridge.DetailFlags]=value&3;}}
        void NewMarker(){
            var b=AdminSettings.Bytes(8);
            stationMarker=(BitConverter.ToInt64(b,0)&0x7fffffffffff0000L)|(long)(ushort)((IPEndPoint)listener.LocalEndpoint).Port;
            if(connection!=null && connection.CanOfferPhone(bindAddress))
                Interlocked.Exchange(ref connection.PhoneMarker,stationMarker);
        }
        internal void SetLink(Link link){
            lock(gate){
                if(stopped)return;
                if(connection!=null && link!=connection)Interlocked.Exchange(ref connection.PhoneMarker,0);
                connection=link;
                if(link!=null)Interlocked.Exchange(ref link.PhoneMarker,link.CanOfferPhone(bindAddress)?stationMarker:0);
                var next=link!=null && link.Connected?link.Peer:null;
                long stamp=next==null?0:next.Marker;
                if(peer!=next || stamp!=remoteMarker){
                    peer=next;remoteMarker=stamp;peerUrl=null;listing=null;revision++;
                }
            }
        }
        internal void RotateCode(){
            lock(gate){
                string prev=code;
                do{
                    code=(BitConverter.ToUInt32(AdminSettings.Bytes(4),0)%1000000).ToString("D6",System.Globalization.CultureInfo.InvariantCulture);
                }while(prev==code);
                loginToken=AdminSettings.Secret();
            }
        }
        internal void RotateQr(){
            lock(gate){
                settings.Rotate(mai);
                publicToken=settings.PlayerKey(mai);loginToken=AdminSettings.Secret();
                NewMarker();
            }
        }
        void RefreshPolicy(){
            int generation=settings.Generation;
            bool require=settings.RequireCode;
            if(generation!=permissionGeneration || require!=codeGate){
                if(generation!=permissionGeneration)sessions.Clear();
                permissionGeneration=generation;codeGate=require;
                loginToken=AdminSettings.Secret();
            }
        }
        void AuthorizePlayer(string supplied){
            RefreshPolicy();
            if(Same(supplied,loginToken) || (!codeGate && Same(supplied,publicToken)))return;
            throw new PhoneError(codeGate?"请输入机台的 6 位授权码":"请重新扫码或输入授权码",401);
        }
        void CheckManager(string ip,string key,bool action=false){
            if(!settings.Enabled)throw new PhoneError("请先在系统设置开启机台管理",403);
            Session s;
            int now=Bridge.GetTickCount();
            if(!sessions.TryGetValue(key,out s) || s.IP!=ip || s.Generation!=settings.Generation ||
               (uint)(now-s.Tick)>900000U)throw new PhoneError("请重新登录管理端",401);
            if(action)s.Tick=now; // Background refresh must not keep a forgotten phone unlocked.
        }
        byte[] SignIn(string ip,string password){
            if(!settings.Enabled)throw new PhoneError("管理功能未开启",403);
            int generation=settings.Generation;
            if(!Monitor.TryEnter(signingIn))throw new PhoneError("请稍后重试",429);
            try{
                lock(gate)Throttle(adminFailures,ip,5,60000);
                bool ok=settings.Verify(password);
                lock(gate){
                    if(stopped || !ok || generation!=settings.Generation || !settings.Enabled)
                        throw new PhoneError("管理员密码不正确",401);
                    RefreshPolicy();
                    adminFailures.Remove(ip);
                    int now=Bridge.GetTickCount();
                    if(sessions.Count>=16)sessions.Remove(sessions.OrderByDescending(p=>(uint)(now-p.Value.Tick)).First().Key);
                    string value=AdminSettings.Secret();
                    sessions.Add(value,new Session{IP=ip,Tick=now,Generation=generation});
                    return Json(new{token=value});
                }
            }finally{Monitor.Exit(signingIn);}
        }
        string OtherAddress(){
            PeerService target;long stamp;
            lock(gate){
                if(peerUrl!=null)return peerUrl;
                target=peer;stamp=remoteMarker;
            }
            if(target==null || stamp==0)return null;
            byte[] data=target.Read("/peer/player",stamp);
            if(data==null || data.Length!=32)return null;
            string secret=Encoding.ASCII.GetString(data);
            if(!secret.All(c=>c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='-'||c=='_'))return null;
            lock(gate){
                if(target!=peer || stamp!=remoteMarker)return null;
                return peerUrl=target.BaseUrl(stamp)+"#"+secret;
            }
        }
        byte[] AdminGet(string path,string ip,string key,out string mime){
            mime="application/json";
            lock(gate)CheckManager(ip,key);
            string own=mai?"mai":"chu",another=mai?"chu":"mai";
            string second=path=="/api/admin/state" || path=="/api/admin/qr/"+another ? OtherAddress():null;
            lock(gate){
                if(stopped)throw new PhoneError("助手已关闭",503);
                CheckManager(ip,key);
                if(path=="/api/admin/state"){
                    var stations=new[]{new{game=own,online=true,url=Url},
                        new{game=another,online=second!=null,url=second??""}};
                    bool require,jump,book;
                    int revision=settings.ReadAccess(out require,out jump,out book);
                    return Json(new {game=own,stations=stations,code=Code,limit=queue.Limit,
                        allowQueue=book,allowJump=jump,requireCode=require,accessRevision=revision,queueRevision=queue.ManagementRevision,
                        online=queue.Online,linked=queue.Linked,page=queue.Page,track=queue.Track,
                        busy=queue.Busy,status=queue.Status,queue=queue.Management()});
                }
                string url=path=="/api/admin/qr/"+own?Url:path=="/api/admin/qr/"+another?second:null;
                if(url==null)throw new PhoneError("另一台手机助手未连接",404);
                using(var image=PhoneQr.Draw(url))
                using(var stream=new MemoryStream()){
                    image.Save(stream,ImageFormat.Png);mime="image/png";return stream.ToArray();
                }
            }
        }
        static bool Option(Dictionary<string,string> form,string name){
            string s=Field(form,name);
            if(s!="0" && s!="1")throw new PhoneError("请检查安全选项",400);
            return s=="1";
        }
        byte[] AdminPost(string path,string ip,string key,Dictionary<string,string> form){
            if(path=="/api/admin/login")return SignIn(ip,Field(form,"password"));
            lock(gate){
                if(stopped)throw new PhoneError("服务已关闭",503);
                CheckManager(ip,key,true);
                if(path=="/api/admin/logout")sessions.Remove(key);
                else if(path=="/api/admin/access"){
                    int expected;
                    if(!Int32.TryParse(Field(form,"revision"),out expected) ||
                       !settings.SetAccess(expected,Option(form,"requireCode"),Option(form,"allowJump"),Option(form,"allowQueue")))
                        throw new PhoneError("权限已变更，请刷新后重新确认");
                    RefreshPolicy();
                }else if(path=="/api/admin/action"){
                    string name=Field(form,"name");
                    if(name!="rotateQr" && name!="rotateCode" && Field(form,"revision")!=queue.ManagementRevision)
                        throw new PhoneError("队列已更新，请重新确认");
                    switch(name){
                        case "next":queue.Next();break;
                        case "offer":queue.OfferNext();break;
                        case "skip":queue.Skip();break;
                        case "finish":queue.Finish();break;
                        case "remove":queue.RemoveWaiting(Field(form,"ticket"));break;
                        case "clear":queue.ClearWaiting();break;
                        case "rotateCode":RotateCode();return Json(new{ok=true,message="授权码已更换"});
                        case "rotateQr":RotateQr();return Json(new{ok=true,message="玩家二维码已更换，请重新打印"});
                        default:throw new PhoneError("未知操作",400);
                    }
                    return Json(new{ok=true,message=queue.Status});
                }else throw new PhoneError("未知管理请求",404);
                return Json(new{ok=true,message="已保存"});
            }
        }
    }
}
