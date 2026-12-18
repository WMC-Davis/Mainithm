using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Mainithm
{
    // The two views share an art bitmap, but each has an independent viewport.
    // All geometry is stored in game or asset pixels. The form owns both images.
    internal sealed class ArtCanvas : Control
    {
        public bool Scene, Snap=true;
        public float Density=1;
        int Ui(float value){return Round(value*Density);}
        public event Action<int> SelectionChanged;
        public event Action EditStarted, Edited;
        SkinPage page;
        Bitmap image;
        Image backdrop;
        int selected=-1;
        float zoom=1;
        bool actual;
        PointF pan;
        readonly Color accent=Color.FromArgb(63,220,218);

        enum Gesture { None, Pan, Move, Resize, Box }
        Gesture gesture;
        Point origin, pointer;
        PointF oldPan, oldCenter;
        RectangleF initial;
        int oldScale, hx, hy;
        bool changed,oldCustom;
        float xGuide=float.NaN,yGuide=float.NaN;

        public ArtCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable,true);
            BackColor=Color.FromArgb(26,30,40);
            TabStop=true;
        }
        public int Selected
        {
            get { return selected; }
            set { if(selected!=value){selected=value; Invalidate();} }
        }
        public Image Backdrop
        {
            get { return backdrop; }
            set { backdrop=value; Invalidate(); }
        }
        public void SetContent(SkinPage next,Bitmap pixels,int index)
        {
            bool different=next==null || page==null || page.Id!=next.Id;
            if(page!=next) Finish();
            page=next; image=pixels; selected=index;
            if(different) Fit();
            else Invalidate();
        }
        public void Fit()
        {
            actual=false; zoom=1; pan=PointF.Empty;
            Invalidate();
        }
        public void ActualPixels()
        {
            if(page==null)return;
            // 1:1 is exactly one hardware pixel per game pixel, independent of
            // the shell DPI. Keep off-center banners in view on smaller screens.
            actual=true; pan=PointF.Empty;
            if(Scene){
                int x=Math.Max(0,(BoardW-Width+Ui(36))/2);
                int y=Math.Max(0,(BoardH-Height+Ui(36))/2);
                pan=new PointF(Limit(BoardW/2-page.X,-x,x),Limit(BoardH/2-page.Y,-y,y));
            }
            Invalidate();
        }
        public void ZoomBy(float factor)
        {
            ZoomAt(factor,new Point(Width/2,Height/2));
        }
        static int Round(float value) {return (int)Math.Round(value,MidpointRounding.AwayFromZero);}
        static int Limit(int n,int lo,int hi) {return Math.Max(lo,Math.Min(hi,n));}
        SkinLayer Active
        {
            get { return page!=null && selected>=0 && selected<page.Layers.Count ? page.Layers[selected] : null; }
        }
        bool Strip {get {return (page.Id=="chu.5" || page.Id=="chu.8") && page.Height==640;}}
        int ArtHeight {get {return Strip?560:page.Height;}}
        int BoardW {get {return Scene?page.ScreenW:page.Width;}}
        int BoardH {get {return Scene?page.ScreenH:page.Height;}}
        float FitRatio
        {
            get {return Math.Max(.001f,Math.Min((Width-Ui(36f))/(float)BoardW,(Height-Ui(36f))/(float)BoardH));}
        }
        float Ratio { get { return actual?1:zoom*FitRatio; } }
        RectangleF Board
        {
            get
            {
                float r=Ratio,w=BoardW*r,h=BoardH*r;
                float x=(Width-w)*.5f+pan.X,y=(Height-h)*.5f+pan.Y;
                if(actual){ x=Round(x);y=Round(y); }
                return new RectangleF(x,y,w,h);
            }
        }
        RectangleF ScreenRect(RectangleF logical)
        {
            float r=Ratio;
            RectangleF b=Board;
            return new RectangleF(b.X+logical.X*r,b.Y+logical.Y*r,logical.Width*r,logical.Height*r);
        }
        PointF Local(Point p)
        {
            RectangleF b=Board;
            return new PointF((p.X-b.X)/Ratio,(p.Y-b.Y)/Ratio);
        }
        static RectangleF Rect(SkinLayer l) {return new RectangleF(l.X,l.Y,l.W,l.H);}
        RectangleF Target
        {
            get
            {
                if(!Scene) return Active==null || !Active.Visible ? RectangleF.Empty:Rect(Active);
                float scale=(page.Id=="mai.0"?.735f:1f)*page.Scale*.01f;
                float w=page.Width*scale,h=ArtHeight*scale;
                return new RectangleF(page.X-w*.5f,page.Y-h*.5f,w,h);
            }
        }
        void ZoomAt(float factor,Point p)
        {
            if(page==null || gesture!=Gesture.None || !(factor>0))return;
            if(actual){zoom=1/FitRatio;actual=false;}
            float next=Math.Max(Math.Min(.25f,1/FitRatio),Math.Min(Math.Max(16f,4/FitRatio),zoom*factor)), step=next/zoom;
            pan.X=(pan.X+Width*.5f-p.X)*step+p.X-Width*.5f;
            pan.Y=(pan.Y+Height*.5f-p.Y)*step+p.Y-Height*.5f;
            zoom=next; Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ZoomAt((float)Math.Pow(1.18,e.Delta/120.0),e.Location);
            var handled=e as HandledMouseEventArgs;
            if(handled!=null)handled.Handled=true;
        }

        // Diagram coordinates mirror the cabinet's game area. A portrait
        // maimai capture uses the lower touch monitor, not the marquee.
        static Rectangle Crop(Image img,bool mai)
        {
            int w=img.Width,h=img.Height;
            if(mai && h>=w) return new Rectangle(0,h-w,w,w);
            if(mai) return new Rectangle((w-h)/2,0,h,h);
            if(w*9<=h*16) return new Rectangle(0,h-w*9/16,w,Math.Max(1,w*9/16));
            int used=h*16/9;
            return new Rectangle((w-used)/2,0,used,h);
        }
        static void Diagram(Graphics g,bool mai,bool songs,bool banner,bool modal,bool offer,bool side)
        {
            using(var light=new SolidBrush(Color.FromArgb(169,179,194)))
            using(var mid=new SolidBrush(Color.FromArgb(124,137,155)))
            using(var low=new SolidBrush(Color.FromArgb(80,92,109)))
            using(var white=new SolidBrush(Color.FromArgb(204,211,220)))
            using(var dim=new SolidBrush(Color.FromArgb(158,17,23,34)))
            {
                if(mai){
                    // Captured lower monitor: the first item has no left
                    // neighbour and the chain center sits below the circle axis.
                    g.FillRectangle(Brushes.Black,0,0,1080,1080);
                    var before=g.Save();
                    using(var mask=new GraphicsPath()){
                        mask.AddEllipse(0,0,1080,1080);
                        g.SetClip(mask,CombineMode.Intersect);
                    }
                    g.FillRectangle(mid,0,0,1080,1080);
                    g.FillEllipse(light,55,80,970,830);
                    g.FillRectangle(light,0,373,1080,376);
                    g.FillRectangle(white,0,420,1080,322);
                    g.FillEllipse(white,290,382,500,450);
                    g.FillRectangle(low,0,344,1080,23);
                    g.FillRectangle(low,462,226,156,162);
                    foreach(int x in new[]{397,522})g.FillEllipse(low,x,226,162,162);
                    g.FillPolygon(low,new[]{new Point(502,389),new Point(578,389),new Point(540,416)});
                    foreach(int x in side?new[]{540,864,1158}:new[]{864,1158}) {
                        int w=x==540?350:257, cx=x-w/2,cy=(x==540?565:580)-w/2;
                        g.FillRectangle(mid,cx,cy,w,w);
                        g.FillEllipse(light,cx+9,cy+9,w-18,w-18);
                        g.FillRectangle(white,cx+w/8,cy+w/3,w*3/4,w/8);
                        g.FillRectangle(low,cx+10,cy+w*2/3,w-20,w/5);
                    }
                    foreach(int x in side?new[]{78,878}:new[]{878}){
                        g.FillEllipse(white,x-8,707,140,140);g.FillEllipse(low,x,715,124,124);
                    }
                    g.FillRectangle(mid,421,834,240,176);
                    g.FillPolygon(low,new[]{new Point(281,898),new Point(467,961),new Point(433,1090),new Point(184,1050)});
                    g.FillPolygon(low,new[]{new Point(799,898),new Point(613,961),new Point(647,1090),new Point(896,1050)});
                    g.Restore(before);
                    return;
                }
                g.FillRectangle(light,0,0,1920,1080);
                g.FillRectangle(mid,0,0,570,190);
                g.FillRectangle(white,660,0,600,211);
                for(int n=0;n<5;n++)g.FillRectangle(mid,672+n*117,67,105,123);
                g.FillEllipse(mid,1408,44,388,127);
                g.FillRectangle(white,0,364,1920,565);
                if(songs){
                    for(int i=-3;i<=3;i++)g.FillRectangle(low,815+i*304,267,290,57);
                }else{
                    g.FillRectangle(mid,40,359,548,80);
                }
                for(int i=-2;i<=2;i++){
                    if(i==0 && offer)continue;
                    int w=i==0?420:294,h=i==0?570:399;
                    int x=960+Math.Sign(i)*(428+(Math.Abs(i)-1)*310)-w/2;
                    int y=i==0?356:464;
                    g.FillRectangle(mid,x,y,w,h);
                    g.FillRectangle(light,x+9,y+9,w-18,h-18);
                    g.FillRectangle(low,x+27,y+33,w-54,w-54);
                    g.FillRectangle(mid,x+25,y+h-116,w-50,31);
                    g.FillRectangle(low,x+10,y+h-72,w-20,49);
                }
                g.FillRectangle(low,320,992,1280,88);
                foreach(int x in new[]{560,800,1120,1280,1440})g.FillRectangle(mid,x,992,3,88);
                if(modal || banner) g.FillRectangle(dim,0,0,1920,1080);
                if(banner){
                    g.FillRectangle(white,500,175,920,730);
                    g.FillRectangle(mid,773,243,374,500);
                    g.FillRectangle(low,824,268,272,272);
                    g.FillRectangle(light,785,616,350,75);
                    g.FillRectangle(low,654,799,612,30);
                    g.FillRectangle(mid,320,992,640,88);
                    g.FillRectangle(light,960,992,640,88);
                }
            }
        }
        void DrawScene(Graphics g)
        {
            bool mai=page.Id.StartsWith("mai.",StringComparison.Ordinal);
            int mode;
            int.TryParse(page.Id.Substring(page.Id.IndexOf('.')+1),out mode);
            var save=g.Save();
            g.TranslateTransform(Board.X,Board.Y);
            g.ScaleTransform(Ratio,Ratio);
            g.SetClip(new Rectangle(0,0,BoardW,BoardH),CombineMode.Intersect);
            if(backdrop==null)
                Diagram(g,mai,mode>=8 && mode<=13,mode==13,Strip,mode==1 || mode==2 || mode==3 || mode==6 || mode==7 || mode==14 || mode==15,mode==0);
            else {
                g.DrawImage(backdrop,new Rectangle(0,0,BoardW,BoardH),Crop(backdrop,mai),GraphicsUnit.Pixel);
                if(Strip) using(var dim=new SolidBrush(Color.FromArgb(164,18,25,50)))
                    g.FillRectangle(dim,0,0,1920,1080);
            }
            if(mai)using(var mask=new GraphicsPath()){
                mask.AddEllipse(0,0,BoardW,BoardH);g.SetClip(mask,CombineMode.Intersect);
            }
            g.DrawImage(image,Target,new RectangleF(0,0,page.Width,ArtHeight),GraphicsUnit.Pixel);
            if(Strip)
                g.DrawImage(image,new Rectangle(320,992,1280,88),new Rectangle(0,560,1024,80),GraphicsUnit.Pixel);
            g.Restore(save);
        }
        RectangleF Box
        {
            get {return RectangleF.FromLTRB(Math.Min(origin.X,pointer.X),Math.Min(origin.Y,pointer.Y),
                                            Math.Max(origin.X,pointer.X),Math.Max(origin.Y,pointer.Y));}
        }
        bool Editable {get {return Scene || (Active!=null && !Active.Locked && Active.Visible);}}
        static float At(float start,float length,int side) {return start+length*(side+1)*.5f;}
        struct HandlePoint
        {
            public int X,Y;
            public PointF Position;
            public HandlePoint(RectangleF bounds,int x,int y)
            {
                X=x; Y=y;
                Position=new PointF(At(bounds.X,bounds.Width,x),At(bounds.Y,bounds.Height,y));
            }
        }
        System.Collections.Generic.IEnumerable<HandlePoint> Handles(RectangleF bounds)
        {
            for(int y=-1;y<=1;y++) for(int x=-1;x<=1;x++){
                if(x==0 && (y==0 || Scene || bounds.Width<Ui(26)))continue;
                if(y==0 && (Scene || bounds.Height<Ui(26)))continue;
                yield return new HandlePoint(bounds,x,y);
            }
        }
        // Adaptive major/minor ticks are anchored to the artwork, not to the
        // viewport, so their readings survive panning and zooming.
        void Rulers(Graphics g,RectangleF b,RectangleF target)
        {
            int step=1;
            while(step*Ratio<Ui(52)) step*=10;
            if(step*Ratio>=Ui(260))step/=5;
            else if(step*Ratio>=Ui(104))step/=2;
            bool selectedLayer=!target.IsEmpty;
            RectangleF box=selectedLayer?ScreenRect(target):RectangleF.Empty;
            using(var bg=new SolidBrush(Color.FromArgb(33,39,51)))
            using(var p=new Pen(Color.FromArgb(87,100,119)))
            using(var font=new Font("Segoe UI",Ui(10),FontStyle.Regular,GraphicsUnit.Pixel))
            using(var ink=new SolidBrush(Color.FromArgb(159,173,193)))
            using(var marker=new Pen(accent,Ui(2)))
            {
                var state=g.Save();
                for(int axis=0;axis<2;axis++){
                    bool vertical=axis==1;
                    int span=vertical?Height-Ui(16):Width;
                    float start=vertical?b.Top:b.Left;
                    if(vertical)g.RotateTransform(90);
                    g.FillRectangle(bg,0,vertical?-Ui(15):0,span,Ui(15));
                    int end=vertical?BoardH:BoardW;
                    for(int n=0;n*step<=end*5;n++){
                        float pos=start+n*step*Ratio/5f;
                        if(pos<Ui(15) || pos>=span)continue;
                        bool major=n%5==0;
                        int sign=vertical?-1:1;
                        g.DrawLine(p,pos,sign*Ui(14),pos,sign*Ui(major?5:11));
                        if(major && pos+Ui(23)<span)g.DrawString((n*step/5).ToString(),font,ink,pos+Ui(1),vertical?-Ui(14):0);
                    }
                    if(selectedLayer){
                        float left=Math.Max(Ui(15),vertical?box.Top:box.Left),right=Math.Min(span,vertical?box.Bottom:box.Right);
                        if(right>left)g.DrawLine(marker,left,vertical?-Ui(14):Ui(14),right,vertical?-Ui(14):Ui(14));
                    }
                }
                g.Restore(state);
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            g.Clear(BackColor);
            if(page==null || image==null || Width<40 || Height<40) return;
            RectangleF b=Board;
            g.InterpolationMode=Ratio>=4 || actual && (!Scene || page.Id!="mai.0" && page.Scale==100)?InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            using(var p=new Pen(Color.FromArgb(10,15,24),4))g.DrawRectangle(p,b.X,b.Y,b.Width,b.Height);
            if(Scene)DrawScene(g);
            else {
                using(var grid=new HatchBrush(HatchStyle.LargeCheckerBoard,Color.FromArgb(74,81,94),Color.FromArgb(61,68,82)))
                    g.FillRectangle(grid,b);
                if(actual)g.DrawImageUnscaled(image,Round(b.X),Round(b.Y));else g.DrawImage(image,b);
                if(Strip){
                    float line=b.Y+ArtHeight*Ratio;
                    using(var div=new Pen(Color.FromArgb(242,194,95)){DashStyle=DashStyle.Dash})
                        g.DrawLine(div,b.X,line,b.Right,line);
                }
            }
            g.PixelOffsetMode=PixelOffsetMode.Default;
            RectangleF target=Target;
            if(!target.IsEmpty && (!Scene || Focused || gesture!=Gesture.None || hover)){
                RectangleF s=ScreenRect(target);
                using(var p=new Pen(Editable?accent:Color.Silver,Ui(1))){
                    if(Scene && gesture==Gesture.None) p.DashStyle=DashStyle.Dash;
                    g.DrawRectangle(p,s.X,s.Y,s.Width,s.Height);
                    if(Editable){
                        p.DashStyle=DashStyle.Solid;
                        foreach(var h in Handles(s)){
                            int r=Ui(3),x=Round(h.Position.X)-r,y=Round(h.Position.Y)-r;
                            g.FillRectangle(Brushes.White,x,y,2*r,2*r);
                            g.DrawRectangle(p,x,y,2*r,2*r);
                        }
                    }
                }
            }
            if(gesture==Gesture.Box){
                using(var fill=new SolidBrush(Color.FromArgb(45,accent)))g.FillRectangle(fill,Box);
                using(var p=new Pen(accent))g.DrawRectangle(p,Box.X,Box.Y,Box.Width,Box.Height);
            }
            using(var guide=new Pen(Color.FromArgb(250,102,176))){
                if(!float.IsNaN(xGuide))g.DrawLine(guide,b.X+xGuide*Ratio,b.Y,b.X+xGuide*Ratio,b.Bottom);
                if(!float.IsNaN(yGuide))g.DrawLine(guide,b.X,b.Y+yGuide*Ratio,b.Right,b.Y+yGuide*Ratio);
            }
            if(!Scene && Width>=Ui(200) && Height>=Ui(120)) Rulers(g,b,target);
            string hint=Round(100*Ratio)+"%   "+BoardW+" × "+BoardH;
            if(gesture==Gesture.Move || gesture==Gesture.Resize){
                hint=Scene?"X "+page.X+"   Y "+page.Y+"   "+page.Scale+"%"
                    :"X "+Round(target.X)+"   Y "+Round(target.Y)+"   "+Round(target.Width)+" × "+Round(target.Height);
            }
            TextRenderer.DrawText(g,hint,Font,new Point(Ui(3),Height-Font.Height-Ui(2)),
                Color.FromArgb(188,202,218),BackColor,TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
        bool HitHandle(Point p,out int x,out int y)
        {
            x=y=0;
            if(!Editable || Target.IsEmpty) return false;
            RectangleF rect=ScreenRect(Target);
            float distance=Ui(7)*Ui(7);
            foreach(var h in Handles(rect)){
                float dx=p.X-h.Position.X,dy=p.Y-h.Position.Y;
                float d=dx*dx+dy*dy;
                if(d<distance) {distance=d;x=h.X;y=h.Y;}
            }
            return x!=0 || y!=0;
        }
        int Pick(Point p)
        {
            if(!Board.Contains(p)) return -1;
            PointF loc=Local(p);
            int count=page.Layers.Count;
            int top=(ModifierKeys&Keys.Control)!=0 && selected>=0 ? selected-1:count-1;
            for(int j=0;j<count;j++){
                int i=(top+count-j)%count;
                var item=page.Layers[i];
                if(item.Visible && !item.Locked && Rect(item).Contains(loc)) return i;
            }
            return -1;
        }
        void SelectIndex(int index)
        {
            if(selected==index) return;
            Selected=index;
            if(SelectionChanged!=null) SelectionChanged(index);
        }
        bool hover;
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true; Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false; Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(page==null || gesture!=Gesture.None) return;
            Focus();
            origin=pointer=e.Location;
            if(e.Button==MouseButtons.Middle){
                oldPan=pan;
                gesture=Gesture.Pan;
                Cursor=Cursors.Hand;
            } else if(e.Button==MouseButtons.Left){
                if(HitHandle(e.Location,out hx,out hy)) gesture=Gesture.Resize;
                else if(Scene){
                    if(!ScreenRect(Target).Contains(origin))return;
                    gesture=Gesture.Move;
                } else {
                    int hit=(ModifierKeys&Keys.Shift)!=0 ? -1:Pick(e.Location);
                    SelectIndex(hit);
                    gesture=hit<0?Gesture.Box:Gesture.Move;
                }
                initial=Target; oldScale=page.Scale;oldCustom=page.Custom;
                oldCenter=new PointF(page.X,page.Y);
                changed=false;
            } else return;
            Capture=true; Invalidate();
        }

        // Examine panel edges, middle lines and siblings in model coordinates.
        // Tolerance stays a constant number of physical pixels at every zoom.
        float SnapAxis(float start,float length,int side,bool horizontal,out float guide)
        {
            guide=float.NaN;
            if(!Snap || (ModifierKeys & Keys.Alt)!=0) return 0;
            float distance=Math.Min(25f,5/Ratio), delta=0;
            for(int i=-1;i<(Scene?0:page.Layers.Count);i++){
                var item=i<0?null:page.Layers[i];
                if(item!=null && (i==selected || !item.Visible)) continue;
                float pos=item==null?0:horizontal?item.X:item.Y;
                float extent=item==null?(horizontal?BoardW:BoardH):(horizontal?item.W:item.H);
                for(int a=-1;a<=1;a++){
                    if(side!=0 && side!=a) continue;
                    for(int k=-1;k<=1;k++){
                        float anchor=At(pos,extent,k), d=anchor-At(start,length,a);
                        if(Math.Abs(d)>=distance) continue;
                        distance=Math.Abs(d); delta=d; guide=anchor;
                    }
                }
            }
            return delta;
        }
        void BeginEdit()
        {
            if(!changed && EditStarted!=null)EditStarted();
            page.Custom=true; changed=true;
        }
        void Drag(float dx,float dy)
        {
            if(!Editable)return;
            bool move=gesture==Gesture.Move, shift=(ModifierKeys&Keys.Shift)!=0;
            xGuide=yGuide=float.NaN;
            if(Scene && !move){
                float rw=(initial.Width+2*hx*dx)/initial.Width;
                float rh=(initial.Height+2*hy*dy)/initial.Height;
                float ratio=Math.Abs(rw-1)>Math.Abs(rh-1)?rw:rh;
                int scale=Limit(Round(oldScale*ratio),25,200);
                if(scale==page.Scale)return;
                BeginEdit();
                page.Scale=scale;
            } else {
                RectangleF box=initial;
                if(move){
                    bool fixedY=shift && Math.Abs(dx)>Math.Abs(dy), fixedX=shift && !fixedY;
                    if(!fixedX)box.X+=dx+SnapAxis(box.X+dx,box.Width,0,true,out xGuide);
                    if(!fixedY)box.Y+=dy+SnapAxis(box.Y+dy,box.Height,0,false,out yGuide);
                } else {
                    if(hx!=0)dx+=SnapAxis(hx<0?box.Left+dx:box.Left,box.Width+dx*hx,hx,true,out xGuide);
                    if(hy!=0)dy+=SnapAxis(hy<0?box.Top+dy:box.Top,box.Height+dy*hy,hy,false,out yGuide);
                    float w=Math.Max(1,box.Width+hx*dx),h=Math.Max(1,box.Height+hy*dy);
                    if(shift && hx*hy!=0){
                        if(Math.Abs(dx)>Math.Abs(dy)){h=w*initial.Height/initial.Width;yGuide=float.NaN;}
                        else {w=h*initial.Width/initial.Height;xGuide=float.NaN;}
                    }
                    box.Width=Limit(Round(w),1,4096);box.Height=Limit(Round(h),1,4096);
                    if(hx<0)box.X=initial.Right-box.Width;
                    if(hy<0)box.Y=initial.Bottom-box.Height;
                }
                if(Scene){
                    int x=Limit(Round(box.X+box.Width*.5f),0,BoardW);
                    int y=Limit(Round(box.Y+box.Height*.5f),0,BoardH);
                    if(page.X==x && page.Y==y)return;
                    BeginEdit();
                    page.X=x; page.Y=y;
                } else {
                    var item=Active;
                    int x=Limit(Round(box.X),-4096,4096),y=Limit(Round(box.Y),-4096,4096);
                    if(item.X==x && item.Y==y && item.W==box.Width && item.H==box.Height)return;
                    BeginEdit();
                    item.X=x;item.Y=y;item.W=Round(box.Width);item.H=Round(box.Height);
                }
            }
            if(Edited!=null)Edited();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if(page==null)return;
            pointer=e.Location;
            if(gesture==Gesture.None){
                int x,y;
                if(HitHandle(pointer,out x,out y))
                    Cursor=x==0?Cursors.SizeNS:y==0?Cursors.SizeWE:x==y?Cursors.SizeNWSE:Cursors.SizeNESW;
                else Cursor=(Scene?ScreenRect(Target).Contains(pointer):Pick(pointer)>=0)?Cursors.SizeAll:Cursors.Default;
                return;
            }
            int dx=pointer.X-origin.X,dy=pointer.Y-origin.Y;
            if(gesture==Gesture.Pan)pan=new PointF(oldPan.X+dx,oldPan.Y+dy);
            else if(gesture!=Gesture.Box && (changed || Math.Abs(dx)+Math.Abs(dy)>2))
                Drag(dx/Ratio,dy/Ratio);
            Invalidate();
        }
        void Finish()
        {
            gesture=Gesture.None;
            xGuide=yGuide=float.NaN;
            Capture=false;
            Cursor=Cursors.Default;
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if(gesture==Gesture.None || e.Button!=(gesture==Gesture.Pan?MouseButtons.Middle:MouseButtons.Left))return;
            if(gesture==Gesture.Box && page!=null){
                pointer=e.Location;
                for(int i=page.Layers.Count-1;i>=0;i--){
                    var item=page.Layers[i];
                    if(!item.Visible || item.Locked || !Box.Contains(ScreenRect(Rect(item))))continue;
                    SelectIndex(i);break;
                }
            }
            Finish();
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if(!Capture && gesture!=Gesture.None) Finish();
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if(e.Button==MouseButtons.Middle || gesture==Gesture.Box || gesture==Gesture.None){
                Finish();Fit();
            }
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(keyData!=Keys.Escape || gesture==Gesture.None)return base.ProcessCmdKey(ref msg,keyData);
            if(gesture==Gesture.Pan)pan=oldPan;
            else if(changed && Editable && gesture!=Gesture.Box){
                page.Custom=oldCustom;
                if(Scene){page.X=Round(oldCenter.X);page.Y=Round(oldCenter.Y);page.Scale=oldScale;}
                else {
                    Active.X=Round(initial.X);Active.Y=Round(initial.Y);
                    Active.W=Round(initial.Width);Active.H=Round(initial.Height);
                }
                if(Edited!=null)Edited();
            }
            Finish();
            return true;
        }
    }
}
