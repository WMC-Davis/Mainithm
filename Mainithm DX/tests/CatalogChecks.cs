using System;
using System.Linq;
using System.IO;
using System.Text;

namespace Mainithm
{
    internal static class CatalogChecks
    {
        static void Assert(bool ok,string reason)
        {
            if(!ok)throw new Exception("Catalog: "+reason);
        }
        static CatalogTrack Track(int id,string title,string artist="test"){ return new CatalogTrack(id,title,artist); }
        static CatalogMatch Pair(CatalogTrack[] a,CatalogTrack[] b)
        {
            return Catalog.Compare(new Catalog(true,a),new Catalog(false,b));
        }
        static void Fixture(string dir,string pack,int id,bool mai,string tags,bool write)
        {
            string path=Path.Combine(dir,pack,"music","music"+id);
            Directory.CreateDirectory(path);
            string file="demo_03."+(mai?"ma2":"c2s");
            string inner="<file><path>"+file+"</path></file><level>12</level><levelDecimal>"+(mai?"7":"70")+"</levelDecimal>";
            string chart=mai?"<notesData><Notes><isEnable>true</isEnable>"+inner+"</Notes></notesData>":
                "<fumens><MusicFumenData><type><id>3</id></type><enable>true</enable>"+inner+"</MusicFumenData></fumens>";
            File.WriteAllText(Path.Combine(path,"Music.xml"),"<MusicData><name><id>"+id+
                "</id><str>测试曲 "+id+"</str></name><artistName><str>作者</str></artistName>"+tags+chart+"</MusicData>");
            if(write)File.WriteAllText(Path.Combine(path,file),"BPM_DEF\t198.000\t198.000\n");
        }
        internal static void Run()
        {
            var a=Catalog.None(true);var b=Catalog.None(false);
            var raw=Catalog.Compare(b,a);
            Assert(!a.Valid && !b.Valid && raw.NewSongs.Length==0 && raw.Shared.Length==Song.BuiltIn.Length,"fallback");
            Assert(Catalog.Compare(a,new Catalog(false)).Shared.Length==0,"scanned empty");
            var cut=Pair(new[]{Track(736,"World Vanquisher")},new[]{Track(464,"world vanquisher")});
            Assert(cut.Open(true).Single().Blocked,"audio policy");
            Assert(Pair(new[]{Track(19877,"World Vanquisher")},new[]{Track(6993,"World Vanquisher")}).Open(true).Length==0,"no remapped cut");
            var dxOnly=Pair(new[]{Track(10366,"oboro")},new[]{Track(3081,"oboro")});
            Assert(dxOnly.Shared.Single().A==10366 && dxOnly.Shared.Single().B==10366,"DX only");
            var add=Pair(new[]{Track(9877,"new song"),Track(19877,"NEW SONG")},new[]{Track(6993,"new song")});
            Assert(add.Open(false).Length==0 && add.Open(true).Single().Audio=="trial" &&
                add.NewSongs[0].B==19877 && add.NewSongs[0].A==9877,"opt-in only");
            Assert(Pair(new[]{Track(19877,"new song")},new[]{Track(6993,"new song","other")}).NewSongs.Length==0,"artist mismatch");
            Assert(Pair(new[]{Track(19877,"new song")},new[]{Track(6993,"new song"),Track(6994,"new song")}).NewSongs.Length==0,"collision");
            Assert(Pair(new[]{Track(736,"changed")},new[]{Track(464,"changed")}).Open(true).Length==0,"reused IDs");
            string root=Path.Combine(Path.GetTempPath(),"Mainithm-Catalog-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try {
                string mai=Path.Combine(root,"game","Package"),chu=Path.Combine(root,"cabinet","bin"),opt=Path.Combine(root,"extra");
                Directory.CreateDirectory(chu);Directory.CreateDirectory(mai);
                File.WriteAllText(Path.Combine(mai,"Sinmai.exe"),"");
                string songData=Path.Combine(mai,"Sinmai_Data","StreamingAssets");
                Fixture(songData,"A000",123,true,"",true);
                Fixture(songData,"A000",124,true,"<longMusic>1</longMusic><sortName>OTHER</sortName>",true);
                Fixture(Path.Combine(mai,"option"),"A002",123,true,"<disable>true</disable>",true);
                Fixture(Path.Combine(mai,"opt"),"A010",125,true,"",false);
                Fixture(opt,"AMT1",126,true,"",true);
                Fixture(opt,"AMT1",127,true,"<genreName><str>宴会場</str></genreName>",true);
                Fixture(opt,"AMT1",20012,true,"",true);
                Fixture(opt,"AMT1",100124,true,"<genreName><str>宴会場</str></genreName><utageKanjiName>即</utageKanjiName><cueName><id>124</id></cueName>",true);
                Fixture(opt,"AMT1",110124,true,"<utagePlayStyle>1</utagePlayStyle>",false);
                Fixture(opt,"AMT1",110125,true,"<utagePlayStyle>1</utagePlayStyle>",false);
                string duet=Path.Combine(opt,"AMT1","music","music110124");
                File.WriteAllText(Path.Combine(duet,"demo_03_L.ma2"),"");
                File.WriteAllText(Path.Combine(duet,"demo_03_R.ma2"),"");
                File.WriteAllText(Path.Combine(opt,"AMT1","music","music110125","demo_03_L.ma2"),"");
                var covers=Path.Combine(opt,"AMT1","AssetBundleImages","jacket_s");
                Directory.CreateDirectory(covers);
                File.WriteAllBytes(Path.Combine(covers,"ui_jacket_000124_s.ab"),new byte[4]);
                string alias=Path.Combine(root,"aliases.tsv");
                File.WriteAllText(alias,"mai\t124\t别名甲|别名乙\nchu\t124\t不应读取\n");
                var scan=Catalog.Scan(true,Path.Combine(mai,"Sinmai.exe"),opt,alias);
                Assert(scan.Valid && scan.Tracks.Select(x=>x.Id).SequenceEqual(new[]{124,126}),"base, overrides, extra, missing files");
                var first=scan.Tracks[0];
                Assert(first.Cost==2 && first.Bpm==198 && first.Aliases=="OTHER|别名甲|别名乙","long chart, bpm and alias metadata");
                var special=scan.AllTracks.Single(x=>x.Id==100124);
                Assert(special.GroupId==124 && special.Type=="UTAGE" && special.Special && special.SpecialLabel=="即 12.7" &&
                       special.HasJacket && special.Constants=="12.7/-/-/-/-" && first.Levels=="12+/-/-/-/-","utage grouped with its ordinary chart");
                Assert(special.Aliases=="别名甲|别名乙","special chart inherits group aliases");
                Assert(Jacket.Thumbnail(special,64)==null,"truncated jacket gracefully omitted");
                // Synthetic 8x8 UnityFS fixture with four solid color blocks,
                // raw LZMA1 texture data and an LZ4 directory. No game art.
                File.WriteAllBytes(special.JacketPath,Convert.FromBase64String(
                    "VW5pdHlGUwAAAAAGNS54LngAdGVzdAAAAAAAAAAAvQAAAFsAAABZAAAAQ/BKAAAAAAAAAAAAAAAAAAAAAAAA"+
                    "AAEAAACIAAAANwBBAAAAAgAAAAAAAAAAAAAAAAAAAEgAAAAEVGVzdAAAAAAAAAAASAAAAAAAAABAAAAAAFRl"+
                    "c3QucmVzUwBdAAAIAAAEADUdraOmJNScJZw+WJ6g4O9h8Z0TPPiYpiP9Y9JYrdeajmyfeeSP8WmAWh/9JXwA"));
                using(var image=Jacket.Thumbnail(special,16)){
                    Assert(image!=null && image.Width==16 && image.Height==16 &&
                           image.GetPixel(2,2).B>240 && image.GetPixel(2,13).R>240 && image.GetPixel(13,13).G>240,
                           "UnityFS BC7 thumbnail size, colors and orientation");
                }
                Assert(scan.AllTracks.Any(x=>x.Id==110124 && x.Special) && !scan.AllTracks.Any(x=>x.Id==110125),
                       "paired UTAGE chart requires both sides");
                var data=Path.Combine(root,"cabinet","data");
                Fixture(data,"A000",234,false,"<worldsEndTagName><id>9</id></worldsEndTagName><cueFileName><id>235</id></cueFileName><starDifType>5</starDifType>",true);
                Fixture(Path.Combine(chu,"option"),"A112",235,false,"<exType>0</exType><stageName><str>Stage</str></stageName><releaseTagName><id>0</id></releaseTagName>",true);
                Fixture(Path.Combine(chu,"opt"),"A102",236,false,"<exType>1</exType>",true);
                var tags=Path.Combine(data,"A000","releaseTag","releaseTag000000");
                Directory.CreateDirectory(tags);
                File.WriteAllText(Path.Combine(tags,"ReleaseTag.xml"),"<ReleaseTagData><name><id>0</id></name><titleName>CHUNITHM</titleName></ReleaseTagData>");
                var other=Catalog.Scan(false,chu,null,alias);
                Assert(other.Valid && other.Tracks.Single().Id==235,"CHU regular only");
                var we=Catalog.Decode(other.Encode(),false).AllTracks.Single(t=>t.Id==234);
                Assert(other.AllTracks.Length==3 && other.Tracks[0].Version=="CHUNITHM" && other.Tracks[0].Constants=="-/-/-/12.7/-" &&
                       we.Special && we.GroupId==235 && we.Type=="WE" && we.SpecialLabel=="☆5","release version, CHU constants and WE stars");
                Assert(Catalog.Compare(scan,new Catalog(false,Track(9876,special.Title,special.Artist))).NewSongs.Length==0,
                    "special charts are never candidates");
                var bytes=scan.Encode();
                var copy=Catalog.Decode(bytes,true);
                Assert(copy.Encode().SequenceEqual(bytes) && copy.Tracks[0].Cost==2 && copy.Tracks.Length==2 &&
                    copy.AllTracks.Any(x=>x.Id==100124 && x.Special) && copy.AllTracks.All(x=>!x.HasJacket) &&
                    !Encoding.UTF8.GetString(bytes).Contains(root),"wire roundtrip without local file paths");
                bool rejected=false;
                try {Catalog.Decode(bytes,false);}catch(InvalidDataException){rejected=true;}
                Assert(rejected,"reject other cabinet");
                rejected=false;
                try {Catalog.Decode(bytes.Concat(new byte[]{0}).ToArray(),true);}catch(InvalidDataException){rejected=true;}
                Assert(rejected,"reject extra data");
            }finally{
                if(Path.GetDirectoryName(Path.GetFullPath(root)).TrimEnd('\\')==Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') &&
                   Path.GetFileName(root).StartsWith("Mainithm-Catalog-",StringComparison.Ordinal))Directory.Delete(root,true);
            }
            Console.WriteLine("PASS local catalog, opt packs, chart activation, canonical pairs, trial gating, aliases, wire validation");
        }
#if CATALOG_TEST
        static void Main(string[] args)
        {
            Run();
            if(args.Length<2)return;
            Catalog mai=Catalog.Scan(true,args[0],"");
            Catalog chu=Catalog.Scan(false,args[1],args.Length>=3?args[2]:"");
            foreach(var side in new[]{mai,chu}) {
                var raw=side.Encode();
                Assert(Catalog.Decode(raw,side.Mai).Encode().SequenceEqual(raw),"local codec");
                Console.WriteLine("{0} {1} bytes {2}",side.Mai?"mai":"chu",side.Summary,raw.Length);
                Console.WriteLine("regular {0}, special {1}, local covers {2}",side.Tracks.Length,
                     side.AllTracks.Count(x=>x.Special),side.AllTracks.Count(x=>x.HasJacket));
                if(args.Length>3 && args[3]=="covers"){
                    int missing=0;
                    foreach(var t in side.AllTracks){
                        using(var image=Jacket.Thumbnail(t,96)){
                            if(image==null){
                                if(++missing<=10)Console.WriteLine("no thumbnail {0} {1}",t.Id,t.Title);
                            }else Assert(image.Width==96 && image.Height==96,"resized jacket");
                        }
                    }
                    Console.WriteLine("readable thumbnails {0}/{1}",side.AllTracks.Length-missing,side.AllTracks.Length);
                }
                foreach(var t in side.AllTracks.Where(x=>x.GroupId==(side.Mai?70:2477)))
                    Console.WriteLine("{0} {1} {2} {3} {4} {5}",t.Id,t.Title,t.Type,t.Constants,t.SpecialLabel,t.Version);
            }
            var pairs=Catalog.Compare(mai,chu);
            Console.WriteLine("shared {0} cut {1} unknown {2} missing {3}",pairs.Shared.Length,pairs.Shared.Count(x=>x.Blocked),pairs.NewSongs.Length,pairs.Missing.Length);
            foreach(var m in pairs.Missing.Take(10)) Console.WriteLine("missing "+m.Title);
            foreach(var n in pairs.NewSongs.Take(10)) Console.WriteLine("new "+n.Title);
            foreach(var d in pairs.Shared.Where(x=>x.Chu==2477 || x.Chu==3067 || (x.Chu>=3080 && x.Chu<=3083)))
                Console.WriteLine("{0} {1} {2} {3}",d.Title,d.A,d.Chu,d.Advice);
        }
#endif
    }
}

