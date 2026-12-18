using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        Catalog secondary,shownLibrary;
        CatalogMatch shownPair;
        bool shownAllowed,updatingLocal,descending;
        LocalSongs songList;
        Button localRandom,localClear;
        readonly System.Windows.Forms.Timer localSearch=new System.Windows.Forms.Timer{Interval=72};
        readonly System.Windows.Forms.Timer cycle=new System.Windows.Forms.Timer{Interval=3500};
        Catalog OtherLibrary {
            get{
                var remote=link==null?null:link.RemoteCatalog;
                return remote!=null && remote.Valid?remote:secondary;
            }
        }
        Catalog Browsing {
            get{
                // The desktop prefers local artwork. A connected cabinet can
                // supply the second game's index if no local path is set.
                return (localGame.SelectedIndex==0)==Mai?local:
                    secondary!=null && secondary.Valid?secondary:OtherLibrary;
            }
        }
        void CreateLocalPage(){
            songList=new LocalSongs(this){
                Name="localSongs",Bounds=new Rectangle(14,118,804,418),
                Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Bottom|AnchorStyles.Top,
                Font=navLocal.Font,AccessibleName="曲目列表"
            };
            localCard.Controls.Add(songList);
            localClear=PageButton("localClear","清空筛选","link",7);
            localRandom=PageButton("localRandom","随机一首","tinted",8);
            localClear.SetBounds(434,22,108,40);
            localRandom.SetBounds(554,22,130,40);
            localClear.Anchor=localRandom.Anchor=localRefresh.Anchor;
            localClear.Visible=localRandom.Enabled=false;
            pageLocal.Controls.AddRange(new Control[]{localClear,localRandom});
            Bind(localClear,ClearLocalFilters,false);
            Bind(localRandom,delegate{
                if(localSearch.Enabled)FilterLocal();
                songList.PickRandom();
            },false);
            SetHint(localQuery,"搜曲名、作者、别名、版本或 ID");
            localGame.Items.AddRange(new[]{"舞萌 DX","中二节奏"});
            localGame.SelectedIndex=0;
            localOrder.Items.AddRange(new[]{"曲目 ID","曲名","定数","BPM","版本"});
            localOrder.SelectedIndex=0;
            localState.Items.AddRange(new[]{"全部状态","可拼机","不可拼机","待复核"});
            localState.SelectedIndex=0;
            localGame.SelectedIndexChanged+=delegate{if(ready){shownLibrary=null;SyncLocalPage();}};
            localSearch.Tick+=delegate{FilterLocal();};
            localQuery.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Modifiers!=Keys.None)return;
                if(e.KeyCode==Keys.Down || e.KeyCode==Keys.Enter){
                    if(localSearch.Enabled)FilterLocal();
                    songList.FocusFirst();
                }else if(e.KeyCode==Keys.Escape)localQuery.Clear();
                else return;
                e.Handled=e.SuppressKeyPress=true;
            };
            localQuery.TextChanged+=delegate{
                localSearch.Stop();
                if(!localQuery.Visible || localRows.Count<500 || localQuery.Text.Length==0)FilterLocal();
                else localSearch.Start();
            };
            foreach(var field in new[]{localType,localState,localOrder,localDiff,localGenre})
                field.SelectedIndexChanged+=delegate{FilterLocal();};
            Bind(localDirection,delegate{
                descending=!descending;localDirection.Text=descending?"↓":"↑";
                tip.SetToolTip(localDirection,descending?"改为升序":"改为降序");FilterLocal();
            },false);
            Bind(localRefresh,StartScan);
            cycle.Tick+=delegate{if(current==4 && Visible && WindowState!=FormWindowState.Minimized)songList.Rotate();};
            pageLocal.VisibleChanged+=delegate{cycle.Enabled=pageLocal.Visible;};
        }
        void ReleaseLocalPage(){
            localSearch.Dispose();cycle.Dispose();songList.ClearCovers();
        }
        sealed class LocalRow{
            internal CatalogTrack Song;
            internal Catalog.Words Words;
            internal string State,Alias;
            internal string[] Values;
            double[] ratings;
            internal double At(int slot){
                if(slot<0 || slot>=Values.Length)return -1;
                if(ratings==null){
                    ratings=new double[Values.Length];
                    for(int i=0;i<ratings.Length;i++)ratings[i]=Rating(Values[i]);
                }
                return ratings[slot];
            }
            static double Rating(string value){
                double n;
                if(!Double.TryParse(value.TrimEnd('+'),NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,out n))return -1;
                return value.EndsWith("+",StringComparison.Ordinal)?n+.5:n;
            }
        }
        // Group a snapshot once. Query edits and pairing updates reuse these
        // arrays without re-parsing charts or changing the canonical order.
        sealed class LocalIndex{
            internal readonly LocalRow[][] Groups;
            internal readonly string[] Genres;
            internal readonly List<LocalRow> Rows;
            internal LocalIndex(Catalog catalog){
                var tracks=catalog==null || !catalog.Valid?new CatalogTrack[0]:catalog.AllTracks;
                Genres=tracks.Select(t=>t.Genre).Where(x=>!String.IsNullOrWhiteSpace(x)).Distinct().OrderBy(x=>x).ToArray();
                Rows=tracks.Select(t=>new LocalRow{Song=t,Words=catalog.IndexFor(t),
                    Values=(String.IsNullOrEmpty(t.Constants)?t.Levels:t.Constants).Split('/')}).ToList();
                Groups=Rows.GroupBy(r=>r.Song.GroupId).OrderBy(g=>g.Key)
                    .Select(g=>g.OrderBy(r=>r.Song.Special).ThenBy(r=>r.Song.Id).ToArray()).ToArray();
            }
        }
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<Catalog,LocalIndex> localIndexes=
            new System.Runtime.CompilerServices.ConditionalWeakTable<Catalog,LocalIndex>();
        LocalIndex localIndex=new LocalIndex(null);
        List<LocalRow> localRows {get{return localIndex.Rows;}}
        int shownGame=-1;
        void SyncLocalPage(){
            if(local==null)return;
            Catalog c=Browsing;
            bool gameChange=shownGame!=localGame.SelectedIndex;
            if(!gameChange && shownLibrary==c && shownPair==match && shownAllowed==newEnabled)return;
            bool changed=gameChange || shownLibrary!=c;
            shownGame=localGame.SelectedIndex;
            bool mai=shownGame==0, valid=c!=null && c.Valid;
            var statusMap=PhoneHost.PairStates(mai,match,newEnabled);
            shownLibrary=c;shownPair=match;shownAllowed=newEnabled;
            updatingLocal=true;
            try{
                if(gameChange){
                    localQuery.Clear();
                    localType.Items.Clear();localDiff.Items.Clear();
                    localType.Items.AddRange(mai?new[]{"全部谱面","STD","DX","宴"}:new[]{"全部谱面","常规","WORLD’S END","其他特殊"});
                    localType.SelectedIndex=0;
                    localDiff.Items.AddRange(new[]{"BASIC","ADVANCED","EXPERT","MASTER",mai?"Re:MASTER":"ULTIMA"});
                    localDiff.SelectedIndex=3;
                }
                if(changed){
                    localIndex=c==null?new LocalIndex(null):localIndexes.GetValue(c,s=>new LocalIndex(s));
                    string genre=gameChange?"":localGenre.Text;
                    localGenre.Items.Clear();localGenre.Items.Add("全部分类");
                    localGenre.Items.AddRange(localIndex.Genres);
                    localGenre.SelectedIndex=Math.Max(0,localGenre.Items.IndexOf(genre));
                    songList.ClearCovers();
                }
                foreach(var row in localRows){
                    var t=row.Song;
                    string state;
                    if(t.Special || !statusMap.TryGetValue(t.Id,out state))state="none";
                    row.State=state;
                }
                localSub.Text=!valid?scanning?"正在读取曲库…":"在机台管理中选择"+(mai?"舞萌":"中二")+"的游戏目录，即可读取曲库":
                    (c!=secondary && c!=local?"对端机台  ":"本机  ")+c.Summary;
            }finally{updatingLocal=false;}
            FilterLocal();
        }
        void ClearLocalFilters(){
            if(updatingLocal || shownGame<0)return;
            updatingLocal=true;
            try{
                localQuery.Clear();
                localType.SelectedIndex=localState.SelectedIndex=localGenre.SelectedIndex=0;
            }finally{updatingLocal=false;}
            FilterLocal();
            localQuery.Focus();
        }
        void FilterLocal(){
            localSearch.Stop();
            if(updatingLocal || !ready || shownGame<0)return;
            string genre=localGenre.SelectedIndex<1?null:localGenre.Text;
            int type=localType.SelectedIndex,state=localState.SelectedIndex,slot=localDiff.SelectedIndex;
            var terms=Catalog.Terms(localQuery.Text);
            var groups=new List<LocalRow[]>(localIndex.Groups.Length);
            foreach(var original in localIndex.Groups){
                int kept=0;
                LocalRow[] filtered=null;
                foreach(var r in original){
                    var t=r.Song;
                    if(type>0 && (shownGame==0?t.Type=="STD"?1:t.Type=="DX"?2:3:!t.Special?1:t.Type=="WE"?2:3)!=type)continue;
                    if(state>0 && (r.State=="ok" || r.State=="trial"?1:r.State=="review"?3:2)!=state)continue;
                    if(genre!=null && t.Genre!=genre || !Catalog.ContainsAll(r.Words.Local,terms))continue;
                    r.Alias=terms.Length==0?"":r.Words.AliasHit(t.Aliases,terms);
                    if(filtered==null && r!=original[kept]){
                        filtered=new LocalRow[original.Length];Array.Copy(original,filtered,kept);
                    }
                    if(filtered!=null)filtered[kept]=r;
                    kept++;
                }
                if(kept==0)continue;
                var group=filtered??original;
                if(kept!=group.Length)Array.Resize(ref group,kept);
                groups.Add(group);
            }
            int order=localOrder.SelectedIndex;
            localDiff.Enabled=order==2;
            if(order==2){
                // Use the chart matching the requested difficulty and direction
                // as the first frame. Missing difficulties always sort last.
                for(int i=0;i<groups.Count;i++)if(groups[i].Length>1)
                    groups[i]=groups[i].OrderBy(r=>r.At(slot)<0).ThenBy(r=>r.At(slot)*(descending?-1:1)).ToArray();
            }
            Func<LocalRow[],IComparable> key=g=>{
                switch(order){
                    case 1:return g[0].Song.Title;
                    case 2:return g[0].At(slot);
                    case 3:return g[0].Song.Bpm;
                    case 4:return g[0].Song.Version;
                    default:return g[0].Song.GroupId;
                }
            };
            LocalRow[][] result;
            if(order==0){
                if(descending)groups.Reverse();
                result=groups.ToArray();
            }else{
                var sorted=groups.OrderBy(g=>order==2 && g[0].At(slot)<0 || order==3 && g[0].Song.Bpm<=0);
                result=(descending?sorted.ThenByDescending(key):sorted.ThenBy(key)).ThenBy(g=>g[0].Song.Id).ToArray();
            }
            localFooter.Text=result.Length+" 首乐曲，"+result.Sum(g=>g.Length)+" 组谱面";
            localRandom.Enabled=result.Length>0;
            localClear.Visible=type>0 || state>0 || genre!=null || localQuery.Text.Length!=0;
            songList.ResetRows(result);
            if(pageLocal.Visible){cycle.Stop();cycle.Start();}
        }

        sealed partial class LocalSongs : Control
        {
            readonly MainWindow window;
            // One timer for short transitions and completed background reads.
            // The outer 3.5 s timer remains the sole owner of chart changes.
            readonly FrameTimer motion;
            readonly Axis scroll=new Axis();
            readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
            readonly Dictionary<string,Bitmap> covers=new Dictionary<string,Bitmap>(StringComparer.OrdinalIgnoreCase);
            readonly Queue<string> order=new Queue<string>();
            sealed class Load
            {
                internal Catalog Source;
                internal int Side;
                internal string Path;
                internal System.Threading.Tasks.Task<Bitmap> Read;
            }
            readonly List<Load> pending=new List<Load>(3);
            LocalRow[][] rows=new LocalRow[0][];
            int offset,frame,previousFrame,pick=-1,over=-1,leaving=-1,drag=-1,chart;
            long hoverAt,barAt,rotateAt;
            float hover=1,priorHover,bar,barFrom,barGoal,phase=1;
            Point pointer;
            bool inside;
            int X(int n){return window.Px(n);}
            int RowHeight {get{return Math.Max(1,X(94));}}
            int MaxScroll {get{return Math.Max(0,rows.Length*RowHeight-Height);}}
            bool Animate {get{return Visible && window.WindowState!=FormWindowState.Minimized &&
                SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast;}}
            Rectangle Gutter {get{return new Rectangle(Width-X(13),0,X(13),Height);}}
            internal LocalSongs(MainWindow owner){
                window=owner;motion=owner.CreateFrameTimer();ResizeRedraw=true;TabStop=true;
                SetStyle(ControlStyles.Selectable|ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|
                         ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque,true);
                motion.Tick+=Advance;
            }
            internal void ResetRows(LocalRow[][] data){
                if(drag>=0)Capture=false;
                rows=data;frame=offset=chart=0;scroll.Jump(0);
                if(slots!=null)Array.Clear(slots,0,slots.Length);
                phase=hover=1;over=leaving=pick=-1;
                PointAtPointer(false);
                Invalidate();
            }
#if TEST_HOST
            internal void CheckOrder(int count,bool desc){
                if(rows.Sum(g=>g.Length)!=count)throw new InvalidOperationException("Missing rows");
                double previous=desc?Double.MaxValue:0;
                bool missing=false;
                foreach(var g in rows){
                    double value=g[0].At(3);
                    if(value<0){missing=true;continue;}
                    if(missing || (desc?value>previous:previous>value))throw new InvalidOperationException("MASTER order");
                    previous=value;
                }
            }
            internal void CheckVariants(int id){
                var g=rows.Single(r=>r[0].Song.GroupId==id);
                if(!g.Any(r=>r.Song.Special) || g.All(r=>r.Song.Special))throw new InvalidOperationException("Grouped variants");
                Console.WriteLine("PASS "+id+" "+String.Join(" / ",g.Select(r=>r.Song.Id+" "+r.Song.SpecialLabel)));
            }
#endif
            void Dirty(int index){
                if(index<0 || index>=rows.Length)return;
                int y=index*RowHeight-offset;
                if(y<Height && y+RowHeight>0)Invalidate(new Rectangle(0,y,Width-X(13),RowHeight));
            }
            void DirtyVariants(){
                for(int i=Clamped/RowHeight;i<rows.Length && i*RowHeight-offset<Height;i++)
                    if(i!=pick && rows[i].Length>1)Dirty(i);
            }
            internal void Rotate(){
                previousFrame=frame;
                frame=frame==Int32.MaxValue?0:frame+1;
                phase=1;
                for(int i=Clamped/RowHeight;i<rows.Length && i*RowHeight-offset<Height;i++){
                    if(i==pick || rows[i].Length<2)continue;
                    if(Animate){rotateAt=clock.ElapsedMilliseconds;phase=0;motion.Start();}
                    DirtyVariants();
                    break;
                }
            }
            internal void ClearCovers(){
                foreach(var image in covers.Values)if(image!=null)image.Dispose();
                covers.Clear();order.Clear();ReleaseStrip();
            }
            protected override void Dispose(bool disposing){
                if(disposing){
                    motion.Dispose();
                    foreach(var job in pending)job.Read.ContinueWith(t=>{
                        if(t.Status==System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result!=null)t.Result.Dispose();
                    },System.Threading.Tasks.TaskScheduler.Default);
                    pending.Clear();
                    ClearCovers();
                }
                base.Dispose(disposing);
            }
            static Bitmap RoundCover(Bitmap source,int radius){
                if(source==null)return null;
                var result=new Bitmap(source.Width,source.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                try{
                    using(var g=Graphics.FromImage(result))
                    using(var mask=Round(new Rectangle(Point.Empty,result.Size),radius))
                    using(var texture=new TextureBrush(source,WrapMode.TileFlipXY)){
                        g.SmoothingMode=SmoothingMode.AntiAlias;
                        g.PixelOffsetMode=PixelOffsetMode.Half;
                        g.FillPath(texture,mask);
                    }
                    return result;
                }catch{result.Dispose();throw;}
            }
            Bitmap Thumbnail(CatalogTrack song){
                if(!song.HasJacket)return null;
                Bitmap image;
                string path=song.JacketPath;
                if(covers.TryGetValue(path,out image))return image;
                if(window.closing || pending.Count>=3 || drag>=0 ||
                   pending.Any(j=>String.Equals(j.Path,path,StringComparison.OrdinalIgnoreCase)))return null;
                int side=X(72),radius=X(9);
                pending.Add(new Load{Source=window.shownLibrary,Path=path,Side=side,Read=System.Threading.Tasks.Task.Run(delegate{
                    try{
                        using(var source=Jacket.Thumbnail(song,side))return RoundCover(source,radius);
                    }catch(Exception){return null;}
                })});
                motion.Start();
                return null;
            }
            void ReceiveCovers(){
                bool freed=false;
                for(int i=pending.Count-1;i>=0;i--){
                    var job=pending[i];
                    if(!job.Read.IsCompleted)continue;
                    pending.RemoveAt(i);freed=true;
                    var result=job.Read.Result;
                    if(window.closing || window.shownLibrary!=job.Source || job.Side!=X(72)){
                        if(result!=null)result.Dispose();
                        continue;
                    }
                    if(order.Count>=96){
                        var oldest=order.Dequeue();
                        if(covers[oldest]!=null)covers[oldest].Dispose();
                        covers.Remove(oldest);
                    }
                    order.Enqueue(job.Path);covers.Add(job.Path,result);
                    if(result==null)continue;
                    for(int r=Clamped/RowHeight;r<rows.Length && r*RowHeight-offset<Height;r++){
                        var song=rows[r][ChartIndex(r)].Song;
                        if(String.Equals(job.Path,song.JacketPath,StringComparison.OrdinalIgnoreCase))
                            Invalidate(CoverAt(r*RowHeight-offset));
                    }
                }
                if(!freed || window.closing || !Visible)return;
                // Fill newly free worker slots without invalidating the list.
                for(int i=Clamped/RowHeight;i<rows.Length && i*RowHeight-offset<Height;i++){
                    var song=rows[i][ChartIndex(i)].Song;
                    if(song.HasJacket && !covers.ContainsKey(song.JacketPath))Thumbnail(song);
                    if(pending.Count==3)break;
                }
            }
            Rectangle CoverAt(int y){
                int side=X(72);
                return new Rectangle(X(9),y+(RowHeight-side)/2,side,side);
            }
            int ChartIndex(int i){return (i==pick?chart:phase<.5f?previousFrame:frame)%rows[i].Length;}
            static float Ease(long elapsed,int duration){
                if(elapsed>=duration)return 1;
                float tail=1-(float)elapsed/duration;
                return 1-tail*tail*tail;
            }
            void Advance(object sender,EventArgs e){
                double elapsed=clock.Elapsed.TotalMilliseconds;
                long now=(long)elapsed;
                if(scroll.Running){scroll.Sample(elapsed);PresentOffset();}
                if(hover<1){
                    hover=Ease(now-hoverAt,125);
                    Dirty(over);Dirty(leaving);
                    if(hover==1)leaving=-1;
                }
                if(bar!=barGoal){
                    float t=Ease(now-barAt,135);
                    bar=t==1?barGoal:barFrom+(barGoal-barFrom)*t;
                    Invalidate(Gutter);
                }
                if(phase<1){
                    phase=Math.Min(1,(now-rotateAt)/200f);
                    DirtyVariants();
                }
                if(pending.Count>0)ReceiveCovers();
                if(!scroll.Running && hover==1 && bar==barGoal && phase==1 && pending.Count==0)
                    motion.Stop();
            }
            int Clamped {get{return Math.Max(0,Math.Min(MaxScroll,offset));}}
            void PresentOffset(){
                int next=(int)Math.Round(scroll.Value);
                if(offset==next)return;
                offset=next;PointAtPointer(false);Invalidate();
            }
            internal void FinishScroll(){
                if(!scroll.Running)return;
                scroll.Jump(scroll.Goal);PresentOffset();
            }
            void ScrollTo(double y,int duration){
                scroll.Move(y,MaxScroll,0,clock.Elapsed.TotalMilliseconds,Animate?duration:0);
                if(scroll.Running)motion.Start();else PresentOffset();
            }
            Rectangle Thumb {
                get{
                    int h=Math.Min(Height,Math.Max(X(29),(int)((long)Height*Height/Math.Max(1,rows.Length*RowHeight))));
                    int w=(int)Math.Round(X(5)+(X(7)-X(5))*bar);
                    int y=(int)Math.Round((double)Clamped*(Height-h)/Math.Max(1,MaxScroll));
                    return new Rectangle(Width-X(6)-w/2,y,w,h);
                }
            }
            protected override void OnFontChanged(EventArgs e){
                if(window!=null)ClearCovers();
                base.OnFontChanged(e);
            }
            protected override void OnResize(EventArgs e){
                base.OnResize(e);
                if(window==null)return;
                ReleaseStrip();ScrollTo(offset,0);
                PointAtPointer(false);
            }
            protected override void OnMouseWheel(MouseEventArgs e){
                if(MaxScroll<=0 || e.Delta==0 || drag>=0){base.OnMouseWheel(e);return;}
                var handled=e as HandledMouseEventArgs;
                if(handled!=null)handled.Handled=true;
                int lines=SystemInformation.MouseWheelScrollLines;
                if(lines==0)return;
                double step=lines<0?Height:Math.Min(Height,RowHeight*lines/3.0);
                scroll.Wheel(e.Delta,-e.Delta*step/SystemInformation.MouseWheelScrollDelta,MaxScroll,
                    X(16),clock.Elapsed.TotalMilliseconds,Animate,window.BeginWheelInput());
                PresentOffset();
                if(scroll.Running)motion.Start();
            }
            void PointAtPointer(bool ease){
                bool onBar=MaxScroll>0 && (drag>=0 || (inside && Gutter.Contains(pointer)));
                float goal=onBar?1:0;
                if(barGoal!=goal){
                    barFrom=bar;barGoal=goal;barAt=clock.ElapsedMilliseconds;
                    if(Animate)motion.Start();else bar=goal;
                    Invalidate(Gutter);
                }
                int index=inside && !onBar && ClientRectangle.Contains(pointer) && pointer.Y+offset>=0?(pointer.Y+offset)/RowHeight:-1;
                if(index>=rows.Length)index=-1;
                if(over!=index){
                    Dirty(leaving);Dirty(over);
                    leaving=over;priorHover=hover;over=index;
                    if(ease && Animate && !scroll.Running){
                        hover=0;hoverAt=clock.ElapsedMilliseconds;motion.Start();
                    }else{hover=1;leaving=-1;}
                    Dirty(over);
                }
                Cursor next=index>=0?Cursors.Hand:Cursors.Default;
                if(Cursor!=next)Cursor=next;
            }
            protected override void OnMouseLeave(EventArgs e){
                base.OnMouseLeave(e);inside=false;PointAtPointer(true);
            }
            protected override void OnMouseMove(MouseEventArgs e){
                pointer=e.Location;inside=ClientRectangle.Contains(pointer);
                if(drag>=0){
                    ScrollTo((e.Y-drag)*(double)MaxScroll/Math.Max(1,Height-Thumb.Height),0);
                    return;
                }
                PointAtPointer(true);
            }
            protected override void OnMouseCaptureChanged(EventArgs e){
                base.OnMouseCaptureChanged(e);
                if(!Capture && drag>=0){
                    drag=-1;PointAtPointer(true);
                    Invalidate(Gutter);
                    for(int i=Clamped/RowHeight;i<rows.Length && i*RowHeight-offset<Height;i++)
                        Invalidate(CoverAt(i*RowHeight-offset));
                }
            }
            protected override void OnMouseUp(MouseEventArgs e){
                if(e.Button==MouseButtons.Left && drag>=0)Capture=false;
                base.OnMouseUp(e);
            }
            protected override void OnMouseDown(MouseEventArgs e){
                if(e.Button!=MouseButtons.Left)return;
                Focus();
                pointer=e.Location;inside=true;
                int hit=e.Y+offset;
                ScrollTo(offset,0);
                if(Gutter.Contains(pointer) && MaxScroll>0){
                    var thumb=Thumb;
                    if(e.Y>=thumb.Top && e.Y<thumb.Bottom){drag=e.Y-thumb.Y;Capture=true;Invalidate(Gutter);}
                    else ScrollTo(offset+(e.Y<thumb.Y?-Height:Height),145);
                    PointAtPointer(false);
                    return;
                }
                if(hit<0)return;
                int i=hit/RowHeight;
                if(i<rows.Length)SelectRow(i,pick==i?1:0);
                else ResumeRotation();
            }
            protected override bool IsInputKey(Keys key){
                switch(key){
                    case Keys.Up:case Keys.Down:case Keys.Left:case Keys.Right:
                    case Keys.Home:case Keys.End:case Keys.PageUp:case Keys.PageDown:
                    case Keys.Enter:case Keys.Escape:return true;
                    default:return base.IsInputKey(key);
                }
            }
            readonly Random shuffle=new Random();
            internal void PickRandom(){
                if(rows.Length==0)return;
                int next=shuffle.Next(pick<0 || rows.Length==1?rows.Length:rows.Length-1);
                if(pick>=0 && rows.Length>1 && next>=pick)next++;
                Focus();SelectRow(next,0);
            }
            internal void FocusFirst(){
                if(rows.Length==0)return;
                Focus();SelectRow(0,0);
            }
            void SelectRow(int i,int step){
                if(i<0 || i>=rows.Length)return;
                Dirty(pick);
                if(i!=pick)chart=ChartIndex(i);
                pick=i;chart=(chart+step+rows[i].Length)%rows[i].Length;
                Dirty(pick);
                var t=rows[pick][chart].Song;
                window.localFooter.Text=String.Join("   /   ",new[]{"#"+t.Id,t.Artist,t.Genre,t.Version,t.Pack,
                    t.Bpm>0?t.Bpm+" BPM":"",rows[pick].Length>1?(chart+1)+" / "+rows[pick].Length+"   ← → 切谱":""}
                    .Where(x=>x!=""));
                int y=Math.Max((i+1)*RowHeight-Height,Math.Min(Clamped,i*RowHeight));
                ScrollTo(y,Math.Abs(y-offset)>Height*2?0:110);
            }
            void ResumeRotation(){
                Dirty(pick);pick=-1;
                window.localFooter.Text=rows.Length+" 首乐曲，"+rows.Sum(g=>g.Length)+" 组谱面";
            }
            protected override void OnKeyDown(KeyEventArgs e){
                int first=Math.Min(rows.Length-1,(Clamped+RowHeight-1)/RowHeight);
                int i=pick<0?first:pick,page=Math.Max(1,Height/RowHeight);
                switch(e.KeyCode){
                    case Keys.Up:SelectRow(pick<0?first:pick-1,0);break;
                    case Keys.Down:SelectRow(pick<0?first:pick+1,0);break;
                    case Keys.Left:SelectRow(i,-1);break;
                    case Keys.Right:case Keys.Enter:SelectRow(i,1);break;
                    case Keys.Escape:ResumeRotation();window.localQuery.Focus();window.localQuery.SelectAll();break;
                    case Keys.Home:SelectRow(0,0);break;
                    case Keys.End:SelectRow(rows.Length-1,0);break;
                    case Keys.PageUp:SelectRow(Math.Max(0,i-page),0);break;
                    case Keys.PageDown:SelectRow(Math.Min(rows.Length-1,i+page),0);break;
                    default:base.OnKeyDown(e);return;
                }
                e.Handled=e.SuppressKeyPress=true;
            }
            static readonly Color[] levels={
                Color.FromArgb(47,125,74),Color.FromArgb(166,98,23),Color.FromArgb(185,59,79),
                Color.FromArgb(117,64,179),Color.FromArgb(146,91,162),Color.FromArgb(86,92,111)
            };
            void PaintEmpty(Graphics g){
                bool missing=window.localRows.Count==0;
                var p=window.palette;
                int mid=Height/2;
                if(Height>=X(142)){
                    var saved=g.Save();
                    g.TranslateTransform(Width/2,mid-X(22));
                    g.ScaleTransform(X(100)/100f,X(100)/100f);
                    g.RotateTransform(-18);
                    Circle(g,Mix(p.Card,p.Lemon,.045f),-42,-42,84);
                    Circle(g,p.Tint,-32,-32,64);
                    using(var pen=new Pen(Mix(p.Card,p.Lemon,.62f),1.75f)){
                        pen.StartCap=pen.EndCap=LineCap.Round;
                        g.DrawEllipse(pen,-31,-31,62,62);
                        g.DrawEllipse(pen,-10,-10,20,20);
                        for(int r=17;r<=24;r+=6){
                            g.DrawArc(pen,-r,-r,2*r,2*r,27,52);
                            g.DrawArc(pen,-r,-r,2*r,2*r,207,52);
                        }
                        Circle(g,p.Lemon,-3,-3,6);
                        Circle(g,p.Card,5,12,33);
                        pen.Color=p.Lemon;
                        if(missing){
                            g.DrawLine(pen,21,21,21,36);
                            g.DrawLine(pen,14,28,28,28);
                        }else{
                            g.DrawEllipse(pen,12,19,14,14);
                            g.DrawLine(pen,24,31,30,37);
                        }
                    }
                    g.Restore(saved);
                    mid+=X(42);
                }
                Caption(g,missing?"暂未读取曲库":"没有符合条件的乐曲",Font,
                    new Rectangle(0,mid-X(15),Width,X(30)),p.Quiet,true);
            }
            // Row i lives in slot i % capacity. A pixel scroll copies one or
            // two contiguous spans, even when the first row is partly hidden.
            struct RowStamp {
                internal LocalRow Row;
                internal Theme Palette;
                internal Bitmap Image;
                internal Color Surface;
            }
            int paintedOffset;
            RowStamp[] slots;
            BufferedGraphics strip;
            BufferedGraphicsContext stripContext;
            [DllImport("gdi32.dll")]
            static extern bool BitBlt(IntPtr target,int x,int y,int w,int h,IntPtr source,int sx,int sy,int operation);

            void ReleaseStrip(){
                if(strip!=null){strip.Dispose();strip=null;}
                if(stripContext!=null){stripContext.Dispose();stripContext=null;}
                slots=null;
            }
            bool PrepareStrip(Graphics target,int width,int height){
                if(strip!=null)return true;
                int count=(Height+height-1)/height+2;
                var size=new Size(width,height*count);
                if((long)width*size.Height*4>32*1024*1024)return false;
                try{
                    stripContext=new BufferedGraphicsContext{MaximumBuffer=size};
                    strip=stripContext.Allocate(target,new Rectangle(Point.Empty,size));
                    slots=new RowStamp[count];
                    return true;
                }catch(OutOfMemoryException){ReleaseStrip();return false;}
                catch(ExternalException){ReleaseStrip();return false;}
            }
            bool CopyStrip(Graphics g,Rectangle area){
                if(area.IsEmpty || area.Width<=0 || area.Height<=0)return true;
                int length=slots.Length*RowHeight,src=(area.Top+offset)%length;
                int first=Math.Min(area.Height,length-src);
                const int copy=0x00CC0020;
                IntPtr from=strip.Graphics.GetHdc();
                try{
                    IntPtr to=g.GetHdc();
                    try{
                        return BitBlt(to,area.Left,area.Top,area.Width,first,from,area.Left,src,copy) &&
                            (first==area.Height || BitBlt(to,area.Left,area.Top+first,area.Width,area.Height-first,from,area.Left,0,copy));
                    }finally{g.ReleaseHdc(to);}
                }finally{strip.Graphics.ReleaseHdc(from);}
            }
            void PaintRows(Graphics g,Rectangle area,int width,bool cached){
                int h=RowHeight;
                for(int i=(area.Top+offset)/h;i<rows.Length && i*h-offset<area.Bottom;i++){
                    int index=ChartIndex(i);
                    var row=rows[i][index];
                    var image=Thumbnail(row.Song);
                    var p=window.palette;
                    float warmth=i==over?hover:i==leaving?priorHover*(1-hover):0;
                    Color surface=i==pick?p.Tint:warmth>0?Mix(p.Card,p.Soft,warmth):p.Card;
                    bool rotating=i!=pick && rows[i].Length>1 && phase<1;
                    if(!cached){
                        PaintRow(g,i,index,i*h-offset,width,surface,image,rotating);
                        continue;
                    }
                    int slot=i%slots.Length;
                    var hit=slots[slot];
                    if(!rotating && hit.Row==row && hit.Palette==p && hit.Image==image && hit.Surface==surface)
                        continue;
                    var layer=strip.Graphics;
                    layer.SmoothingMode=SmoothingMode.None;
                    using(var b=new SolidBrush(p.Card))layer.FillRectangle(b,0,slot*h,width,h);
                    PaintRow(layer,i,index,slot*h,width,surface,image,rotating);
                    slots[slot]=new RowStamp{Row=rotating?null:row,Palette=p,Image=image,Surface=surface};
                }
            }
            void PaintRow(Graphics g,int i,int index,int y,int w,Color surface,Bitmap image,bool rotating){
                var p=window.palette;var group=rows[i];var row=group[index];var t=row.Song;
                var cover=CoverAt(y);
                int radius=X(9),padding=cover.Left-X(1);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                if(surface!=p.Card){
                    int left=cover.Left-padding;
                    var active=new Rectangle(left,cover.Top-padding,w-left*2,cover.Height+padding*2);
                    Solid(g,surface,active,radius+padding,Color.Empty);
                }
                if(image!=null){
                    if(image.Size==cover.Size)g.DrawImageUnscaled(image,cover.Location);
                    else g.DrawImage(image,cover);
                }else{
                    Solid(g,p.Soft,cover,radius,Color.Empty);
                    Caption(g,"♫",window.localTitle.Font,cover,p.Lemon,true);
                }
                int x=X(97),space=w-x-X(148);
                // Keep the jacket and shared title still. Fade and lift
                // just the chart data around the mid-point of the swap.
                float amount=rotating?Math.Abs(phase*2-1):1;
                amount=1-(1-amount)*(1-amount);
                int shift=(int)Math.Round((1-amount)*X(4)*(phase<.5f?-1:1));
                bool titleChanges=rotating && group[previousFrame%group.Length].Song.Title!=group[frame%group.Length].Song.Title;
                var muted=Mix(surface,p.Quiet,amount);
                Caption(g,t.Title,Font,new Rectangle(x,y+X(7)+(titleChanges?shift:0),space,X(26)),
                    titleChanges?Mix(surface,p.Ink,amount):p.Ink,false);
                string alias=String.IsNullOrEmpty(row.Alias)?"":"别名「"+row.Alias+"」    ";
                Caption(g,"#"+t.Id+"    "+alias+t.Artist,window.localFooter.Font,new Rectangle(x,y+X(32)+shift,space,X(21)),
                    alias.Length==0?muted:Mix(surface,p.Lemon,amount),false);
                int cy=y+X(58)+shift;
                string type=t.Type=="UTAGE"?"宴":t.Type;
                Caption(g,type,Font,new Rectangle(x,cy,X(42),X(23)),Mix(surface,p.Lemon,amount),false);
                x+=X(47);
                var label=Mix(surface,Color.White,amount);
                for(int j=0;j<(t.Special?1:row.Values.Length);j++){
                    string val=t.Special?t.SpecialLabel:row.Values[j];
                    if(String.IsNullOrEmpty(val) || val=="-")continue;
                    if(val.EndsWith(".0",StringComparison.Ordinal))val=val.Substring(0,val.Length-2);
                    int width=X(t.Special?86:49);
                    var rect=new Rectangle(x,cy,width,X(22));
                    var fill=t.Special?levels[t.Type=="UTAGE"?1:5]:j==4 && t.Type=="CHU"?Color.FromArgb(56,55,73):levels[Math.Min(j,5)];
                    Solid(g,Mix(surface,fill,amount),rect,X(11),Color.Empty);
                    Caption(g,val,window.localFooter.Font,rect,label,true);
                    x+=width+X(5);
                }
                // Keep short WE sets on one line at desktop widths.
                if(t.Type=="CHU" && !t.Special && group.Length>1){
                    int count=0;
                    foreach(var r in group)if(r.Song.Type=="WE")count++;
                    if(x+count*X(43)<w-X(124))foreach(var star in group){
                        if(star.Song.Type!="WE")continue;
                        var badge=new Rectangle(x,cy,X(38),X(22));
                        Solid(g,Mix(surface,levels[5],amount),badge,X(11),Color.Empty);
                        Caption(g,star.Song.SpecialLabel,window.localFooter.Font,badge,label,true);
                        x+=X(43);
                    }
                }
                string text=row.State=="ok"?"可拼机":row.State=="trial"?"临时开放":row.State=="review"?"待复核":"不可拼机";
                var area=new Rectangle(w-X(124),y+X(16),X(111),X(28));
                var ink=row.State=="ok" || row.State=="trial"?p.Lemon:row.State=="review"?p.Warn:p.Quiet;
                float state=rotating && group[previousFrame%group.Length].State!=group[frame%group.Length].State?amount:1;
                Solid(g,Mix(surface,Mix(p.Card,ink,.09f),state),area,X(8),Color.Empty);
                Caption(g,text,window.localFooter.Font,area,Mix(surface,ink,state),true);
                string info=group.Length>1?(index+1)+" / "+group.Length:t.Bpm>0?t.Bpm+" BPM":t.Genre;
                Caption(g,info,window.localFooter.Font,new Rectangle(area.Left,cy,area.Width,X(22)),muted,true);
            }
            protected override void OnPaint(PaintEventArgs e){
                Graphics g=e.Graphics;var p=window.palette;
                var clip=Rectangle.Intersect(ClientRectangle,e.ClipRectangle);
                if(clip.Width<=0 || clip.Height<=0)return;
                // An antialiased clear blends the top and left pixels with the previous frame.
                g.SmoothingMode=SmoothingMode.None;
                int w=Gutter.Left;
                var area=Rectangle.Intersect(clip,new Rectangle(0,-offset,w,rows.Length*RowHeight));
                bool any=area.Width>0 && area.Height>0;
                bool cached=any && Math.Abs(offset-paintedOffset)<Height && PrepareStrip(g,w,RowHeight);
                if(any)paintedOffset=offset;
                if(cached){
                    PaintRows(g,area,w,true);
                    cached=CopyStrip(g,area);
                }
                using(var b=new SolidBrush(p.Card)){
                    if(!cached)g.FillRectangle(b,clip);
                    else{
                        if(clip.Top<area.Top)g.FillRectangle(b,clip.Left,clip.Top,clip.Width,area.Top-clip.Top);
                        if(clip.Bottom>area.Bottom)g.FillRectangle(b,clip.Left,area.Bottom,clip.Width,clip.Bottom-area.Bottom);
                        if(clip.Right>area.Right)g.FillRectangle(b,area.Right,area.Top,clip.Right-area.Right,area.Height);
                    }
                }
                if(rows.Length==0){
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    PaintEmpty(g);base.OnPaint(e);
                    return;
                }
                if(any && !cached)PaintRows(g,area,w,false);
                if(MaxScroll>0 && clip.IntersectsWith(Gutter)){
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    Solid(g,Mix(p.Track,p.Accent,drag>=0?1:bar*.7f),Thumb,X(4),Color.Empty);
                }
                base.OnPaint(e);
            }
        }
    }
}
