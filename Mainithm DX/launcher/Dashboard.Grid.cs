using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        // The header and the visible slice of rows share an X origin. The
        // viewport moves in pixels, never in native ListView row increments.
        sealed partial class SongGrid : Control
        {
            static readonly string[] Titles={"乐曲","舞萌 ID","中二 ID","更新包","状态"};
            static readonly int[] Defaults={178,122,88,86,140};
            static readonly int[] Minimums={90,73,66,64,84};
            readonly int[] widths=new int[5];
            readonly MainWindow owner;
            readonly ScrollLane vertical,horizontal;
            readonly FrameTimer timer;
            readonly Stopwatch clock=Stopwatch.StartNew();
            readonly Axis across=new Axis(),down=new Axis();
            readonly Dictionary<string,int> badgeLengths=new Dictionary<string,int>();
            List<Row> data=new List<Row>();
            Font heading;
            Row firstPress;
            Rectangle body;
            int x,y,rowHeight,headerHeight,contentWidth,maxX,maxY;
            int selected=-1,hot=-1,cooling=-1,divider=-1,drag=-1,anchor,startWidth;
            Point pointer;
            bool inside,custom;
            double hoverAt,selectAt;
            float hover=1,lastHover,choice=1;

            internal SongGrid(MainWindow owner){
                this.owner=owner;
                timer=owner.CreateFrameTimer();
                timer.Tick+=Tick;
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
                    ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque|ControlStyles.Selectable|
                    ControlStyles.ResizeRedraw|ControlStyles.StandardClick|ControlStyles.StandardDoubleClick,true);
                AccessibleRole=AccessibleRole.Table;
                AccessibleName="联机曲库";
                TabStop=true;
                vertical=new ScrollLane(owner,true,v=>DragTo(false,v),d=>Wheel(d,false));
                horizontal=new ScrollLane(owner,false,v=>DragTo(true,v),d=>Wheel(d,true));
                Controls.AddRange(new Control[]{vertical,horizontal});
                FitColumns();
            }
            internal Row Selected {get{return selected>=0 && selected<Count?data[selected]:null;}}
            internal int Count {get{return data.Count;}}
            int X(int n){return owner.Px(n);}
            bool AnimateGrid {get{return Visible && owner.MotionEnabled;}}
            double Now {get{return clock.Elapsed.TotalMilliseconds;}}
            internal void SetRows(List<Row> rows){
                if(drag>=0)Capture=false;
                timer.Stop();
                data=rows??new List<Row>();
                selected=hot=cooling=-1;firstPress=null;
                choice=hover=1;
                across.Jump(0);down.Jump(0);
                LayoutGrid();
                owner.RefreshChoice();
            }
            internal void FitColumns(){
                custom=false;
                if(drag>=0)Capture=false;
                across.Jump(0);
                LayoutGrid();
            }
            void LayoutGrid(){
                int unit=Math.Max(1,X(41));
                if(rowHeight>0 && unit!=rowHeight){
                    down.Jump(down.Goal*unit/rowHeight);
                    custom=false;
                }
                rowHeight=unit;headerHeight=Math.Min(Height,X(36));
                int gutter=X(14),available=Math.Max(0,Width-gutter);
                if(!custom){
                    int remaining=available;
                    for(int i=1;i<widths.Length;i++){
                        widths[i]=X(Defaults[i]);remaining-=widths[i];
                    }
                    widths[0]=Math.Max(X(Defaults[0]),remaining);
                }
                contentWidth=0;
                foreach(int w in widths)contentWidth+=w;
                maxX=Math.Max(0,contentWidth-available);
                body=new Rectangle(0,headerHeight,available,
                    Math.Max(0,Height-headerHeight-(maxX>0?gutter:0)));
                maxY=Math.Max(0,Count*rowHeight-body.Height);
                vertical.SetBounds(available,body.Y,gutter,body.Height);
                horizontal.SetBounds(0,body.Bottom,available,gutter);
                across.Jump(Math.Min(maxX,across.Goal));
                down.Jump(Math.Min(maxY,down.Goal));
                Place(true);
                Invalidate();
            }
            protected override void OnSizeChanged(EventArgs e){
                base.OnSizeChanged(e);
                if(horizontal!=null)LayoutGrid();
            }
            protected override void OnFontChanged(EventArgs e){
                if(heading!=null){heading.Dispose();heading=null;}
                if(badgeLengths!=null)badgeLengths.Clear();
                base.OnFontChanged(e);
            }
            protected override void OnVisibleChanged(EventArgs e){
                base.OnVisibleChanged(e);
                if(!Visible && timer!=null && horizontal!=null){
                    inside=false;FinishScroll();
                }
            }
            protected override void Dispose(bool disposing){
                if(disposing){
                    if(timer!=null)timer.Dispose();
                    if(heading!=null)heading.Dispose();
                }
                base.Dispose(disposing);
            }

            internal void FinishScroll(){
                timer.Stop();
                across.Jump(across.Goal);down.Jump(down.Goal);
                choice=hover=1;
                Dirty(cooling);Dirty(hot);Dirty(selected);
                cooling=-1;
                Place(true);
            }
            void DragTo(bool sideways,int pixels){
                if(sideways)across.Jump(pixels);else down.Jump(pixels);
                Place(false);
            }
            void Place(bool force){
                int left=(int)Math.Round(across.Value),top=(int)Math.Round(down.Value);
                bool horizontalChange=left!=x;
                if(!force && !horizontalChange && top==y)return;
                x=left;y=top;
                vertical.SetRange(maxY,body.Height,y);
                horizontal.SetRange(maxX,body.Width,x);
                PointAt(false);
                if(horizontalChange)Invalidate();
                else Invalidate(body);
            }
            void Wheel(int delta,bool sideways){
                int lines=SystemInformation.MouseWheelScrollLines;
                if(delta==0 || lines==0 || drag>=0)return;
                if(sideways && maxX==0 || !sideways && Count==0)return;
                int page=sideways?body.Width:body.Height;
                if(page==0)return;
                double step=-(double)delta*(lines<0?page:Math.Min(page,lines*(double)X(30)))/
                    SystemInformation.MouseWheelScrollDelta;
                int edge=sideways || maxY==0?0:Math.Min(X(16),page/6);
                (sideways?across:down).Wheel(delta,step,sideways?maxX:maxY,edge,Now,AnimateGrid,owner.BeginWheelInput());
                Place(false);
                if(across.Running || down.Running)timer.Start();
            }
            protected override void OnMouseWheel(MouseEventArgs e){
                var handled=e as HandledMouseEventArgs;
                if(handled!=null){if(handled.Handled)return;handled.Handled=true;}
                Wheel(e.Delta,maxX>0 && (ModifierKeys&Keys.Shift)!=0);
            }
            protected override void WndProc(ref Message m){
                if(m.Msg==0x20e && maxX>0){ // WM_MOUSEHWHEEL: positive moves right
                    Wheel(-(short)(m.WParam.ToInt64()>>16),true);
                    m.Result=IntPtr.Zero;return;
                }
                base.WndProc(ref m);
            }
            static float Ease(double elapsed){
                if(elapsed>=135)return 1;
                float t=1-(float)(elapsed/135);
                return 1-t*t*t;
            }
            void Tick(object sender,EventArgs e){
                if(!AnimateGrid){FinishScroll();return;}
                double now=Now;
                across.Sample(now);down.Sample(now);
                Place(false);
                if(hover<1){
                    hover=Ease(now-hoverAt);
                    Dirty(hot);Dirty(cooling);
                    if(hover==1)cooling=-1;
                }
                if(choice<1){choice=Ease(now-selectAt);Dirty(selected);}
                if(!across.Running && !down.Running && hover==1 && choice==1)timer.Stop();
            }
            Rectangle BoundsOf(int index){
                return new Rectangle(0,body.Top+index*rowHeight-y,body.Width,rowHeight);
            }
            void Dirty(int row){
                if(row<0 || row>=Count)return;
                var rect=Rectangle.Intersect(body,BoundsOf(row));
                if(rect.Width>0 && rect.Height>0)Invalidate(rect);
            }
            int Hit(Point point){
                if(!body.Contains(point) || point.X+x>=contentWidth)return -1;
                int pixel=point.Y-body.Top+y;
                return pixel>=0 && pixel<Count*rowHeight?pixel/rowHeight:-1;
            }
            int Divider(Point point){
                if(point.Y<0 || point.Y>=headerHeight)return -1;
                int edge=-x;
                for(int i=0;i<widths.Length;i++){
                    edge+=widths[i];
                    if(Math.Abs(edge-point.X)<=X(5))return i;
                }
                return -1;
            }
            void PointAt(bool ease){
                int bound=drag>=0?drag:inside?Divider(pointer):-1;
                int row=inside && drag<0?Hit(pointer):-1;
                if(bound!=divider){
                    divider=bound;Invalidate(new Rectangle(0,0,Width,headerHeight));
                }
                if(row!=hot){
                    Dirty(cooling);Dirty(hot);
                    cooling=hot;lastHover=hover;hot=row;
                    if(ease && AnimateGrid && !across.Running && !down.Running){
                        hover=0;hoverAt=Now;timer.Start();
                    }else{hover=1;cooling=-1;}
                    Dirty(hot);
                }
                var cursor=bound>=0?Cursors.VSplit:row>=0?Cursors.Hand:Cursors.Default;
                if(Cursor!=cursor)Cursor=cursor;
            }
            protected override void OnMouseLeave(EventArgs e){
                base.OnMouseLeave(e);
                inside=false;PointAt(true);
            }
            protected override void OnMouseMove(MouseEventArgs e){
                pointer=e.Location;inside=ClientRectangle.Contains(pointer);
                if(drag>=0 && Capture){
                    int next=Math.Max(X(Minimums[drag]),Math.Min(X(1600),startWidth+e.X-anchor));
                    if(widths[drag]!=next){
                        custom=true;widths[drag]=next;LayoutGrid();
                    }
                }else PointAt(true);
                base.OnMouseMove(e);
            }
            protected override void OnMouseDown(MouseEventArgs e){
                base.OnMouseDown(e);
                if(e.Button!=MouseButtons.Left)return;
                Focus();
                pointer=e.Location;inside=true;
                // Stop at the visible pixels so a moving row stays under
                // the cursor and a double-click cannot confirm another song.
                int row=Hit(pointer);
                if(e.Clicks<=1)firstPress=row<0?null:data[row];
                across.Jump(x);down.Jump(Math.Max(0,Math.Min(maxY,y)));
                Place(false);
                int bound=Divider(pointer);
                if(bound>=0){
                    if(e.Clicks>1){FitColumns();return;}
                    drag=bound;anchor=e.X;startWidth=widths[drag];Capture=true;
                    PointAt(false);return;
                }
                if(body.Contains(pointer))SelectIndex(row,false);
            }
            protected override void OnMouseUp(MouseEventArgs e){
                if(e.Button==MouseButtons.Left && drag>=0)Capture=false;
                base.OnMouseUp(e);
            }
            protected override void OnMouseCaptureChanged(EventArgs e){
                if(!Capture && drag>=0){
                    drag=-1;PointAt(false);
                    Invalidate(new Rectangle(0,0,Width,headerHeight));
                }
                base.OnMouseCaptureChanged(e);
            }
            protected override void OnMouseDoubleClick(MouseEventArgs e){
                base.OnMouseDoubleClick(e);
                if(e.Button==MouseButtons.Left && drag<0 && Hit(e.Location)==selected && firstPress==Selected)Confirm();
            }
            void Confirm(){
                if(Selected!=null && owner.CanChoose())owner.ChooseSong();
            }
            void SelectIndex(int index,bool reveal){
                if(index>=Count || index< -1)return;
                if(index!=selected){
                    Dirty(selected);selected=index;Dirty(selected);
                    choice=1;
                    if(index>=0 && AnimateGrid){choice=0;selectAt=Now;timer.Start();}
                    owner.RefreshChoice();
                }
                if(!reveal || index<0)return;
                int top=index*rowHeight,bottom=top+rowHeight;
                double next=Math.Min(top,Math.Max(down.Goal,bottom-body.Height));
                down.Move(next,maxY,0,Now,AnimateGrid && Math.Abs(next-y)<2*body.Height?100:0);
                Place(false);
                if(down.Running)timer.Start();
            }
            protected override bool IsInputKey(Keys key){
                switch(key){
                    case Keys.Left:case Keys.Right:case Keys.Down:case Keys.Up:
                    case Keys.PageUp:case Keys.PageDown:case Keys.Home:case Keys.End:
                    case Keys.Enter:case Keys.Escape:return true;
                    default:return base.IsInputKey(key);
                }
            }
            protected override void OnKeyDown(KeyEventArgs e){
                int page=Math.Max(1,body.Height/rowHeight);
                int first=Math.Min(Count-1,Math.Max(0,(y+rowHeight-1)/rowHeight));
                int i=selected==-1?first:selected;
                switch(e.KeyCode){
                    case Keys.Up:SelectIndex(selected<0?first:Math.Max(0,i-1),true);break;
                    case Keys.Down:SelectIndex(selected<0?first:Math.Min(Count-1,i+1),true);break;
                    case Keys.PageUp:SelectIndex(Math.Max(0,i-page),true);break;
                    case Keys.PageDown:SelectIndex(Math.Min(Count-1,i+page),true);break;
                    case Keys.Home:SelectIndex(0,true);break;
                    case Keys.End:SelectIndex(Count-1,true);break;
                    case Keys.Escape:SelectIndex(-1,false);break;
                    case Keys.Enter:Confirm();break;
                    case Keys.Left:case Keys.Right:
                        across.Shift(e.KeyCode==Keys.Left?-X(60):X(60),maxX,0,Now,AnimateGrid?105:0);
                        Place(false);
                        if(across.Running)timer.Start();
                        break;
                    default:base.OnKeyDown(e);return;
                }
                e.Handled=e.SuppressKeyPress=true;
            }
            protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Dirty(selected);}
            protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Dirty(selected);}
            const TextFormatFlags TextFlags=TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|
                TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|
                TextFormatFlags.PreserveGraphicsClipping;
            static void LabelText(Graphics g,string text,Font font,Rectangle rect,Color color){
                if(rect.Width>0 && rect.Height>0)
                    TextRenderer.DrawText(g,text,font,rect,color,TextFlags);
            }
            void PaintHeading(Graphics g,Theme p){
                if(heading==null)heading=new Font(Font,FontStyle.Bold);
                var rect=new Rectangle(0,0,Width,headerHeight);
                var fill=Mix(p.Soft,p.Tint,.32f);
                Solid(g,fill,rect,X(8),Color.Empty);
                using(var brush=new SolidBrush(fill))
                    g.FillRectangle(brush,0,headerHeight/2,Width,headerHeight-headerHeight/2);
                using(var line=new Pen(p.Line))g.DrawLine(line,0,headerHeight-1,Width,headerHeight-1);
                int left=-x,mid=headerHeight/2;
                for(int i=0;i<widths.Length;i++){
                    int right=left+widths[i];
                    int pad=X(i==0?14:10);
                    if(i==0){
                        float scale=X(16)/16f;
                        float sx=left+pad,sy=mid-X(8);
                        using(var pen=new Pen(p.Lemon,1.75f*scale)){
                            pen.LineJoin=LineJoin.Round;
                            g.DrawLines(pen,new[]{new PointF(sx+5*scale,sy+12*scale),new PointF(sx+5*scale,sy+4*scale),
                                new PointF(sx+13*scale,sy+2*scale),new PointF(sx+13*scale,sy+10*scale)});
                        }
                        using(var brush=new SolidBrush(p.Lemon)){
                            g.FillEllipse(brush,sx,sy+10*scale,6*scale,5*scale);
                            g.FillEllipse(brush,sx+8*scale,sy+8*scale,6*scale,5*scale);
                        }
                        pad+=X(23);
                    }
                    LabelText(g,Titles[i],heading,new Rectangle(left+pad,0,widths[i]-pad-X(6),headerHeight),
                              i==0?p.Ink:Mix(p.Ink,p.Quiet,.24f));
                    if(divider==i || i<widths.Length-1){
                        int r=X(divider==i?11:7);
                        using(var pen=new Pen(divider==i?p.Accent:p.Line,Math.Max(1,X(divider==i?2:1))))
                            g.DrawLine(pen,right,mid-r,right,mid+r);
                    }
                    left=right;
                }
            }
            void PaintBadge(Graphics g,Theme palette,Row row,int left,int top,Color background){
                string label=row.Cells[4];
                int length;
                if(!badgeLengths.TryGetValue(label,out length)){
                    length=TextRenderer.MeasureText(g,label,Font,Size.Empty,TextFormatFlags.NoPadding|
                        TextFormatFlags.SingleLine).Width;
                    badgeLengths[label]=length;
                }
                Color tone;
                if(row.Kind==3)tone=palette.Warn;
                else if(row.Kind==2 || (row.Kind==1 && label!="可招募" && label!="尾段不同"))
                    tone=palette.Card.GetBrightness()<.5f?Color.FromArgb(247,193,110):Color.FromArgb(143,85,9);
                else tone=row.Target!=null?palette.Lemon:palette.Quiet;
                int h=X(24),w=Math.Min(widths[4]-X(16),length+X(31));
                var area=new Rectangle(left+X(8),top+(rowHeight-h)/2,w,h);
                Solid(g,Mix(background,tone,.105f),area,h/2,Color.Empty);
                using(var dot=new SolidBrush(tone))g.FillEllipse(dot,area.Left+X(9),area.Top+(h-X(6))/2,X(6),X(6));
                LabelText(g,label,Font,new Rectangle(area.Left+X(20),area.Top,area.Width-X(25),h),tone);
            }
            void PaintRow(Graphics g,Theme p,int index){
                var row=data[index];
                var item=BoundsOf(index);
                bool chosen=index==selected;
                float level=index==hot?hover:index==cooling?lastHover*(1-hover):0;
                Color bg=p.Card;
                if(chosen || level>0){
                    bg=chosen?Mix(p.Card,p.Tint,.53f+.47f*choice):Mix(p.Card,p.Soft,level);
                    item.Inflate(-X(1),-X(1));
                    Solid(g,bg,item,X(8),Color.Empty);
                    if(chosen){
                        int h=(int)Math.Round(X(23)*(.52f+.48f*choice));
                        Solid(g,p.Accent,new Rectangle(X(4),item.Top+(item.Height-h)/2,X(3),h),X(2),Color.Empty);
                    }
                }else{
                    using(var edge=new Pen(Mix(p.Line,p.Card,.28f)))
                        g.DrawLine(edge,X(10),item.Bottom-1,item.Right-X(8),item.Bottom-1);
                }
                int left=-x,top=body.Top+index*rowHeight-y;
                for(int col=0;col<widths.Length;col++){
                    if(left>=body.Width)break;
                    if(left+widths[col]>0){
                        if(col==4)PaintBadge(g,p,row,left,top,bg);
                        else{
                            int pad=X(col==0?14:10);
                            var cell=new Rectangle(left+pad,top,widths[col]-pad-X(7),rowHeight);
                            LabelText(g,row.Cells[col],Font,cell,col==0?(chosen?p.Lemon:p.Ink):p.Quiet);
                        }
                    }
                    left+=widths[col];
                }
            }
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;var p=owner.palette;
                g.SmoothingMode=SmoothingMode.None;
                using(var b=new SolidBrush(p.Card))g.FillRectangle(b,e.ClipRectangle);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                if(body.IntersectsWith(e.ClipRectangle)){
                    var state=g.Save();
                    g.SetClip(body,CombineMode.Intersect);
                    if(Count==0){
                        TextRenderer.DrawText(g,"没有符合条件的乐曲",Font,body,p.Quiet,
                            TextFlags|TextFormatFlags.HorizontalCenter);
                    }else{
                        int top=Math.Max(body.Top,e.ClipRectangle.Top),bottom=Math.Min(body.Bottom,e.ClipRectangle.Bottom);
                        int first=Math.Max(0,(top-body.Top+y)/rowHeight);
                        for(int i=first;i<Count && body.Top+i*rowHeight-y<bottom;i++)PaintRow(g,p,i);
                    }
                    g.Restore(state);
                }
                if(e.ClipRectangle.Top<headerHeight)PaintHeading(g,p);
                base.OnPaint(e);
            }
        }
    }
}
