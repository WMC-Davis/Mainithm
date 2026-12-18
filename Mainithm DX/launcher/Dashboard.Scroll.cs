using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        // The rail has its own client area. Its pixels are never shared with
        // a non-client scrollbar, even while a child HWND is busy repainting.
        sealed class ScrollLane : Control
        {
            readonly MainWindow owner;
            readonly bool vertical;
            readonly Action<int> move;
            readonly Action<int> wheel;
            int page,maximum,position,grab=-1;
            bool hot;
            internal ScrollLane(MainWindow owner,bool vertical,Action<int> move,Action<int> wheel){
                this.owner=owner;this.vertical=vertical;this.move=move;this.wheel=wheel;
                DoubleBuffered=true;ResizeRedraw=true;TabStop=false;
                SetStyle(ControlStyles.Selectable,false);
                AccessibleRole=AccessibleRole.ScrollBar;
                AccessibleName=vertical?"垂直滚动":"水平滚动";
                Cursor=Cursors.Hand;Visible=false;
            }
            internal int Maximum {get{return maximum;}}
            internal int Position {get{return position;}}
            internal void SetRange(int limit,int visible,int value){
                limit=Math.Max(0,limit);
                value=Math.Max(0,Math.Min(limit,value));
                if(maximum==limit && page==visible && position==value)return;
                bool toggle=(maximum>0)!=(limit>0);
                maximum=limit;page=Math.Max(1,visible);position=value;
                if(toggle){Visible=limit>0;if(limit<=0)Capture=false;}
                Invalidate();
            }
            int Pad {get{return owner.Px(3);}}
            int Space {get{return Math.Max(1,(vertical?Height:Width)-2*Pad);}}
            int Length {get{return Math.Min(Space,Math.Max(owner.Px(28),(int)Math.Round(Space*(double)page/Math.Max(1,page+maximum))));}}
            int Start {get{return Pad+(int)Math.Round((Space-Length)*(double)position/Math.Max(1,maximum));}}
            protected override void OnPaint(PaintEventArgs e){
                if(maximum<=0)return;
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                float over=owner.MotionValue(this,hot || grab>=0);
                int thickness=Math.Max(3,owner.Px(5)+(int)Math.Round(owner.Px(2)*over));
                Rectangle rect=vertical?new Rectangle((Width-thickness)/2,Start,thickness,Length):
                    new Rectangle(Start,(Height-thickness)/2,Length,thickness);
                Solid(g,grab>=0?owner.palette.Accent:Mix(owner.palette.Track,owner.palette.Quiet,over*.8f),
                      rect,(thickness+1)/2,Color.Empty);
            }
            void Highlight(bool value){
                hot=value;owner.Animate(this,hot || grab>=0);
            }
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);Highlight(true);}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);Highlight(false);}
            protected override void OnMouseWheel(MouseEventArgs e){
                var handled=e as HandledMouseEventArgs;
                if(handled!=null)handled.Handled=true;
                wheel(e.Delta);
            }
            protected override void OnMouseDown(MouseEventArgs e){
                if(e.Button!=MouseButtons.Left || maximum==0)return;
                int offset=(vertical?e.Y:e.X)-Start;
                grab=offset>=0 && offset<Length?offset:Length/2;
                Capture=true;Drag(e);Invalidate();
            }
            void Drag(MouseEventArgs e){
                int travel=Space-Length;
                if(travel<1)return;
                int offset=(vertical?e.Y:e.X)-grab-Pad;
                move((int)Math.Round(maximum*(double)Math.Max(0,Math.Min(travel,offset))/travel));
            }
            protected override void OnMouseMove(MouseEventArgs e){if(grab>=0 && Capture)Drag(e);}
            protected override void OnMouseUp(MouseEventArgs e){Capture=false;}
            protected override void OnMouseCaptureChanged(EventArgs e){
                if(!Capture){grab=-1;Highlight(ClientRectangle.Contains(PointToClient(Cursor.Position)));Invalidate();}
                base.OnMouseCaptureChanged(e);
            }
        }

        // There is exactly one scroll extent, calculated from the active page.
        // The old AutoScroll layout counted hidden pages and could allocate a
        // second scrollbar at fractional DPI even when everything fitted.
        sealed class PageViewport : Panel
        {
            readonly MainWindow owner;
            internal readonly ScrollLane Vertical,Horizontal;
            readonly FrameTimer coast;
            readonly Axis down=new Axis(),across=new Axis();
            readonly System.Diagnostics.Stopwatch elapsed=new System.Diagnostics.Stopwatch();
            int x,y,maxX,maxY,visibleWidth,visibleHeight;
            int slide,origin;
            double Now {get{return owner.motionTime.Elapsed.TotalMilliseconds;}}
            Panel page;
            internal PageViewport(MainWindow owner){
                this.owner=owner;coast=owner.CreateFrameTimer();Name="viewport";TabIndex=1;DoubleBuffered=true;
                Vertical=new ScrollLane(owner,true,v=>Jump(x,v),Wheel);
                Horizontal=new ScrollLane(owner,false,v=>Jump(v,y),d=>ScrollAxis(true,d));
                Controls.Add(Vertical);Controls.Add(Horizontal);
                coast.Tick+=delegate{
                    if(slide!=0){
                        double progress=Math.Min(1,elapsed.Elapsed.TotalMilliseconds/167.0);
                        slide=(int)Math.Round(origin*(1-EnterEase(progress)));
                        MoveTo(x,y);
                        if(slide==0)coast.Stop();
                        return;
                    }
                    double now=Now;
                    down.Sample(now);across.Sample(now);
                    MoveTo((int)Math.Round(across.Value),(int)Math.Round(down.Value));
                    if(!down.Running && !across.Running)coast.Stop();
                };
            }
            // Buffer the native children of each page together, but keep the
            // viewport and its independent scroll lanes outside that surface.
            // Moving the page can then reuse its pixels instead of compositing
            // every descendant for each wheel tick and each entry frame.
            [DllImport("user32.dll",EntryPoint="GetWindowLongW")]
            static extern int ReadStyle(IntPtr window,int index);
            [DllImport("user32.dll",EntryPoint="SetWindowLongW")]
            static extern int WriteStyle(IntPtr window,int index,int value);
            static void BufferPage(object sender,EventArgs e){
                const int extended=-20,composited=0x02000000;
                IntPtr handle=((Panel)sender).Handle;
                int style=ReadStyle(handle,extended);
                if((style&composited)==0)WriteStyle(handle,extended,style|composited);
            }
            protected override void OnControlAdded(ControlEventArgs e){
                base.OnControlAdded(e);
                if(!(e.Control is Panel))return;
                e.Control.HandleCreated+=BufferPage;
                if(e.Control.IsHandleCreated)BufferPage(e.Control,EventArgs.Empty);
            }
            protected override void OnControlRemoved(ControlEventArgs e){
                if(e.Control is Panel)e.Control.HandleCreated-=BufferPage;
                base.OnControlRemoved(e);
            }
            internal new Point AutoScrollPosition {
                get{return new Point(-x,-y);}
                set{Jump(value.X,value.Y);}
            }
            internal void Fit(Panel active,int contentHeight){
                page=active;
                int gutter=owner.Px(14),minWidth=owner.Px(744);
                visibleHeight=Height;
                visibleWidth=Width-(contentHeight>Height?gutter:0);
                if(visibleWidth<minWidth){
                    visibleHeight=Math.Max(1,Height-gutter);
                    if(contentHeight>visibleHeight)visibleWidth=Width-gutter;
                }
                int width=Math.Max(minWidth,Math.Min(owner.Px(1120),visibleWidth));
                int height=Math.Max(contentHeight,visibleHeight);
                maxX=Math.Max(0,width-visibleWidth);maxY=Math.Max(0,height-visibleHeight);
                Vertical.SetBounds(Width-gutter,0,gutter,visibleHeight);
                Horizontal.SetBounds(0,Height-gutter,visibleWidth,gutter);
                active.Size=new Size(width,height);
                Jump(x,y);
            }
            void MoveTo(int left,int top){
                if(page==null)return;
                if(x!=left || y!=top)owner.CloseChoices();
                x=left;y=top;
                page.Location=new Point(Math.Max(0,(visibleWidth-page.Width)/2)-x,-y+slide);
                Vertical.SetRange(maxY,visibleHeight,y);Horizontal.SetRange(maxX,visibleWidth,x);
            }
            void Jump(int left,int top){
                coast.Stop();slide=0;
                across.Jump(Math.Max(0,Math.Min(maxX,left)));down.Jump(Math.Max(0,Math.Min(maxY,top)));
                MoveTo((int)across.Value,(int)down.Value);
            }
            internal void EnterPage(int direction){
                if(!owner.MotionEnabled || direction==0 || page==null || x!=0 || y!=0)return;
                slide=origin=owner.Px(12)*direction;
                MoveTo(x,y);elapsed.Restart();coast.Start();
            }
            internal void Reset(){page=null;coast.Stop();slide=x=y=0;}
            internal new void ScrollControlIntoView(Control child){
                if(page==null || !page.Contains(child))return;
                int left=0,top=0;
                for(Control c=child;c!=page;c=c.Parent){left+=c.Left;top+=c.Top;}
                int pad=owner.Px(8);
                int nx=left<x?left-pad:left+child.Width>x+visibleWidth?left+child.Width-visibleWidth+pad:x;
                int ny=top<y?top-pad:top+child.Height>y+visibleHeight?top+child.Height-visibleHeight+pad:y;
                if(nx!=x || ny!=y)Jump(nx,ny);
            }
            internal void Wheel(int delta){
                ScrollAxis(maxX>0 && (maxY==0 || (ModifierKeys&Keys.Shift)!=0),delta);
            }
            void ScrollAxis(bool horizontal,int delta){
                int lines=SystemInformation.MouseWheelScrollLines;
                int limit=horizontal?maxX:maxY,extent=horizontal?visibleWidth:visibleHeight;
                if(delta==0 || lines==0 || limit==0)return;
                if(slide!=0)Jump(x,y);
                double pixels=lines<0?extent:Math.Min(extent,lines*owner.Px(32));
                var axis=horizontal?across:down;
                axis.Wheel(delta,-delta*pixels/120,limit,owner.Px(16),Now,owner.MotionEnabled,owner.BeginWheelInput());
                MoveTo((int)Math.Round(across.Value),(int)Math.Round(down.Value));
                if(across.Running || down.Running)coast.Start();else coast.Stop();
            }
            protected override void OnMouseWheel(MouseEventArgs e){
                var handled=e as HandledMouseEventArgs;
                if(handled!=null){if(handled.Handled)return;handled.Handled=true;}
                Wheel(e.Delta);
            }
            internal void FinishScroll(){if(coast.Enabled)Jump((int)Math.Round(across.Goal),(int)Math.Round(down.Goal));}
            protected override void Dispose(bool disposing){if(disposing)coast.Dispose();base.Dispose(disposing);}
        }

        // Retain native selection and copying for the log text box.
        // Only the client rectangle reaches the clipping panel.
        // No window-DC overpainting and no intercepting WM_NCPAINT.
        sealed class NativePane : Control
        {
            [StructLayout(LayoutKind.Sequential)]
            struct ScrollInfo {public int Size,Mask,Min,Max,Page,Position,Track;}
            [DllImport("user32.dll")]static extern bool GetScrollInfo(IntPtr handle,int bar,ref ScrollInfo range);
            [DllImport("user32.dll",EntryPoint="SendMessageW")]
            static extern IntPtr Send(IntPtr h,int msg,IntPtr w,IntPtr l);
            readonly MainWindow owner;
            readonly Control source;
            readonly Panel clip=new Panel();
            internal readonly ScrollLane Vertical;
            bool fitting;
            internal int DisplayWidth {get{return Math.Max(1,Width-owner.Px(14));}}
            internal NativePane(MainWindow owner,Control source){
                this.owner=owner;this.source=source;
                Name=source.Name+"Surface";TabStop=false;TabIndex=source.TabIndex;DoubleBuffered=true;
                SetStyle(ControlStyles.Selectable,false);
                Vertical=new ScrollLane(owner,true,MoveBar,Scroll);
                Controls.AddRange(new Control[]{clip,Vertical});
                clip.Controls.Add(source);
                source.Location=Point.Empty;
                source.ClientSizeChanged+=delegate{Sync();};
                source.HandleCreated+=delegate{new Watch(this,source.Handle);Sync();};
                source.VisibleChanged+=delegate{Sync();};
                if(source.IsHandleCreated)new Watch(this,source.Handle);
            }
            void Scroll(int delta){
                if(source.IsHandleCreated)
                    Send(source.Handle,0x20a,new IntPtr(unchecked(delta<<16)),IntPtr.Zero);
            }
            ScrollInfo VerticalRange(){
                var r=new ScrollInfo{Size=Marshal.SizeOf(typeof(ScrollInfo)),Mask=7};
                if(!source.IsHandleCreated || !GetScrollInfo(source.Handle,1,ref r) || r.Page<=0)
                    return new ScrollInfo();
                return r;
            }
            static int Limit(ScrollInfo r){return r.Page<=0?0:Math.Max(0,r.Max-r.Min+1-r.Page);}
            internal void Sync(){
                if(fitting || IsDisposed || source.IsDisposed || Height<1 || Width<1)return;
                fitting=true;
                try{
                    int gutter=owner.Px(14);
                    int width=DisplayWidth,height=Height;
                    clip.SetBounds(0,0,DisplayWidth,height);
                    for(int i=0;i<4;i++){
                        if(source.ClientSize.Width==width && source.ClientSize.Height==height)break;
                        // WinForms SizeFromClientSize ignores dynamic WS_[VH]SCROLL.
                        // Use the measured non-client extents of the live HWND.
                        int ncWidth=Math.Max(0,source.Width-source.ClientSize.Width);
                        int ncHeight=Math.Max(0,source.Height-source.ClientSize.Height);
                        source.Size=new Size(width+ncWidth,height+ncHeight);
                    }
                    var v=VerticalRange();
                    Vertical.SetBounds(DisplayWidth,0,gutter,clip.Height);
                    Vertical.SetRange(Limit(v),v.Page,v.Position-v.Min);
                }finally{fitting=false;}
            }
            internal void MoveBar(int value){
                var range=VerticalRange();
                int delta=Math.Max(0,Math.Min(Limit(range),value))+range.Min-range.Position;
                if(delta==0 || !source.IsHandleCreated)return;
                Send(source.Handle,0xb6,IntPtr.Zero,new IntPtr(delta)); // EM_LINESCROLL
                Sync();
            }
            protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);if(source!=null)Sync();}
#if TEST_HOST
            internal void CheckClip(){
                if(clip.Width>source.Left+source.ClientSize.Width || clip.Height>source.ClientSize.Height)
                    throw new InvalidOperationException("Native scrollbar exposed on "+source.Name);
            }
#endif
            sealed class Watch : NativeWindow
            {
                readonly NativePane pane;
                internal Watch(NativePane pane,IntPtr handle){
                    this.pane=pane;AssignHandle(handle);
                }
                protected override void WndProc(ref Message m){
                    // WM_PRINT can bypass ancestor clipping in DrawToBitmap.
                    // Never include the system frame in a theme snapshot.
                    if(m.Msg==0x317)m.LParam=new IntPtr(m.LParam.ToInt64() & ~2L);
                    base.WndProc(ref m);
                    switch(m.Msg){
                        case 0xf:case 0x115:case 0x114:case 0x20a:case 0x101:
                        case 0xb6:case 0xc2:case 0xc:
                            pane.Sync();break;
                    }
                }
            }
        }
        NativePane logPane;
        NativePane Enclose(Control source){
            Control parent=source.Parent;
            var bounds=source.Bounds;
            var pane=new NativePane(this,source){Bounds=bounds};
            parent.Controls.Add(pane);
            design[pane]=design[source];anchors[pane]=anchors[source];fontSpecs[pane]=fontSpecs[source];
            return pane;
        }
    }
}
