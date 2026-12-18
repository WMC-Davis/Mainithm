using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Threading.Tasks;
using System.Xml;

namespace Mainithm
{
    internal sealed partial class Catalog
    {
        // Search only. The clients CSV numbers are ordinals, not cabinet IDs.
        // Only the operator's separate aliases.tsv is keyed by installed ID.
        static readonly Dictionary<string,string> BuiltInAliases=LoadAliases();
        static Dictionary<string,string> LoadAliases()
        {
            var result=new Dictionary<string,string>();
            using(var stream=typeof(Catalog).Assembly.GetManifestResourceStream("Mainithm.Aliases.tsv")){
                if(stream==null)return result;
                using(var reader=new StreamReader(stream,Encoding.UTF8)){
                    string line;
                    while((line=reader.ReadLine())!=null){
                        var p=line.Split('\t');
                        if(p.Length!=3 || (p[0]!="mai" && p[0]!="chu"))throw new InvalidDataException("别名表格式错误");
                        string key=p[0]+"\t"+Song.SearchKey(p[1]);
                        string prior;
                        result[key]=result.TryGetValue(key,out prior)?prior+"|"+p[2]:p[2];
                    }
                }
            }
            return result;
        }
        static readonly Dictionary<string,string> Common=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"雷切-RAIKIRI-","雷切|raikiri"},{"sølips","solips"},{"蜘蛛の糸","蜘蛛丝|蜘蛛之糸|蜘蛛之丝"},
            {"ジングルベル","圣诞|圣诞歌|铃儿响叮当|jingle bells"},
            {"ラストピースに祝福と栄光を","祝福荣光|祝福与荣光|最后一块拼图"},
            {"PANDORA PARADOXXX","潘多拉|潘多拉悖论|ppp"},{"World Vanquisher","世征|世界征服者|wv"},
            {"TiamaT:F minor","提亚马特|tiamat|f小调"},{"7thSense","第七感|7th sense"},
            {"Garakuta Doll Play","玩具狂想曲|garakuta"},{"B.B.K.K.B.K.K.","bbkkbkk"},
            {"ウミユリ海底譚","海百合海底谭|海百合|umiyuri"},{"花と、雪と、ドラムンベース。","花雪|花雪鼓"},
            {"Caliburne ～Story of the Legendary sword～","圣剑|咖喱棒|caliburne"},
            {"エンジェル ドリーム","天使之梦|angel dream"},{"ナイト・オブ・ナイツ","骑士之夜|night of knights"},
            {"チルノのパーフェクトさんすう教室","琪露诺的完美算术教室|完美算术教室|⑨"},
            {"六兆年と一夜物語","六兆年与一夜物语|六兆年"},{"千本桜","千本樱|senbonzakura"},
            {"初音ミクの消失","初音未来的消失|消失"},{"初音ミクの激唱","初音未来的激唱|激唱"},
            {"砂の惑星","砂之行星"},{"神っぽいな","神似|像神一样呐"},{"グッバイ宣言","再见宣言"},
            {"ロキ","ROKI"},{"夜に駆ける","向夜晚奔去|夜驱"},{"シャルル","夏露露|charles"},
            {"脳漿炸裂ガール","脑浆炸裂少女"},{"ロストワンの号哭","丧失一号的恸哭|lost one's weeping"}
        };
        static string Clean(string source)
        {
            if(String.IsNullOrWhiteSpace(source))return "";
            var sb=new StringBuilder();bool gap=false;
            foreach(char c in source) {
                if(Char.IsWhiteSpace(c) || Char.IsControl(c)){gap=sb.Length!=0;continue;}
                if(gap)sb.Append(' ');
                gap=false;sb.Append(c);
            }
            return sb.ToString();
        }
        // Keep text matching separate from Song.SearchKey's stricter routing
        // rules. Like the phone, fold kana and separators within each field.
        // Fold one delimited record in one Unicode normalization pass. Keep
        // field boundaries so adjacent aliases never form a spurious match.
        internal static string SearchIndex(string value)
        {
            string key=Song.SearchKey(value);
            var result=new StringBuilder(key.Length);
            int start=0,offset=0;
            for(int i=0;i<=key.Length;i++){
                if(i==key.Length || key[i]=='\t' || key[i]=='|'){
                    if(result.Length==offset)result.Append(key,start,i-start);
                    if(i<key.Length)result.Append('\t');
                    start=i+1;offset=result.Length;
                    continue;
                }
                char c=key[i];
                if(Char.IsWhiteSpace(c) || "·・-_:/\\".IndexOf(c)>=0)continue;
                result.Append(c>='ァ' && c<='ヶ'?(char)(c-96):c);
            }
            return result.ToString();
        }
        internal static string[] Terms(string query)
        {
            var words=query.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            for(int i=0;i<words.Length;i++)words[i]=SearchIndex(words[i]).Replace('\t','|');
            return words;
        }
        internal static bool ContainsAll(string index,string[] terms)
        {
            foreach(var term in terms)if(!index.Contains(term))return false;
            return true;
        }
        // Indexes belong to this immutable snapshot. Scanned tracks are indexed
        // before publication. Fallback and peer tracks are indexed on demand.
        internal sealed class Words
        {
            internal readonly string Local,Linked;
            readonly string names,other;
            internal Words(CatalogTrack t){
                names=SearchIndex(t.Aliases);
                Linked=SearchIndex(t.Artist)+"\t"+names;
                other=SearchIndex(String.Join("\t",t.Id,t.GroupId,t.Title,t.Artist,t.Genre,t.Version,
                    t.Pack,t.Bpm,t.Type,t.SpecialLabel));
                Local=other+"\t"+names;
            }
            internal string AliasHit(string aliases,string[] terms){
                foreach(string term in terms){
                    if(other.Contains(term))continue;
                    int offset=names.IndexOf(term,StringComparison.Ordinal);
                    if(offset<0)continue;
                    int start=0;
                    for(int i=0;i<offset;i++)if(names[i]=='\t'){
                        start=aliases.IndexOf('|',start)+1;
                        if(start==0)return "";
                    }
                    int end=aliases.IndexOf('|',start);
                    return end<0?aliases.Substring(start):aliases.Substring(start,end-start);
                }
                return "";
            }
        }
        readonly Dictionary<int,Words> search=new Dictionary<int,Words>();
        internal Words IndexFor(CatalogTrack track)
        {
            Words found;
            if(!search.TryGetValue(track.Id,out found))search.Add(track.Id,found=new Words(track));
            return found;
        }
        internal static string Aliases(bool mai,string title,string sort="",
            Dictionary<int,List<string>> user=null,int id=0,int groupId=0)
        {
            string common,builtIn;
            var aliases=new List<string>();
            if(!String.IsNullOrWhiteSpace(sort))aliases.Add(sort);
            List<string> names;
            if(user!=null){
                if(user.TryGetValue(id,out names))aliases.AddRange(names);
                if(groupId!=id && user.TryGetValue(groupId,out names))aliases.AddRange(names);
            }
            if(Common.TryGetValue(title,out common))aliases.AddRange(common.Split('|'));
            if(BuiltInAliases.TryGetValue((mai?"mai\t":"chu\t")+Song.SearchKey(title),out builtIn))
                aliases.AddRange(builtIn.Split('|'));
            // Never cut a UTF-8 sequence or a whole name in half. Keep the
            // operator's aliases ahead of community aliases in the wire budget.
            var result=new StringBuilder();
            int remaining=MaxText;
            foreach(string value in aliases.Select(Clean).Distinct(StringComparer.OrdinalIgnoreCase)){
                if(value.Length==0 || value.Length>128)continue;
                int bytes=Utf8.GetByteCount(value)+(result.Length>0?1:0);
                if(bytes>remaining)continue;
                if(result.Length!=0)result.Append('|');
                result.Append(value);remaining-=bytes;
            }
            return result.ToString();
        }
        static Dictionary<int,List<string>> ReadAliases(bool mai,string file)
        {
            var result=new Dictionary<int,List<string>>();
            try {
                if(!File.Exists(file)||new FileInfo(file).Length>2*1024*1024)return result;
                foreach(string line in File.ReadLines(file,Encoding.UTF8)) {
                    string[] parts=line.Split(new[]{'\t','|'},StringSplitOptions.None);
                    int id;
                    if(parts.Length<3 || !String.Equals(parts[0].Trim(),mai?"mai":"chu",StringComparison.OrdinalIgnoreCase)
                       || !Int32.TryParse(parts[1],out id))continue;
                    List<string> names;
                    if(!result.TryGetValue(id,out names))result[id]=names=new List<string>();
                    names.AddRange(parts.Skip(2));
                }
            } catch(IOException){}catch(UnauthorizedAccessException){}
            return result;
        }
        static string Read(XmlNode root,string path)
        {
            var node=root.SelectSingleNode(path);return node==null?"":Clean(node.InnerText);
        }
        static int Number(string text,int fallback=0)
        {
            int value;return Int32.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out value)?value:fallback;
        }
        static bool Yes(string value){return value=="1" || value.Equals("true",StringComparison.OrdinalIgnoreCase);}
        static bool FileIssue(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is SecurityException ||
                e is ArgumentException || e is NotSupportedException || e is XmlException;
        }
        static int BpmOf(string chart)
        {
            try {
                var bytes=new byte[1024];int n;
                using(var input=File.Open(chart,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))n=input.Read(bytes,0,bytes.Length);
                foreach(string line in Encoding.ASCII.GetString(bytes,0,n).Split('\n')) {
                    if(!line.StartsWith("BPM_DEF",StringComparison.Ordinal))continue;
                    var fields=line.Split(new[]{' ','\t','\r'},StringSplitOptions.RemoveEmptyEntries);
                    double bpm;
                    if(fields.Length>=2 && Double.TryParse(fields[1],NumberStyles.Float,CultureInfo.InvariantCulture,out bpm)
                       && bpm>0 && bpm<9999)return (int)Math.Round(bpm);
                }
            }catch(Exception e){if(!FileIssue(e))throw;}
            return 0;
        }
        class Entry
        {
            internal int Id;
            internal string Path,Pack;
            internal CatalogTrack Track;
            internal bool Error;
        }
        static XmlElement Metadata(string path)
        {
            var settings=new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1048576 };
            var xml=new XmlDocument {XmlResolver=null};
            using(var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
            using(var reader=XmlReader.Create(stream,settings))xml.Load(reader);
            return xml.DocumentElement;
        }
        static void IndexVersions(string pack,bool mai,Dictionary<int,string> versions)
        {
            string kind=mai?"musicVersion":"releaseTag";
            foreach(string dir in Directories(Path.Combine(pack,kind))){
                string path=Path.Combine(dir,kind+".xml");
                if(!File.Exists(path))continue;
                try {
                    var root=Metadata(path);
                    if(root==null)continue;
                    int id=Number(Read(root,"name/id"),-1);
                    string label=Read(root,mai?"genreName":"titleName");
                    if(id>=0 && label.Length>0 && label.Length<=150)versions[id]=label;
                }catch(Exception e){if(!FileIssue(e))throw;}
            }
        }
        static void IndexMaiArt(string pack,Dictionary<int,string> artwork)
        {
            foreach(string kind in new[]{"jacket","jacket_s"}){
                string path=Path.Combine(pack,"AssetBundleImages",kind);
                if(!Directory.Exists(path))continue;
                foreach(string file in Directory.EnumerateFiles(path,"ui_jacket_*.ab")){
                    string name=Path.GetFileNameWithoutExtension(file);
                    string suffix=name.Substring("ui_jacket_".Length);
                    if(suffix.EndsWith("_s",StringComparison.OrdinalIgnoreCase))suffix=suffix.Substring(0,suffix.Length-2);
                    int id=Number(suffix);
                    if(id>0)artwork[id]=file;
                }
            }
        }
        static string LocalCover(string dir,string filename)
        {
            if(String.IsNullOrEmpty(filename) || filename.IndexOfAny(Path.GetInvalidFileNameChars())>=0)return null;
            string ext=Path.GetExtension(filename).ToLowerInvariant();
            if(ext!=".dds" && ext!=".png" && ext!=".jpg" && ext!=".jpeg")return null;
            string path=Path.Combine(dir,filename);
            return File.Exists(path)?path:null;
        }
        static void Parse(Entry item,bool mai,Dictionary<int,List<string>> aliases,Dictionary<int,string> versions,
                          Dictionary<int,string> artwork)
        {
            try {
                var root=Metadata(item.Path);
                if(root==null || root.Name!="MusicData"){item.Error=true;return;}
                int id=Number(Read(root,"name/id"));
                if(id<=0 || id>=1000000)return;
                item.Id=id;
                string title=Read(root,"name/str");
                if(title.Length==0 || Yes(Read(root,mai?"disable":"disableFlag")))return;
                string genre=Read(root,mai?"genreName/str":"genreNames/list/StringID/str");
                string stage=Read(root,"stageName/str");
                string tag=Read(root,"worldsEndTagName/id"),ex=Read(root,"exType"),kanji=Read(root,"utageKanjiName");
                bool we=!mai && ((tag!="" && tag!="-1") || ex=="2" || stage=="WORLD'S END");
                bool special=mai ? genre=="宴会場" || kanji!="" || id>=20000 : we || (ex!="" && ex!="0") || id>=10000;
                bool duet=mai && special && Number(Read(root,"utagePlayStyle"))==1;
                // Stage is the scene where CHU renders this song, not the
                // version in which the song was released.
                string version;
                if(!versions.TryGetValue(Number(Read(root,mai?"AddVersion/id":"releaseTagName/id"),-1),out version))
                    version=Read(root,mai?"AddVersion/str":"releaseTagName/str");
                if(version.Length==0)version=mai?Read(root,"releaseTagName/str"):stage;
                var levels=new[]{"-","-","-","-","-"};
                var constants=new[]{"-","-","-","-","-"};
                string folder=Path.GetDirectoryName(item.Path),chart=null;
                int index=-1;
                foreach(XmlNode sheet in root.SelectNodes(mai?"notesData/Notes":"fumens/MusicFumenData")) {
                    ++index;
                    var active=Read(sheet,mai?"isEnable":"enable");
                    if(active!="" && !Yes(active))continue;
                    string file=Path.GetFileName(Read(sheet,"file/path"));
                    if(file.Length==0 || !file.EndsWith(mai?".ma2":".c2s",StringComparison.OrdinalIgnoreCase))continue;
                    string full=Path.Combine(folder,file);
                    // In paired UTAGE charts Music.xml names the common stem.
                    // Both player files must be installed for the chart to work.
                    if(duet && !File.Exists(full)){
                        string stem=Path.Combine(folder,Path.GetFileNameWithoutExtension(file));
                        if(!File.Exists(stem+"_R.ma2"))continue;
                        full=stem+"_L.ma2";
                    }
                    if(!File.Exists(full))continue;
                    int slot=mai?index:Number(Read(sheet,"type/id"),index);
                    if(chart==null || slot==3)chart=full;
                    if(!mai && slot==5)we=special=true;
                    if(slot<0 || slot>4)continue;
                    int level=Number(Read(sheet,"level")),dec=Number(Read(sheet,"levelDecimal"));
                    if(level>0 && level<100 && dec>=0 && dec<(mai?10:100)){
                        levels[slot]=level.ToString(CultureInfo.InvariantCulture)+(dec>=(mai?6:50)?"+":"");
                        constants[slot]=(level+dec/(mai?10m:100m)).ToString("0.0#",CultureInfo.InvariantCulture);
                    }
                }
                if(chart==null)return;
                int groupId=mai?id%10000:id;
                if(special)groupId=Number(Read(root,mai?"cueName/id":"cueFileName/id"),groupId);
                if(groupId<=0 || groupId>=1000000)groupId=id;
                string specialLabel="";
                if(we){
                    int star=Number(Read(root,"starDifType"));
                    specialLabel=star>0?"☆"+star:"WE";
                }else if(mai && special){
                    var rating=constants.FirstOrDefault(x=>x!="-");
                    specialLabel=(kanji.Length==0?"宴":kanji)+(rating==null?"":" "+rating);
                }else if(special)specialLabel="特殊";
                string aliasTitle=mai && special?Read(root,"cueName/str"):title;
                if(aliasTitle.Length==0)aliasTitle=title;
                string artist=Read(root,"artistName/str"),sort=Read(root,"sortName");
                if(title.Length>500 || artist.Length>500 || genre.Length>500 || version.Length>500 || specialLabel.Length>96){item.Error=true;return;}
                int bpm=Number(Read(root,"bpm"));
                string cover=LocalCover(folder,Read(root,mai?"jacketFile/path":"jaketFile/path"));
                if(mai && cover==null && !artwork.TryGetValue(id,out cover))artwork.TryGetValue(groupId,out cover);
                if(cover==null)cover=LocalCover(folder,"jacket.png");
                item.Track=new CatalogTrack(id,title,artist){
                    GroupId=groupId,Special=special,Type=we?"WE":"",SpecialLabel=specialLabel,JacketPath=cover,
                    Pack=item.Pack,Version=version,Genre=genre,Aliases=Aliases(mai,aliasTitle,sort,aliases,id,groupId),
                    Bpm=bpm>0 && bpm<10000?bpm:BpmOf(chart),
                    Constants=String.Join("/",constants),Levels=String.Join("/",levels),Cost=mai && Number(Read(root,"longMusic"))>0 ? 2:1
                };
            }catch(Exception e){if(!FileIssue(e))throw;item.Error=true;}
        }
        static string[] Directories(string dir)
        {
            if(!Directory.Exists(dir))return new string[0];
            return Directory.GetDirectories(dir).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray();
        }
        static void AddRoot(List<string> packs,string folder)
        {
            if(!Directory.Exists(folder))return;
            // Accept a folder containing packages, a single Axxx/AMTx package,
            // or its music directory. Avoid walking arbitrary nested trees.
            string path=Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            if(String.Equals(Path.GetFileName(path),"music",StringComparison.OrdinalIgnoreCase))
                path=Path.GetDirectoryName(path);
            if(String.IsNullOrEmpty(path))return;
            if(Directory.Exists(Path.Combine(path,"music"))) packs.Add(path);
            else foreach(string child in Directories(path))
                if(Directory.Exists(Path.Combine(child,"music")))packs.Add(child);
        }
        internal static Catalog Scan(bool mai,string game,string extra)
        {
            return Scan(mai,game,extra,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"aliases.tsv"));
        }
        internal static Catalog Scan(bool mai,string game,string extra,string aliasFile)
        {
            var packs=new List<string>();
            int errors=0;
            if(!String.IsNullOrWhiteSpace(game)) {
                try {
                    string folder=Path.GetFullPath(game.Trim().Trim('"'));
                    if(File.Exists(folder))folder=Path.GetDirectoryName(folder);
                    string sub=Path.Combine(folder,mai?"Package":"bin");
                    if(Directory.Exists(sub) && !File.Exists(Path.Combine(folder,mai?"Sinmai.exe":"chusanApp.exe")))folder=sub;
                    var parent=Directory.GetParent(folder);
                    string outer=parent!=null?parent.FullName:folder;
                    if(mai)AddRoot(packs,Path.Combine(folder,@"Sinmai_Data\StreamingAssets"));
                    else {
                        AddRoot(packs,Path.Combine(outer,"data"));
                        AddRoot(packs,Path.Combine(folder,"data"));
                    }
                    foreach(string root in new[]{outer,folder})
                        foreach(string name in new[]{"opt","option"})AddRoot(packs,Path.Combine(root,name));
                }catch(Exception e){if(!FileIssue(e))throw;errors++;}
            }
            foreach(string path in (extra??"").Split(new[]{';','\n','\r'},StringSplitOptions.RemoveEmptyEntries)){
                try {AddRoot(packs,path.Trim().Trim('"'));}
                catch(Exception e){if(!FileIssue(e))throw;errors++;}
            }
            var entries=new List<Entry>();
            var versions=new Dictionary<int,string>();
            var artwork=new Dictionary<int,string>();
            var all=packs.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach(string pack in all) {
                try {IndexVersions(pack,mai,versions);}
                catch(Exception e){if(!FileIssue(e))throw;errors++;}
                if(mai){
                    try {IndexMaiArt(pack,artwork);}
                    catch(Exception e){if(!FileIssue(e))throw;errors++;}
                }
                try {
                    string label=Clean(Path.GetFileName(pack));
                    foreach(string dir in Directories(Path.Combine(pack,"music"))) {
                        string file=Path.Combine(dir,"Music.xml");
                        if(File.Exists(file))entries.Add(new Entry{Path=file,Pack=label});
                    }
                }catch(Exception e){if(!FileIssue(e))throw;errors++;}
            }
            var aliases=ReadAliases(mai,aliasFile);
            if(all.Length==0)return None(mai,aliases);
            Parallel.ForEach(entries,new ParallelOptions{MaxDegreeOfParallelism=4},r=>Parse(r,mai,aliases,versions,artwork));
            // Apply overrides strictly in package order irrespective of parse
            // completion order. A disabled or missing chart removes the old ID.
            var live=new Dictionary<int,CatalogTrack>();
            foreach(var row in entries) {
                if(row.Error)errors++;
                if(row.Id==0)continue;
                if(row.Track==null)live.Remove(row.Id);
                else {
                    CatalogTrack prior;
                    if(!row.Track.HasJacket && live.TryGetValue(row.Id,out prior) && row.Track.Title==prior.Title)
                        row.Track.JacketPath=prior.JacketPath;
                    live[row.Id]=row.Track;
                }
            }
            int groups=live.Values.Select(t=>t.GroupId).Distinct().Count();
            string summary=String.Format("{0} 首乐曲，{1} 组谱面，{2} 个资源包",groups,live.Count,all.Length);
            if(errors>0)summary+="，"+errors+" 项读取异常";
            var result=new Catalog(mai,live.Values.ToArray(),true,summary);
            foreach(var track in result.AllTracks)result.IndexFor(track);
            return result;
        }
    }
}

