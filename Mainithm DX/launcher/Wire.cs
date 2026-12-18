using System;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.Collections.Generic;

namespace Mainithm
{
    // One authenticated request/reply at a time. Timed messages always have
    // fixed size. A catalog transfer only runs before pairing or between rounds.
    internal sealed class Wire : IDisposable
    {
        const int Fields=13, Counter=Fields*8, Signed=Counter+8, Frame=Signed+32;
        const int Hello=14, Library=231, Agreement=232;
        readonly NetworkStream stream;
        readonly HMACSHA256 mac;
        readonly bool host;
        internal readonly byte[] PeerKey;
        long sent,received;
        internal Wire(TcpClient socket,bool listen,bool mai,string code)
        {
            socket.NoDelay=true;
            socket.ReceiveTimeout=1200;
            socket.SendTimeout=1200;
            stream=socket.GetStream();
            host=listen;
            var nonce=Guid.NewGuid().ToByteArray();
            stream.Write(nonce,0,16);
            var other=Read(16);
            var salt=listen ? nonce.Concat(other) : other.Concat(nonce);
            using(var key=new HMACSHA256(Encoding.UTF8.GetBytes("Mainithm-v14/"+code)))
                mac=new HMACSHA256(key.ComputeHash(salt.ToArray()));
            try
            {
                PeerKey=mac.ComputeHash(Encoding.ASCII.GetBytes("Mainithm artwork peer v1"));
                Send(new long[]{Hello,mai?1:2});
                var hello=Receive();
                if(hello[0]!=Hello) throw new IOException("两台机的联机协议不同，请更新至相同版本");
                if(hello[1]!=(mai?2:1)) throw new IOException("两端选择了同一款游戏，请检查本机游戏设置");
            }
            catch { Dispose();throw; }
        }
        byte[] Read(int count)
        {
            byte[] b=new byte[count];
            int offset=0;
            long end=Clock.Now+(long)stream.ReadTimeout*1000+300000;
            while(offset<count)
            {
                int n=stream.Read(b,offset,count-offset);
                if(n==0 || Clock.Now>end) throw new IOException("对端断开或响应超时，请核对程序版本和网络");
                offset+=n;
            }
            return b;
        }
        internal void Send(long[] values)
        {
            if(values.Length>Fields) throw new ArgumentOutOfRangeException("values");
            byte[] b=new byte[Frame];
            Buffer.BlockCopy(values,0,b,0,values.Length*8);
            Buffer.BlockCopy(BitConverter.GetBytes(host ? ++sent : -(++sent)),0,b,Counter,8);
            Buffer.BlockCopy(mac.ComputeHash(b,0,Signed),0,b,Signed,32);
            stream.Write(b,0,b.Length);
        }
        internal long[] Receive()
        {
            byte[] b=Read(Frame),signature=mac.ComputeHash(b,0,Signed);
            int diff=0;
            for(int i=0;i<32;i++) diff|=signature[i]^b[Signed+i];
            if(diff!=0 || BitConverter.ToInt64(b,Counter)!=(host ? -(++received) : ++received))
                throw new IOException("配对码不同或数据校验失败");
            var values=new long[Fields];
            Buffer.BlockCopy(b,0,values,0,Counter);
            return values;
        }
        // Length and the SHA-256 digest of a blob are both covered by the
        // authenticated sequence number. Do not deserialize unverified bytes.
        static long[] Metadata(int type, long value, byte[] data)
        {
            var frame=new long[Fields];
            frame[0]=type;frame[1]=value;
            using(var hash=SHA256.Create())
                Buffer.BlockCopy(hash.ComputeHash(data),0,frame,16,32);
            return frame;
        }
        void SendCatalog(byte[] data)
        {
            if(data.Length>Catalog.MaxBytes) throw new InvalidDataException("本机曲库过大");
            Send(Metadata(Library,data.Length,data));
            stream.Write(data,0,data.Length);
        }
        byte[] ReceiveCatalog()
        {
            var head=Receive();
            if(head[0]!=Library || head[1]<0 || head[1]>Catalog.MaxBytes) throw new InvalidDataException("对方曲库长度异常");
            var data=Read((int)head[1]);
            if(!head.SequenceEqual(Metadata(Library,data.Length,data))) throw new InvalidDataException("对方曲库未通过校验");
            return data;
        }
        internal byte[] ExchangeCatalog(byte[] local)
        {
            stream.ReadTimeout=stream.WriteTimeout=6000;
            if(host){SendCatalog(local);return ReceiveCatalog();}
            var result=ReceiveCatalog();SendCatalog(local);return result;
        }
        internal void Agree(bool enabled, byte[] routing)
        {
            var message=Metadata(Agreement,enabled?1:0,routing);
            Send(message);
            if(!Receive().SequenceEqual(message)) throw new InvalidDataException("两端的拼机曲目表不同，请核对程序版本");
            stream.ReadTimeout=stream.WriteTimeout=1200;
        }
        public void Dispose() { mac.Dispose(); stream.Dispose(); }
    }

    internal sealed class Clock
    {
        static readonly long Frequency=GetFrequency();
        static long GetFrequency() { long f; Bridge.QueryPerformanceFrequency(out f); return f; }
        internal static long Now { get { return Us(Bridge.Counter); } }
        internal static long Us(long ticks) { return (ticks/Frequency)*1000000 + (ticks%Frequency)*1000000/Frequency; }
        internal static long Ticks(long us) { return (us/1000000)*Frequency + (us%1000000)*Frequency/1000000; }
        readonly Queue<Tuple<long,long>> window=new Queue<Tuple<long,long>>();
        internal long Offset {get;private set;}
        internal long Rtt {get;private set;}
        internal bool Locked {get {return window.Count>=6 && Rtt<30000;}}
        internal void Sample(long a,long b,long c,long d)
        {
            long rtt=(d-a)-(c-b);
            if(rtt < -2 || c<b || d<a) return;
            window.Enqueue(Tuple.Create(Math.Max(0,rtt),((b-a)+(c-d))/2));
            if(window.Count>60) window.Dequeue();
            var best=window.OrderBy(x=>x.Item1).Take(5).ToList();
            Rtt=best[0].Item1;
            Offset=best.OrderBy(x=>x.Item2).ElementAt(best.Count/2).Item2;
        }
    }
}
