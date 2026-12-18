using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Mainithm
{
    // Adopt an immutable mapping at a round boundary. In particular, a rescan
    // cannot change the track ID or eligibility mid-round.
    internal sealed partial class Link
    {
        const long SyncRequest=1, SyncStart=2, SyncVote=3;
        readonly bool listen, publishLive;
        volatile Catalog wantedCatalog;
        volatile PeerIndex index;
        volatile Vote permission;
        bool peerPending;

        sealed class Vote
        {
            internal CatalogMatch For;
            internal bool Enabled;
        }

        sealed class PeerIndex
        {
            internal Catalog Local, Other;
            internal byte[] LocalBytes,OtherBytes;
            internal CatalogMatch Match;
            internal bool Enabled;
            internal readonly Dictionary<int,Song> Mai=new Dictionary<int,Song>();
            internal readonly Dictionary<int,Song> Chu=new Dictionary<int,Song>();
            internal byte[] Populate(Song[] songs)
            {
                var route=new StringBuilder();
                foreach(var s in songs.OrderBy(song=>song.Chu))
                {
                    Mai.Add(s.A,s);
                    if(s.B!=s.A)Mai.Add(s.B,s);
                    Chu.Add(s.Chu,s);
                    route.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,
                        "{0},{1},{2},{3}\n",s.A,s.B,s.Chu,s.Audio);
                }
                return Encoding.UTF8.GetBytes(route.ToString());
            }
        }

        internal bool Listening {get{return listen;}}
        internal Catalog RemoteCatalog {get{var p=index;return p==null?null:p.Other;}}
        internal CatalogMatch Match {get{var p=index;return p==null?null:p.Match;}}
        internal bool NewEnabled {get{var p=index;return p!=null && p.Enabled;}}
        internal void SetCatalog(Catalog catalog)
        {
            if(catalog!=null && catalog.Mai!=mai) throw new ArgumentException("请选择本机游戏对应的曲库");
            wantedCatalog=catalog??Catalog.None(mai);
        }
        internal void AllowNew(bool enabled)
        {
            var p=index;
            if(!listen || p==null || !Connected || (enabled && p.Match.NewSongs.Length==0))return;
            permission=new Vote{For=p.Match,Enabled=enabled};
        }

        bool PendingChange()
        {
            var p=index;var vote=permission;
            return p==null || p.Local!=wantedCatalog ||
                (listen && vote!=null && vote.For==p.Match && vote.Enabled!=p.Enabled);
        }
        void Synchronize(Wire wire)
        {
            if(Current!=0) throw new InvalidOperationException("拼机中不能切换曲库");
            Status="正在核对两台机的曲库";
            var before=index;
            var next=new PeerIndex{Local=wantedCatalog};
            next.LocalBytes=next.Local.Encode();
            next.OtherBytes=wire.ExchangeCatalog(next.LocalBytes);
            bool same=before!=null && before.LocalBytes.SequenceEqual(next.LocalBytes) &&
                      before.OtherBytes.SequenceEqual(next.OtherBytes);
            next.Other=same?before.Other:Catalog.Decode(next.OtherBytes,!mai);
            next.Match=same?before.Match:Catalog.Compare(mai?next.Local:next.Other,mai?next.Other:next.Local);
            if(listen)
            {
                var vote=permission;
                next.Enabled=same && vote!=null && vote.For==next.Match && vote.Enabled && next.Match.NewSongs.Length>0;
                wire.Send(new long[]{SyncVote,next.Enabled?1:0});
            }
            else
            {
                var message=wire.Receive();
                if(message[0]!=SyncVote || message[1]<0 || message[1]>1 ||
                   (message[1]==1 && next.Match.NewSongs.Length==0))
                    throw new InvalidDataException("临时曲目确认不一致");
                next.Enabled=message[1]==1;
            }
            Song[] songs=next.Match.Open(next.Enabled);
            wire.Agree(next.Enabled,next.Populate(songs));
            // Test links can share a process. Keep their song registries private.
            if(publishLive)Song.SetLive(songs);
            if(mai)bus.SetAvailability(next.Mai.Where(kv=>!kv.Value.Blocked).Select(kv=>kv.Key).OrderBy(i=>i).ToArray());
            index=next;
            peerPending=false;
            clock=new Clock();
            if(!next.Local.Valid || !next.Other.Valid)Say("有一台机尚未完成扫描，未核实的部分沿用内置曲库");
            Say("双方共有 "+next.Match.Shared.Length+" 首，新增 "+next.Match.NewSongs.Length+
                " 首"+(next.Enabled?"（本次连接临时开放）":next.Match.NewSongs.Length>0?"（待确认）":""));
        }

        void ForgetCatalog()
        {
            permission=null;
            index=null;
            peerPending=false;
            if(publishLive)Song.SetLive(null);
            if(mai)bus.SetAvailability(null);
        }

        Song FindSong(int id,bool gameMai)
        {
            Song song;
            var p=index;
            return p!=null && (gameMai?p.Mai:p.Chu).TryGetValue(id,out song)?song:null;
        }
        bool IsKnownCut(int id)
        {
            return Song.BuiltIn.Any(s=>s.Blocked && (mai?(s.A==id||s.B==id):s.Chu==id));
        }
        void RequestSync(Wire wire)
        {
            var frame=new long[12];
            frame[11]=SyncStart;
            wire.Send(frame);
            Synchronize(wire);
        }
    }
}

