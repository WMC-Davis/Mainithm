using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Mainithm
{
    internal sealed class CatalogTrack
    {
        internal readonly int Id;
        internal readonly string Title,Artist;
        internal string Genre="",Version="",Pack="",Aliases="",Levels="",Type="";
        internal string Constants="",SpecialLabel="";
        internal int Bpm=0,Cost=1,GroupId;
        internal bool Special;
        // Local paths are not part of the wire or HTTP formats.
        internal string JacketPath;
        internal bool HasJacket {get{return !String.IsNullOrEmpty(JacketPath);}}
        internal CatalogTrack(int id,string title,string artist)
        {
            Id=id;Title=title??"";Artist=artist??"";
        }
        internal void SetType(bool mai)
        {
            if(GroupId==0)GroupId=mai && Id%10000!=0?Id%10000:Id;
            if(mai)Type=Special?"UTAGE":Id>=10000?"DX":"STD";
            else if(!Special || Type!="WE")Type="CHU";
        }
    }

    // One scan of one cabinet. Do not transfer filenames, account information,
    // or game assets. A missing scan and an intentionally empty catalog differ.
    internal sealed partial class Catalog
    {
        internal const int MaxBytes=2097152;
        const int MaxRows=20000, MaxText=2048;
        const uint Format=0x3243544d; // MTC2
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        internal readonly bool Mai,Valid;
        // AllTracks is the browsing index. Only ordinary charts can enter
        // the cross-title match and provisional-track logic below.
        internal readonly CatalogTrack[] Tracks,AllTracks;
        internal readonly string Summary;
        internal Catalog(bool mai,params CatalogTrack[] tracks):this(mai,tracks,true,null) {}
        Catalog(bool mai,CatalogTrack[] tracks,bool valid,string info)
        {
            Mai=mai;Valid=valid;AllTracks=tracks.OrderBy(x=>x.Id).ToArray();
            if(AllTracks.Length>MaxRows)throw new InvalidDataException("曲目数量无效");
            int previous=0;
            foreach(CatalogTrack row in AllTracks) {
                if(row.Id<=previous || row.Id>=(row.Special?1000000:mai?20000:10000) ||
                    row.GroupId<0 || row.GroupId>=1000000 || String.IsNullOrWhiteSpace(row.Title) ||
                    row.Cost<1 || row.Cost>2 || (!mai && row.Cost!=1) || row.Bpm<0 || row.Bpm>9999)
                    throw new InvalidDataException("曲库编号、曲名或谱面信息无效");
                previous=row.Id;
                row.SetType(mai);
            }
            Tracks=AllTracks.Where(t=>!t.Special).ToArray();
            Summary=info??(AllTracks.Length+" 份本地谱面");
        }
        internal static Catalog None(bool mai,Dictionary<int,List<string>> user=null)
        {
            var rows=new List<CatalogTrack>();
            foreach(var s in Song.BuiltIn) {
                foreach(int id in mai ? (s.A==s.B?new[]{s.A}:new[]{s.A,s.B}):new[]{s.Chu}) {
                    var t=new CatalogTrack(id,s.Title,"");
                    t.Aliases=Aliases(mai,t.Title,"",user,id,mai?id%10000:id);
                    rows.Add(t);
                }
            }
            return new Catalog(mai,rows.ToArray(),false,"未读取本地曲库，显示内置曲目");
        }
        static void WriteText(BinaryWriter w,string s)
        {
            byte[] data=Utf8.GetBytes(s??"");
            if(data.Length>MaxText) throw new InvalidDataException("曲库字段过长");
            w.Write((ushort)data.Length);w.Write(data);
        }
        static string ReadText(BinaryReader r)
        {
            int len=r.ReadUInt16();
            if(len>MaxText) throw new InvalidDataException("曲库字段过长");
            byte[] data=r.ReadBytes(len);
            if(data.Length!=len) throw new EndOfStreamException();
            string s=Utf8.GetString(data);
            if(s.Any(Char.IsControl)) throw new InvalidDataException("曲库字段含控制字符");
            return s;
        }
        internal byte[] Encode()
        {
            using(var buffer=new MemoryStream())
            using(var w=new BinaryWriter(buffer,Utf8)) {
                w.Write(Format);w.Write(Mai);w.Write(Valid);w.Write(Valid?AllTracks.Length:0);
                if(Valid) foreach(var t in AllTracks) {
                    w.Write(t.Id);w.Write((ushort)t.Bpm);w.Write((byte)t.Cost);
                    w.Write(t.GroupId);w.Write((byte)(!t.Special?0:t.Type=="WE"?2:1));
                    WriteText(w,t.Title);WriteText(w,t.Artist);WriteText(w,t.Pack);
                    WriteText(w,t.Genre);WriteText(w,t.Version);WriteText(w,t.Levels);WriteText(w,t.Aliases);
                    WriteText(w,t.Constants);WriteText(w,t.SpecialLabel);
                    if(buffer.Length>MaxBytes) throw new InvalidDataException("曲库索引超过 2 MiB");
                }
                w.Flush();
                return buffer.ToArray();
            }
        }
        internal static Catalog Decode(byte[] data,bool mai)
        {
            if(data==null || data.Length<10 || data.Length>MaxBytes) throw new InvalidDataException("曲库长度无效");
            using(var input=new MemoryStream(data,false))
            using(var r=new BinaryReader(input,Utf8)) {
                if(r.ReadUInt32()!=Format || r.ReadByte()!=(mai?1:0)) throw new InvalidDataException("曲库设备或格式不匹配");
                byte valid=r.ReadByte();int count=r.ReadInt32();
                if(valid>1 || count<0 || count>MaxRows || (valid==0 && count!=0))
                    throw new InvalidDataException("曲目数量无效");
                var tracks=new CatalogTrack[count];
                for(int i=0;i<count;i++) {
                    int id=r.ReadInt32(),bpm=r.ReadUInt16(),cost=r.ReadByte();
                    int groupId=r.ReadInt32(),kind=r.ReadByte();
                    if(groupId<=0 || kind>(mai?1:2))throw new InvalidDataException("谱面分类无效");
                    tracks[i]=new CatalogTrack(id,ReadText(r),ReadText(r)){
                        GroupId=groupId,Special=kind!=0,Type=kind==2?"WE":"",
                        Bpm=bpm,Cost=cost,Pack=ReadText(r),Genre=ReadText(r),Version=ReadText(r),
                        Levels=ReadText(r),Aliases=ReadText(r),Constants=ReadText(r),SpecialLabel=ReadText(r)
                    };
                }
                if(input.Position!=input.Length) throw new InvalidDataException("曲库内容不完整");
                return valid==1 ? new Catalog(mai,tracks):None(mai);
            }
        }
        internal static CatalogMatch Compare(Catalog a,Catalog b)
        {
            if(a==null || b==null || a.Mai==b.Mai) throw new InvalidDataException("请使用一份舞萌和一份中二曲库");
            return a.Mai ? new CatalogMatch(a,b) : new CatalogMatch(b,a);
        }
    }

    internal sealed class CatalogMatch
    {
        internal readonly Song[] Shared,NewSongs,Missing;
        internal Song[] Open(bool allowNew)
        {
            return allowNew ? Shared.Concat(NewSongs).ToArray() : Shared;
        }
        static string Key(string title)
        {
            // Only the spelling pairs already reviewed in tools/catalog.py
            // are aliases for routing. Custom search terms never influence IDs.
            var key=Song.SearchKey(title);
            if(key=="結んで開いて羅刹と骸")return "結ンデ開イテ羅刹ト骸";
            if(key=="トリドリ⇒モリモリ! lovely fruits☆")return "トリドリ⇒モリモリ!lovely fruits☆";
            return key;
        }
        static bool Present(Dictionary<int,CatalogTrack> table,int id,string key)
        {
            CatalogTrack entry;
            return table.TryGetValue(id,out entry) && Key(entry.Title)==key;
        }
        internal CatalogMatch(Catalog mai,Catalog chu)
        {
            var m=mai.Tracks.ToDictionary(x=>x.Id);
            var c=chu.Tracks.ToDictionary(x=>x.Id);
            var mapped=new List<Song>();
            var missing=new List<Song>();
            var knownTitles=new HashSet<string>();
            var knownMai=new HashSet<int>();
            var knownChu=new HashSet<int>();
            foreach(var s in Song.BuiltIn) {
                string key=Key(s.Title);
                knownTitles.Add(key);knownMai.Add(s.A%10000);knownMai.Add(s.B%10000);knownChu.Add(s.Chu);
                bool a=Present(m,s.A,key),b=Present(m,s.B,key);
                if((!a && !b)|| !Present(c,s.Chu,key)){missing.Add(s);continue;}
                // Narrow STD/DX pairs to only the chart actually installed.
                if(a && b) mapped.Add(s);
                else {
                    int id=a?s.A:s.B;
                    mapped.Add(new Song(s.Title,id,id,s.Chu,s));
                }
            }
            Shared=mapped.ToArray();Missing=missing.ToArray();
            var candidates=new List<Song>();
            if(mai.Valid && chu.Valid) {
                var other=chu.Tracks.ToLookup(x=>Key(x.Title));
                foreach(var group in mai.Tracks.GroupBy(x=>Key(x.Title))) {
                    if(knownTitles.Contains(group.Key))continue;
                    CatalogTrack[] left=group.ToArray(),right=other[group.Key].ToArray();
                    if(right.Length!=1 || knownChu.Contains(right[0].Id) || left.Length>2 ||
                       left.Any(x=>knownMai.Contains(x.Id%10000) || x.Id%10000!=left[0].Id%10000))continue;
                    string artist=Song.SearchKey(right[0].Artist);
                    if(artist.Length==0 || left.Any(x=>Song.SearchKey(x.Artist)!=artist))continue;
                    candidates.Add(new Song(left[0].Title,left[0].Id,left[left.Length-1].Id,right[0].Id,null));
                }
            }
            NewSongs=candidates.ToArray();
        }
    }
}

