using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Mainithm
{
    internal static class AliasChecks
    {
        static void Assert(bool ok,string reason){
            if(!ok)throw new Exception("Alias search: "+reason);
        }
        internal static void Run(){
            // The imported ordinals (1107/838/813) differ from the cabinet IDs.
            const string raven="Raven Emperor",error="the EmpErroR";
            var user=new Dictionary<int,List<string>>{
                {11306,new List<string>{"本地谱面名","鸦皇"}},
                {1306,new List<string>{"本地曲名","本地谱面名"}}
            };
            var names=Catalog.Aliases(true,raven,"RAVEN",user,11306,1306).Split('|');
            Assert(names.Contains("渡鸦之皇") && names.Count(s=>s=="鸦皇")==1 && names.Contains("本地曲名") &&
                names.Count(s=>s=="本地谱面名")==1,"DX, group and built-in aliases");
            Assert(Catalog.Aliases(true,"other","",user,1107,1107)=="","CSV ordinals are not installed IDs");
            string path=Path.GetTempFileName();
            try{
                string contents="mai\t833\t"+String.Join("|",Enumerable.Range(1,22).Select(i=>"店内别称"+i))+
                    "\nchu\t833\t不应跨机\n";
                File.WriteAllText(path,contents,Encoding.UTF8);
                var fallback=Catalog.Scan(true,"","",path).Tracks.Single(t=>t.Id==833);
                Assert(fallback.Aliases.Contains("店内别称22") && fallback.Aliases.Contains("刘禹锡三年理白帝") &&
                    !fallback.Aliases.Contains("不应跨机") && File.ReadAllText(path)==contents,"custom TSV preserved");
            }finally{File.Delete(path);}
            user[11306]=Enumerable.Range(0,100).Select(i=>new String('界',30)+i).ToList();
            string large=Catalog.Aliases(true,raven,"",user,11306,1306);
            var complete=new HashSet<string>(names.Concat(user[11306]),StringComparer.OrdinalIgnoreCase);
            Assert(large.Length>0 && Encoding.UTF8.GetByteCount(large)<=2048 && large.Split('|').All(complete.Contains),
                "UTF-8 wire limit");
            var mai=new Catalog(true,
                new CatalogTrack(11306,raven,""){Aliases=String.Join("|",names)},
                new CatalogTrack(833,error,""){Aliases=Catalog.Aliases(true,error)});
            var chu=new Catalog(false,new CatalogTrack(1058,error,""){Aliases=Catalog.Aliases(false,error)});
            var copy=Catalog.Decode(mai.Encode(),true);
            var other=Catalog.Decode(chu.Encode(),false);
            Assert(copy.Tracks[0].Aliases.Contains("跳棋") && copy.Tracks[1].Aliases.Contains("鸦皇") &&
                other.Tracks[0].Aliases.Contains("皇帝"),"peer alias round trip");
            string phone=PhoneHost.AliasFixture(copy,other);
            Assert(phone.Contains("渡鸦之皇") && phone.Contains("刘禹锡三年理白帝") && phone.Contains("本地曲名") &&
                phone.Contains("jmt"),"phone library JSON");
            string key=Catalog.SearchIndex("チルノ\tSØLIPS\tRaven Emperor");
            Assert(Catalog.Terms("ちるの ＳＯＬＩＰＳ raven-emperor").All(key.Contains) &&
                !key.Contains("solipsraven"),"typed search normalization");
            Assert(Catalog.SearchIndex("甲 乙|＿|ＲＡＶＥＮ－ＥＭＰＥＲＯＲ\tカタカナ")=="甲乙\t_\travenemperor\tかたかな" &&
                !Catalog.ContainsAll(Catalog.SearchIndex("甲|乙"),Catalog.Terms("甲乙")),"field separators and symbol aliases");
            MainWindow.VerifyAliasSearch(copy,other);
            Console.WriteLine("PASS title aliases, user TSV, desktop libraries, peer round trip and phone JSON");
        }
    }
    internal sealed partial class PhoneHost
    {
        internal static string AliasFixture(Catalog mai,Catalog chu){
            var states=new Dictionary<int,string>();
            return Encoding.UTF8.GetString(Json(new{songs=Library(mai,states),other=Library(chu,states,true)}));
        }
    }
    internal sealed partial class MainWindow
    {
        internal static void VerifyAliasSearch(Catalog mai,Catalog chu){
            using(var f=new MainWindow()){
                f.loading=true;f.role.SelectedIndex=0;f.local=mai;f.secondary=chu;
                f.Reindex();
                f.query.Text="渡鸦之皇";f.RenderRows();
                if(f.grid.Count!=1)throw new Exception("Linked library alias");
                f.query.Text="跳棋 833";f.RenderRows();
                if(f.grid.Count!=1)throw new Exception("Linked alias plus ID");
                f.localGame.SelectedIndex=0;f.SyncLocalPage();
                f.localQuery.Text="鸦皇";f.FilterLocal();
                f.songList.VerifyAliasId(11306,"鸦皇");
                var original=f.localIndex;
                f.songList.VerifySelectionKeys();
                f.localGame.SelectedIndex=1;f.SyncLocalPage();
                f.localQuery.Text="皇帝";f.FilterLocal();
                f.songList.VerifyAliasId(1058,"皇帝");
                f.localGame.SelectedIndex=0;f.SyncLocalPage();
                if(f.localIndex!=original)throw new Exception("Local index was rebuilt on game switch");
                f.local=new Catalog(true,
                    new CatalogTrack(72,"Mixed",""){Aliases="同名|白谱",Constants="-/-/-/13.4/-"},
                    new CatalogTrack(10072,"Mixed",""){Aliases="同名|新谱",Constants="-/-/-/14.1/-"});
                f.SyncLocalPage();
                f.localOrder.SelectedIndex=2;f.descending=true;
                f.localQuery.Text="同名";f.FilterLocal();
                f.songList.VerifyAliasId(10072,"同名",2);
                f.localQuery.Text="白谱";f.FilterLocal();
                f.songList.VerifyAliasId(72,"白谱");
                f.localQuery.Text="新谱";f.FilterLocal();
                f.songList.VerifyAliasId(10072,"新谱");
                f.localQuery.Clear();f.localOrder.SelectedIndex=0;f.FilterLocal();
                f.songList.VerifyAliasId(72,"",2);
            }
        }
        sealed partial class LocalSongs
        {
            internal void VerifyAliasId(int id,string hint,int variants=1){
                if(rows.Length!=1 || rows[0].Length!=variants || rows[0][0].Song.Id!=id ||
                    rows[0][0].Alias!=hint)throw new Exception("Local library alias "+id);
            }
            internal void VerifySelectionKeys(){
                FocusFirst();
                if(pick!=0)throw new Exception("First search result not selected");
                OnKeyDown(new KeyEventArgs(Keys.Escape));
                if(pick!=-1 || window.localQuery.Text!="鸦皇")throw new Exception("Return to query");
            }
        }
    }
}
