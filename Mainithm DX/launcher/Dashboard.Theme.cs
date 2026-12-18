using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Mainithm
{
    [System.ComponentModel.ToolboxItem(false)]
    public sealed class NavigationRail : Panel {
        public NavigationRail(){
            DoubleBuffered=true;
            ResizeRedraw=true;
        }
        protected override CreateParams CreateParams {
            get{var cp=base.CreateParams;cp.ExStyle|=0x02000000;return cp;}
        }
    }

    internal sealed partial class MainWindow
    {
        sealed class Theme
        {
            public Color Back,Card,Field,Line,Ink,Quiet,Accent,OnAccent,Lemon,Tint,Warn,Track,Soft;
            static Color Hex(int rgb){return Color.FromArgb(unchecked((int)0xff000000)|rgb);}
            public Theme(bool night){
                Back=Hex(night?0x0d1621:0xf3f6f9); Card=Hex(night?0x172435:0xffffff);
                Field=Hex(night?0x101c2a:0xf7f9fb);Line=Hex(night?0x2d3d50:0xdce4ed);
                Ink=Hex(night?0xf1f5fb:0x18253b); Quiet=Hex(night?0xb1bfd1:0x53647a);
                Accent=Hex(night?0x52d8c1:0x007f73);Lemon=Hex(night?0x67e5ce:0x006d63);
                OnAccent=Hex(night?0x072623:0xffffff);Tint=Hex(night?0x133e40:0xe1f5f1);
                Warn=Hex(night?0xffac9e:0xb63842);Track=Hex(night?0x526a84:0x97aabd);
                Soft=Hex(night?0x213146:0xeaf0f6);
            }
        }
        static Color Mix(Color a,Color b,float t){
            return Color.FromArgb((int)(a.R+(b.R-a.R)*t+.5f),
                (int)(a.G+(b.G-a.G)*t+.5f),(int)(a.B+(b.B-a.B)*t+.5f));
        }
        readonly Theme daylight=new Theme(false),midnight=new Theme(true);
        FrameTimer themeTimer;
        readonly System.Diagnostics.Stopwatch themeTime=new System.Diagnostics.Stopwatch();
        ThemeLayer transition;
        bool controlsReady,capturingTheme;
        Bitmap logo;
        Bitmap RailLogo(){
            int size=Px(33);
            if(logo==null || logo.Width!=size){
                if(logo!=null)logo.Dispose();
                logo=new Bitmap(size,size,PixelFormat.Format32bppPArgb);
                using(var source=Icon.ToBitmap())
                using(var g=Graphics.FromImage(logo)){
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    g.DrawImage(source,new Rectangle(0,0,size,size));
                }
            }
            return logo;
        }

        // Keep snapshots in GDI buffers. Printing the controls directly to
        // their final offsets avoids a bitmap copy per subtree. Rendering
        // either endpoint then takes a clipped blit, not a GDI+ resample.
        sealed class ThemeFrame : IDisposable
        {
            [DllImport("user32.dll",EntryPoint="SendMessageW")]
            static extern IntPtr Print(IntPtr window,int msg,IntPtr dc,IntPtr flags);
            [DllImport("gdi32.dll")]static extern int SaveDC(IntPtr dc);
            [DllImport("gdi32.dll")]static extern bool RestoreDC(IntPtr dc,int state);
            [DllImport("gdi32.dll")]static extern bool SetViewportOrgEx(IntPtr dc,int x,int y,IntPtr previous);
            [DllImport("gdi32.dll")]static extern int IntersectClipRect(IntPtr dc,int left,int top,int right,int bottom);
            [DllImport("gdi32.dll")]static extern IntPtr CreateEllipticRgn(int left,int top,int right,int bottom);
            [DllImport("gdi32.dll")]static extern int ExtSelectClipRgn(IntPtr dc,IntPtr region,int mode);
            [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr region);
            readonly BufferedGraphics buffer;
            readonly BufferedGraphicsContext context=new BufferedGraphicsContext();
            internal ThemeFrame(MainWindow owner){
                try{
                    context.MaximumBuffer=owner.ClientSize;
                    using(var surface=owner.CreateGraphics())buffer=context.Allocate(surface,owner.ClientRectangle);
                }catch{context.Dispose();throw;}
            }
            internal void Capture(Control source){
                var g=buffer.Graphics;
                IntPtr dc=g.GetHdc();
                try{
                    int state=SaveDC(dc);
                    if(state==0)throw new InvalidOperationException("Could not save snapshot context");
                    try{
                        SetViewportOrgEx(dc,source.Left,source.Top,IntPtr.Zero);
                        IntersectClipRect(dc,0,0,source.Width,source.Height);
                        // WM_PRINT: client, non-client, background and children.
                        Print(source.Handle,0x317,dc,new IntPtr(30));
                    }finally{RestoreDC(dc,state);}
                }finally{g.ReleaseHdc(dc);}
            }
            internal void Draw(Graphics target){buffer.Render(target);}
            internal void Reveal(Graphics target,int x,int y,int radius){
                IntPtr dc=target.GetHdc();
                try{
                    int state=SaveDC(dc);
                    if(state==0)return;
                    var r=CreateEllipticRgn(x-radius,y-radius,x+radius+1,y+radius+1);
                    try{
                        if(r!=IntPtr.Zero && ExtSelectClipRgn(dc,r,1)!=0)buffer.Render(dc);
                    }finally{
                        RestoreDC(dc,state);
                        if(r!=IntPtr.Zero)DeleteObject(r);
                    }
                }finally{target.ReleaseHdc(dc);}
            }
            public void Dispose(){buffer.Dispose();context.Dispose();}
        }
        // Native editors and labels paint in separate window messages. Freeze
        // the visible client, change every control once, then reveal two complete
        // frames in one buffered paint. Neither snapshot reads the desktop.
        sealed class ThemeLayer : Control
        {
            readonly MainWindow owner;
            readonly ThemeFrame before;
            readonly float start;
            internal ThemeFrame After;
            internal float Progress;
            internal float Night {get{return start+((owner.palette==owner.midnight?1:0)-start)*Progress;}}
            internal ThemeLayer(MainWindow owner,ThemeFrame before,float start){
                this.owner=owner;this.before=before;this.start=start;
                Bounds=owner.ClientRectangle;TabStop=false;
                SetStyle(ControlStyles.Selectable,false);
                SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|
                    ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque,true);
            }
            protected override void OnMouseDown(MouseEventArgs e){
                if(e.Button==MouseButtons.Left && owner.dark.Bounds.Contains(e.Location))
                    owner.dark.Checked=!owner.dark.Checked;
            }
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;
                if(After==null || Progress<1)before.Draw(g);
                Rectangle b=owner.dark.Bounds;
                if(After!=null && Progress>=1)After.Draw(g);
                else if(After!=null && Progress>0){
                    int x=b.X+b.Width/2,y=b.Y+b.Height/2;
                    double w=Math.Max(x,Width-x),h=Math.Max(y,Height-y);
                    float radius=1+(float)Math.Sqrt(w*w+h*h)*Progress;
                    After.Reveal(g,x,y,(int)Math.Round(radius));
                }
                if(owner.capturingTheme)return;
                Color bg=Mix(owner.daylight.Card,owner.midnight.Card,Night);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                owner.PaintDayNight(g,b.X+(b.Width-owner.Px(20))/2,b.Y+(b.Height-owner.Px(20))/2,bg,Night);
            }
            protected override void Dispose(bool disposing){
                if(disposing){before.Dispose();if(After!=null)After.Dispose();}
                base.Dispose(disposing);
            }
        }
        ThemeFrame CaptureTheme(bool omitGlyph){
            var frame=new ThemeFrame(this);
            try{
                capturingTheme=omitGlyph;
                if(transition!=null && transition.After!=null)frame.Capture(transition);
                else{
                    frame.Capture(rail);frame.Capture(viewport);
                }
                return frame;
            }catch{frame.Dispose();throw;}
            finally{capturingTheme=false;}
        }
#if TEST_HOST
        Bitmap ThemeSnapshot(bool omitGlyph=false){
            var bitmap=new Bitmap(ClientSize.Width,ClientSize.Height,PixelFormat.Format32bppRgb);
            try{
                using(var frame=CaptureTheme(omitGlyph))
                using(var g=Graphics.FromImage(bitmap))frame.Draw(g);
                return bitmap;
            }catch{bitmap.Dispose();throw;}
        }
#endif
        void ApplyColors(){
            if(!controlsReady){
                controlsReady=true;
                PrepareControlStyles();
                themeTimer.Tick+=AnimateTheme;
            }
            CloseChoices();
            FinishMotion();
            var target=dark.Checked?midnight:daylight;
            if(Visible && WindowState!=FormWindowState.Minimized && palette!=target &&
               SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast &&
               (long)ClientSize.Width*ClientSize.Height<=9000000){
                try{
                    float start=transition!=null?transition.Night:palette==midnight?1:0;
                    var before=CaptureTheme(true);
                    var previous=transition;
                    transition=new ThemeLayer(this,before,start);
                    try{
                        Controls.Add(transition);transition.BringToFront();transition.Update();
                    }finally{if(previous!=null)previous.Dispose();}
                    SetDarkCaption();
                    SetPalette(target);
                    transition.After=CaptureTheme(true);
                    themeTime.Restart();themeTimer.Start();
                    return;
                }catch(Exception ex){
                    System.Diagnostics.Debug.WriteLine("Theme transition: "+ex.Message);
                }
            }
            EndThemeTransition();
            SetDarkCaption();SetPalette(target);
        }
        void EndThemeTransition(){
            if(transition==null)return;
            themeTimer.Stop();themeTime.Stop();
            transition.Dispose();transition=null;
        }
        void AnimateTheme(object sender,EventArgs e){
            if(transition==null)return;
            double t=Math.Min(1,themeTime.Elapsed.TotalMilliseconds/405);
            transition.Progress=(float)(1-Math.Pow(1-t,2.7));
            transition.Invalidate();
            if(t>=1){
                transition.Update();
                EndThemeTransition();
                rail.Update();viewport.Update();
            }
        }
        void SetPalette(Theme p){
            palette=p;
            BackColor=viewport.BackColor=p.Back;
            logPane.BackColor=p.Card;
            foreach(var pair in design){
                Control c=pair.Key;
                string t=TagOf(c);
                c.BackColor=c is Panel?(t=="page"?p.Back:t=="field"?p.Field:p.Card):
                    c==qr?Color.White:c==grid?p.Card:c==logBox?p.Card:c.Parent.BackColor;
                c.ForeColor=t=="brand" || t=="info" || t=="code"?p.Lemon:t=="muted" || t=="center"?p.Quiet:p.Ink;
                c.Invalidate();
            }
            Invalidate(true);
        }
        void SetState(bool online,string label){
            if(status.Text!=label || online!=isOnline) {
                isOnline=online;status.Text=label;
                tip.SetToolTip(status,label);
                status.Invalidate();
            }
        }
        static GraphicsPath Round(Rectangle r,int radius){
            var path=new GraphicsPath();int d=Math.Max(1,Math.Min(radius*2,Math.Min(r.Width,r.Height)));
            path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);
            path.CloseFigure();return path;
        }
        static void Solid(Graphics g,Color color,Rectangle bounds,int radius,Color border){
            if(bounds.Width<1 || bounds.Height<1)return;
            using(var path=Round(bounds,radius))
            using(var brush=new SolidBrush(color)){
                g.FillPath(brush,path);
                if(!border.IsEmpty)using(var pen=new Pen(border))g.DrawPath(pen,path);
            }
        }
        static void Circle(Graphics g,Color color,int x,int y,int diameter){
            using(var b=new SolidBrush(color))g.FillEllipse(b,x,y,diameter,diameter);
        }
        static void Caption(Graphics g,string str,Font font,Rectangle r,Color c,bool centered){
            TextRenderer.DrawText(g,str,font,r,c,TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|
                TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|
                (centered?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left));
        }
        void DrawChoice(Graphics g,ComboBox c){
            Color color=c.Enabled?palette.Ink:palette.Quiet;
            int w=c.Width,h=c.Height,edge=Math.Min(w,Math.Max(Px(17),SystemInformation.VerticalScrollBarWidth));
            var area=c.ClientRectangle;
            if(c.DropDownStyle==ComboBoxStyle.DropDownList){
                using(var b=new SolidBrush(palette.Field))g.FillRectangle(b,area);
                if(c==mode){DrawMode(g,-mode.Left,-mode.Top);return;}
                Caption(g,c.Text,c.Font,new Rectangle(0,0,w-edge-Px(2),h),color,false);
            }else{
                // The native button and its separator need not match the
                // system scrollbar width, especially at fractional DPI.
                var saved=g.Save();
                Rectangle edit;
                if(ChoiceFrame.Editor(c,out edit)!=IntPtr.Zero){
                    g.ExcludeClip(edit);
                    edge=Math.Max(1,w-edit.Right);
                }
                using(var b=new SolidBrush(palette.Field))g.FillRectangle(b,area);
                g.Restore(saved);
                if(c.Items.Count==0)return;
            }
            int x=w-edge/2,y=h/2;
            int dx=Math.Min(Px(4),Math.Max(2,edge/3)),dy=dx/2;
            bool open=choices!=null && choices.AnchorControl==c;
            float opening=MotionValue(c,open,4);
            dy=(int)Math.Round(dy*(1-2*opening));
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(Mix(palette.Quiet,palette.Accent,opening),Math.Max(1.45f,Px(3)*.48f))){
                pen.StartCap=pen.EndCap=LineCap.Round;
                g.DrawLines(pen,new[]{new Point(x-dx,y-dy),new Point(x,y+dy),new Point(x+dx,y-dy)});
            }
        }
        void PaintQr(object sender,PaintEventArgs e){
            if(qrSource==null)return;
            // PhoneQr draws 8 pixels per module including the quiet zone.
            int modules=Math.Max(1,qrSource.Width/8);
            int edge=Math.Max(1,Math.Min(qr.ClientSize.Width,qr.ClientSize.Height)/modules)*modules;
            var dest=new Rectangle((qr.Width-edge)/2,(qr.Height-edge)/2,edge,edge);
            var g=e.Graphics;
            g.Clear(Color.White);
            g.InterpolationMode=InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(qrSource,dest,0,0,qrSource.Width,qrSource.Height,GraphicsUnit.Pixel);
        }
        string SectionGlyph(Control c){
            if(c==benchTitle)return "wave";
            if(c==adminTitle)return "lock";
            if(c==detailTitle)return "library";
            if(c==networkTitle)return "pair";
            if(c==launcherTitle)return "game";
            if(c==webPanelTitle)return "phone";
            if(c==queuePanelTitle)return "queue";
            if(c==sessionTitle)return "invite";
            if(c==syncPanelTitle)return "wave";
            if(c==skinPanelTitle)return "layers";
            if(c==logPanelTitle)return "dev";
            return null;
        }
        void PaintSection(object sender,PaintEventArgs e){
            var title=(Label)sender;
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            int d=Px(28);
            Solid(g,palette.Tint,new Rectangle(0,(title.Height-d)/2,d,d),Px(9),Color.Empty);
            PaintGlyph(g,SectionGlyph(title),Px(4),(title.Height-Px(20))/2,palette.Lemon);
        }
        void PaintPanel(object sender,PaintEventArgs e){
            var box=(Panel)sender;var g=e.Graphics;var p=palette;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(box==rail){
                using(var pen=new Pen(p.Line)){
                    g.DrawLine(pen,box.Width-1,0,box.Width-1,box.Height);
                    if(locker.Top>manualInvite.Bottom+Px(22))
                        g.DrawLine(pen,Px(20),locker.Top-Px(15),box.Width-Px(20),locker.Top-Px(15));
                }
                int mid=markerMoving?(int)Math.Round(markerY):links[current].Top+links[current].Height/2;
                Solid(g,p.Accent,new Rectangle(Px(4),mid-Px(10),Px(3),Px(20)),Px(2),Color.Empty);
                if(Icon!=null){
                    var mark=new Rectangle(compact?(box.Width-Px(33))/2:Px(19),Px(22),Px(33),Px(33));
                    if(mark.IntersectsWith(e.ClipRectangle))g.DrawImageUnscaled(RailLogo(),mark.Location);
                }
                return;
            }
            bool field=TagOf(box)=="field";
            g.Clear(box.Parent.BackColor);
            float focus=field?MotionValue(box,box.ContainsFocus,5):0;
            var line=field?Mix(p.Line,p.Accent,focus):Mix(p.Line,p.Card,.25f);
            Solid(g,box.BackColor,new Rectangle(0,0,box.Width-1,box.Height-1),Px(field?10:16),line);
            if(box==modeBox)DrawMode(g,0,0);
            if(box==queryBox || box==localQueryBox){
                var state=g.Save();
                float size=Px(18);
                g.TranslateTransform(Px(11),(box.Height-size)/2);
                g.ScaleTransform(size/20,size/20);
                using(var pen=new Pen(Mix(p.Quiet,p.Accent,focus),1.8f)){
                    pen.EndCap=LineCap.Round;
                    g.DrawEllipse(pen,2,2,12,12);
                    g.DrawLine(pen,12.4f,12.4f,18,18);
                }
                g.Restore(state);
            }
            if(box==webPanel && !qr.Visible){
                Rectangle area=qr.Bounds;
                Solid(g,palette.Field,area,Px(12),palette.Line);
                var old=g.Save();
                g.TranslateTransform(area.X+area.Width/2f-Px(36),area.Y+area.Height/2f-Px(36));
                g.ScaleTransform(3.6f,3.6f);
                PaintGlyph(g,"phone",0,0,palette.Track);
                g.Restore(old);
            }
        }
        void PaintLibraryCount(object sender,PaintEventArgs e){
            var p=palette;var g=e.Graphics;var label=matchPanelTitle;
            g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(label.Parent.BackColor);
            int w=Math.Min(label.Width-1,TextRenderer.MeasureText(g,label.Text,label.Font).Width+Px(24));
            int h=label.Height-Px(4);
            Solid(g,p.Tint,new Rectangle(0,Px(2),w,h),h/2,Color.Empty);
            Caption(g,label.Text,label.Font,new Rectangle(0,0,w,label.Height),p.Lemon,true);
        }
        void PaintStatus(object sender,PaintEventArgs e){
            var p=palette;var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(status.Parent.BackColor);
            Color ink=isOnline?p.Lemon:p.Quiet;
            int w=Math.Min(status.Width-1,TextRenderer.MeasureText(g,status.Text,status.Font).Width+Px(31));
            var r=new Rectangle(status.Width-w-1,0,w,status.Height-1);
            Solid(g,isOnline?p.Tint:p.Soft,r,r.Height/2,Color.Empty);
            Circle(g,isOnline?p.Accent:p.Quiet,r.X+Px(13),(r.Height-Px(7))/2,Px(7));
            Caption(g,status.Text,status.Font,new Rectangle(r.X+Px(28),0,r.Width-Px(37),r.Height),ink,false);
        }
        void PaintButton(object sender,PaintEventArgs e){
            var c=(ButtonBase)sender;var g=e.Graphics;var p=palette;string t=TagOf(c);
            g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(c.Parent.BackColor);
            bool nav=t.StartsWith("nav."),side=nav || t.StartsWith("rail.");
            bool selected=nav && c==links[current];
            bool primary=t.StartsWith("primary"),linkText=t=="link",tinted=t=="tinted";
            bool over=hover==c && c.Enabled;
            float hot=c.Enabled?MotionValue(c,over):0;
            float press=c.Enabled?MotionValue(c,false,2):0;
            if(c==homeLocal || c==review || c==homePhone){PaintOverview(c,g,hot,press);return;}
            float emphasis=nav?MotionValue(c,selected,3):0;
            var check=c as CheckBox;
            bool active=check!=null && check.Checked;
            Color bg=selected || tinted?p.Tint:primary?p.Accent:c.Parent.BackColor;
            Color border=side || primary || linkText || check!=null || tinted?Color.Empty:p.Line;
            Color ink=selected || tinted || linkText?p.Lemon:primary?p.OnAccent:t=="danger"?p.Warn:side?p.Quiet:p.Ink;
            if(nav){
                bg=Mix(p.Card,p.Tint,emphasis);ink=Mix(p.Quiet,p.Lemon,emphasis);
            }
            if(!c.Enabled){bg=check!=null?c.Parent.BackColor:p.Soft;ink=p.Quiet;border=Color.Empty;}
            else{
                Color aim=primary?Mix(p.Accent,p.Ink,.13f):nav?Mix(p.Soft,p.Tint,emphasis):
                    tinted?Mix(p.Tint,p.Accent,.08f):side?p.Soft:p.Back;
                bg=Mix(bg,aim,hot);
                bg=Mix(bg,primary?p.Ink:p.Accent,press*.12f);
                if(!border.IsEmpty)border=Mix(border,p.Accent,hot*.74f);
                if(c==manualInvite){border=Mix(p.Line,p.Accent,hot);ink=p.Lemon;}
            }
            if(c.Focused && c.Enabled && ShowFocusCues)border=p.Accent;
            int w=c.Width,h=c.Height;
            if(c==locker || c==dark){
                bool locked=c==locker && !CanManage;
                bg=locked?p.Tint:Mix(p.Card,p.Soft,hot);
                border=(locked || (c.Focused && ShowFocusCues))?p.Accent:Mix(p.Line,p.Accent,hot);
                Solid(g,bg,new Rectangle(0,0,w-1,h-1),Px(10),border);
                int x=(w-Px(20))/2,y=(h-Px(20))/2;
                if(c==dark){
                    if(!capturingTheme)PaintDayNight(g,x,y,bg,p==midnight?1f:0f);
                }
                else PaintGlyph(g,locked?"lock":"unlock",x,y,locked?p.Lemon:p.Ink);
                return;
            }
            if(t=="check"){
                int x=Px(10),y=(h-Px(18))/2;
                float tick=MotionValue(c,active,1);
                Color tone=c.Enabled?p.Accent:p.Track;
                var box=new Rectangle(x,y,Px(18),Px(18));
                Solid(g,Mix(p.Field,tone,tick),box,Px(5),Mix(p.Track,tone,Math.Max(hot,tick)));
                if(c.Focused && ShowFocusCues){
                    box.Inflate(Px(3),Px(3));Solid(g,Color.Transparent,box,Px(7),p.Accent);
                }
                if(tick>0)using(var pen=new Pen(p.OnAccent,Math.Max(1.5f,Px(2)))){
                    pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                    float first=Math.Min(1,tick*2.6f),last=Math.Max(0,(tick-.385f)/.615f);
                    g.DrawLines(pen,new[]{new PointF(x+Px(4),y+Px(9)),
                        new PointF(x+Px(4)+Px(4)*first,y+Px(9)+Px(4)*first),
                        new PointF(x+Px(4)+Px(4)*first+Px(6)*last,y+Px(9)+Px(4)*first-Px(7)*last)});
                }
                Caption(g,c.Text,c.Font,new Rectangle(Px(39),0,w-Px(42),h),ink,false);
                return;
            }
            int inset=(int)Math.Round(press*Px(1));
            var face=new Rectangle(inset,inset,w-1-2*inset,h-1-2*inset);
            if(primary && c.Enabled && face.Width>1 && face.Height>1){
                using(var outline=Round(face,Px(11)))
                using(var wash=new LinearGradientBrush(face,Mix(bg,p.Lemon,.27f),
                          Mix(bg,p==midnight?Color.SkyBlue:Color.SteelBlue,.20f),20f)){
                    g.FillPath(wash,outline);
                    if(c.Focused && ShowFocusCues)
                        using(var pen=new Pen(p.Ink))g.DrawPath(pen,outline);
                }
            }else Solid(g,bg,face,Px(side?12:10),border);
            if(t=="menu"){
                bool open=c==directories?directoryOpen:choices!=null && choices.AnchorControl==c;
                int x=w-Px(18),y=h/2,dy=(int)Math.Round(Px(2)*(1-2*MotionValue(c,open,4)));
                using(var arrow=new Pen(ink,Math.Max(1.55f,Px(2)*.82f))){
                    arrow.LineJoin=LineJoin.Round;arrow.StartCap=arrow.EndCap=LineCap.Round;
                    g.DrawLines(arrow,new[]{new Point(x-Px(4),y-dy),new Point(x,y+dy),new Point(x+Px(4),y-dy)});
                }
                Caption(g,c.Text,c.Font,new Rectangle(Px(4),0,w-Px(28),h),ink,true);
            }else if(side){
                int left=compact?(w-Px(20))/2:Px(15)+(int)Math.Round(Px(2)*hot);
                PaintGlyph(g,t.Substring(t.IndexOf('.')+1),left,(h-Px(20))/2,active?p.Accent:ink);
                if(!compact) Caption(g,c.Text,c.Font,new Rectangle(Px(48),0,w-Px(check!=null?94:52),h),ink,false);
            }else if(primary && t.Contains(".")){
                int span=TextRenderer.MeasureText(g,c.Text,c.Font).Width+Px(26);
                int x=Math.Max(Px(5),(w-span)/2);
                PaintGlyph(g,t.Substring(t.IndexOf('.')+1),x,(h-Px(20))/2,ink);
                Caption(g,c.Text,c.Font,new Rectangle(x+Px(27),0,w-x-Px(30),h),ink,false);
            }else if(check!=null){
                Caption(g,c.Text,c.Font,new Rectangle(Px(53),0,w-Px(56),h),ink,false);
            }else Caption(g,c.Text,c.Font,new Rectangle(Px(2),0,w-Px(4),h),ink,true);
            if(check!=null && !(side && compact)){
                int x=side?w-Px(43):Px(10),y=(h-Px(17))/2;
                float value=MotionValue(c,active,1);
                Color off=Mix(p.Track,p.Quiet,hot*.4f);
                Solid(g,c.Enabled?Mix(off,p.Accent,value):p.Track,new Rectangle(x,y,Px(30),Px(17)),Px(9),Color.Empty);
                int stretch=(int)Math.Round(Px(3)*4*value*(1-value));
                int knob=x+Px(2)+(int)Math.Round((Px(14)-stretch)*value);
                Solid(g,c.Enabled?Mix(Color.White,p.OnAccent,value):Color.White,
                    new Rectangle(knob,y+Px(2),Px(13)+stretch,Px(13)),Px(7),Color.Empty);
            }
        }
        // A growing disc, a moving eclipse and two small glints share a
        // continuous progress value, including on rapid direction changes.
        void PaintDayNight(Graphics g,int x,int y,Color surface,float t){
            var save=g.Save();
            g.TranslateTransform(x+Px(20)/2f,y+Px(20)/2f);
            g.ScaleTransform(density/96f,density/96f);
            float light=1-t;
            Color tone=Mix(Color.FromArgb(211,128,21),Color.FromArgb(168,208,255),t);
            using(var pen=new Pen(tone,1.65f)){
                pen.StartCap=pen.EndCap=LineCap.Round;
                var spin=g.Save();
                g.RotateTransform(65*t);
                if(light>.07f){
                    pen.Color=Mix(surface,tone,light);
                    for(int i=0;i<8;i++){
                        g.DrawLine(pen,0,7+1.7f*t,0,9);
                        g.RotateTransform(45);
                    }
                }
                g.Restore(spin);
            }
            float radius=4.65f+3.75f*t;
            using(var disc=new SolidBrush(tone))
            using(var cut=new SolidBrush(surface)){
                g.FillEllipse(disc,-radius,-radius,radius*2,radius*2);
                float shift=4+9*light,r=radius*.91f;
                g.FillEllipse(cut,shift-r,-shift-r,r*2,r*2);
                if(t>.51f){
                    float k=(t-.51f)/.49f;
                    Star(g,disc,4,-5,2.55f*k);
                    Star(g,disc,8,-.8f,1.42f*k);
                }
            }
            g.Restore(save);
        }
        static void Star(Graphics g,Brush b,float x,float y,float r){
            float a=r*.28f;
            g.FillPolygon(b,new[]{new PointF(x,y-r),new PointF(x+a,y-a),new PointF(x+r,y),new PointF(x+a,y+a),
                new PointF(x,y+r),new PointF(x-a,y+a),new PointF(x-r,y),new PointF(x-a,y-a)});
        }
        void PaintGlyph(Graphics g,string name,int x,int y,Color color){
            var state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(density/96f,density/96f);
            using(var pen=new Pen(color,1.65f)){
                pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                switch(name){
                    case "pair":
                        g.DrawArc(pen,1,5,10,10,50,260);g.DrawArc(pen,9,5,10,10,230,260);
                        g.DrawLine(pen,6,10,14,10);break;
                    case "game":
                        using(var pad=Round(new Rectangle(1,4,18,12),5))g.DrawPath(pen,pad);
                        g.DrawLine(pen,4,10,8,10);g.DrawLine(pen,6,8,6,12);
                        Circle(g,color,12,10,2);Circle(g,color,14,8,2);break;
                    case "wave":
                        for(int j=0;j<5;j++){
                            int d=j==2?8:j==0 || j==4?2:5;
                            g.DrawLine(pen,2+j*4,10-d,2+j*4,10+d);
                        }break;
                    case "layers":
                        g.DrawPolygon(pen,new[]{new Point(2,6),new Point(10,2),new Point(18,6),new Point(10,10)});
                        for(int j=10;j<=14;j+=4)
                            g.DrawLines(pen,new[]{new Point(2,j),new Point(10,j+4),new Point(18,j)});
                        break;
                    case "queue":
                        for(int j=4;j<=16;j+=6){
                            Circle(g,color,2,j-1,2);g.DrawLine(pen,7,j,17,j);
                        }break;
                    case "home":
                        using(var frame=Round(new Rectangle(2,3,16,11),2))g.DrawPath(pen,frame);
                        g.DrawLine(pen,6,17,14,17);g.DrawLine(pen,10,14,10,17);break;
                    case "library":
                        g.DrawLine(pen,2,4,10,4);g.DrawLine(pen,2,9,8,9);g.DrawLine(pen,2,14,6,14);
                        g.DrawEllipse(pen,10,12,5,5);g.DrawLine(pen,15,14,15,4);g.DrawLine(pen,15,4,18,6);break;
                    case "local":
                        using(var album=Round(new Rectangle(2,2,16,16),4))g.DrawPath(pen,album);
                        g.DrawEllipse(pen,5.4f,5.4f,9.2f,9.2f);Circle(g,color,9,9,2);break;
                    case "settings":
                        for(int i=0;i<3;i++){
                            int cy=4+i*6,cx=i==1?13:7;
                            g.DrawLine(pen,2,cy,cx-2,cy);g.DrawLine(pen,cx+2,cy,18,cy);
                            g.DrawEllipse(pen,cx-2,cy-2,4,4);
                        }break;
                    case "phone":
                        using(var frame=Round(new Rectangle(5,1,11,18),2))g.DrawPath(pen,frame);
                        g.DrawLine(pen,9,16,12,16);break;
                    case "dev":
                        g.DrawLines(pen,new[]{new Point(6,6),new Point(2,10),new Point(6,14)});
                        g.DrawLines(pen,new[]{new Point(14,6),new Point(18,10),new Point(14,14)});
                        g.DrawLine(pen,12,3,8,17);break;
                    case "invite":
                        g.DrawEllipse(pen,3,2,7,7);g.DrawArc(pen,1,12,12,10,180,180);
                        g.DrawLine(pen,13,8,19,8);g.DrawLine(pen,16,5,16,11);break;
                    case "lock":case "unlock":
                        using(var body=Round(new Rectangle(3,8,14,10),3))g.DrawPath(pen,body);
                        g.DrawArc(pen,6,1,8,8,180,180);g.DrawLine(pen,6,5,6,8);
                        if(name=="lock")g.DrawLine(pen,14,5,14,8);
                        g.DrawLine(pen,10,12,10,14);break;
                    case "play":
                        using(var b=new SolidBrush(color))g.FillPolygon(b,new[]{new Point(5,3),new Point(16,10),new Point(5,17)});break;
                    case "refresh":
                        g.DrawArc(pen,3,3,14,14,4,305);
                        g.DrawLines(pen,new[]{new Point(11,5),new Point(16,5),new Point(16,1)});break;
                }
            }
            g.Restore(state);
        }
    }
}

