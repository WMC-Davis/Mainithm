using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Collections.Generic;

namespace Mainithm
{
    // The only destination is the IP of the live, authenticated cabinet.
    // Images use a separate HTTP connection, never the timing channel.
    internal sealed class PeerService
    {
        internal readonly IPAddress Local,Remote;
        readonly byte[] key;
        readonly HashSet<string> seen=new HashSet<string>();
        readonly Queue<string> order=new Queue<string>();
        long marker;
        internal long Marker {get{return Interlocked.Read(ref marker);}}
        internal PeerService(IPEndPoint local,IPEndPoint remote,byte[] sessionKey){
            Local=local.Address;Remote=remote.Address;key=sessionKey;
        }
        internal void Update(long value){Interlocked.Exchange(ref marker,value);}
        string Sign(string path,string nonce){
            using(var h=new HMACSHA256(key))return Convert.ToBase64String(
                h.ComputeHash(Encoding.ASCII.GetBytes(path+"\n"+nonce)));
        }
        internal bool Validate(string peerIp,string path,string proof){
            if(peerIp!=Remote.ToString() || proof.Length!=77 || proof[32]!='.')return false;
            string nonce=proof.Substring(0,32),sig=Sign(path,nonce);
            int diff=0;for(int i=0;i<sig.Length;i++)diff|=sig[i]^proof[i+33];
            if(diff!=0)return false;
            lock(seen){
                if(!seen.Add(nonce))return false;
                if(order.Count>=2048)seen.Remove(order.Dequeue());
                order.Enqueue(nonce);
            }
            return true;
        }
        internal string BaseUrl(long stamp){
            return "http://"+Remote+":"+(stamp&65535)+"/";
        }
        internal byte[] Read(string path,long stamp){
            if(stamp==0 || stamp!=Marker || !PhoneHost.Private(Remote))return null;
#if !TEST_HOST
            if((stamp&65535)!=39271)return null;
#endif
            try{
                var req=(HttpWebRequest)WebRequest.Create(BaseUrl(stamp)+path.TrimStart('/'));
                req.Method="GET";req.Proxy=null;req.AllowAutoRedirect=false;req.KeepAlive=false;
                req.Timeout=2200;req.ReadWriteTimeout=1800;
                string nonce=AdminSettings.Secret();
                req.Headers["X-Cabinet"]=nonce+"."+Sign(path,nonce);
                using(var response=(HttpWebResponse)req.GetResponse())
                using(var stream=response.GetResponseStream()){
                    if(response.StatusCode!=HttpStatusCode.OK || response.ContentLength<1 || response.ContentLength>131072)return null;
                    byte[] buf=new byte[(int)response.ContentLength];
                    int offset=0,start=Bridge.GetTickCount();
                    while(offset<buf.Length){
                        int n=stream.Read(buf,offset,buf.Length-offset);
                        if(n<=0 || (uint)(Bridge.GetTickCount()-start)>3000U)return null;
                        offset+=n;
                    }
                    return stamp==Marker?buf:null;
                }
            }catch(WebException e){if(e.Response!=null)e.Response.Dispose();return null;}
            catch(IOException){return null;}
        }
    }
}
