using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr param,string text);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int id,ref int value,int size);
        readonly ToolTip tip=new ToolTip();
        readonly Dictionary<Control,Rectangle> design=new Dictionary<Control,Rectangle>();
        readonly Dictionary<Control,AnchorStyles> anchors=new Dictionary<Control,AnchorStyles>();
        readonly Dictionary<Control,Font> fontSpecs=new Dictionary<Control,Font>();
        readonly Dictionary<string,Font> fonts=new Dictionary<string,Font>();
        PageViewport viewport;
        Panel[] boards;
        Button[] links;
        int current,density=96;
        bool ready,reflowing,compact,isOnline;
        Control hover;
        Theme palette=new Theme(false);
        static string TagOf(Control c){return c.Tag as string ?? "";}
        int Px(int n){return (int)Math.Round(n*density/96.0,MidpointRounding.AwayFromZero);}
        Font Face(Font original){
            int pixels=Px((int)Math.Round(original.Size));
            string key=original.Name+"/"+pixels+"/"+original.Style;
            Font value;
            if(!fonts.TryGetValue(key,out value)){
                value=UiFamily.Make(Math.Max(10,pixels),original.Style);
                fonts.Add(key,value);
            }
            return value;
        }
        void PrepareDashboard(){
            SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            SuspendLayout();
            rail.TabIndex=0;viewport=new PageViewport(this);
            Controls.Add(viewport);
            themeTimer=CreateFrameTimer();motionTimer=CreateFrameTimer();
            CreateLocalPage();CreateGrid();PrepareLibrary();PrepareHome();PrepareBench();
            links=new[]{navHome,navLibrary,navPhone,navDev,navLocal};
            boards=new[]{pageHome,pageLibrary,pagePhone,pageDev,pageLocal};
            // The tabs stay editable in Visual Studio. At runtime only the
            // selected page takes up space, with the rail handling navigation.
            for(int i=0;i<boards.Length;i++){
                int index=i;
                links[i].Click+=delegate{Go(index);};
                boards[i].Visible=i==0;
                viewport.Controls.Add(boards[i]);
                CaptureDesign(boards[i]);
            }
            Controls.Remove(pages);pages.Dispose();
            CaptureDesign(rail);
            logPane=Enclose(logBox);
            viewport.Resize+=delegate{if(!reflowing)LayoutBoard();};
            Resize+=delegate{EndThemeTransition();LayoutBoard();};
            dark.CheckedChanged+=delegate{ApplyColors();};
            SetHint(query,"搜曲名、别名、作者或 ID");
            SetHint(game,"选择或拖入游戏目录");
            SetHint(script,"选择或拖入启动脚本、程序或快捷方式");
            SetHint(song,"选择或输入乐曲名");
            Rectangle area=Screen.PrimaryScreen.WorkingArea;
            int initial;
            using(var g=Graphics.FromHwnd(IntPtr.Zero))initial=(int)Math.Round(g.DpiX);
            EnablePrecisionInput();
            ready=true;
            ApplyDpi(initial,area);
            ClientSize=new Size(Math.Min(Px(1096),area.Width-22),Math.Min(Px(738),area.Height-56));
            ApplyColors();ResumeLayout(true);LayoutBoard();
        }
        Button directories;
        bool directoryOpen;
        void PrepareLibrary(){
            // Keep the scan result beside the page title. The directory editor
            // only occupies space while the operator is actually using it.
            LibrarySub.Dispose();
            LibraryTitle.Anchor=AnchorStyles.Left|AnchorStyles.Top;
            LibraryTitle.Width=122;
            pageLibrary.Controls.AddRange(new Control[]{matchPanelTitle,matchText,allow});
            matchPanelTitle.Anchor=LibraryTitle.Anchor;
            matchPanelTitle.SetBounds(162,25,184,32);
            matchPanelTitle.Font=filter.Font;
            matchPanelTitle.Paint+=PaintLibraryCount;
            matchText.SetBounds(33,64,610,26);
            matchText.TextChanged+=delegate{tip.SetToolTip(matchText,matchText.Text);};
            allow.SetBounds(659,65,205,32);
            directories=new Button{Name="directories",Text="更新目录",Tag="menu",
                TabIndex=1,FlatStyle=FlatStyle.Flat,Font=scan.Font,Anchor=scan.Anchor,
                Bounds=new Rectangle(562,22,134,39)};
            directories.FlatAppearance.BorderSize=0;
            pageLibrary.Controls.Add(directories);
            matchPanel.Height=66;
            extraLabel.Top=extraBox.Top=browseExtra.Top=15;
            matchPanel.Visible=false;
            directories.Click+=delegate{SetDirectoryOpen(!directoryOpen);};
        }
        void SetDirectoryOpen(bool open){
            if(directoryOpen==open)return;
            if(!open && matchPanel.ContainsFocus)directories.Focus();
            directoryOpen=open;
            viewport.FinishScroll();
            Animate(directories,open,4);
            if(!open)matchPanel.Hide();
            LayoutBoard();
            if(open)matchPanel.Show();
            directories.Invalidate();
        }
        void CaptureDesign(Control c){
            if(c.TabStop && !(c is Panel)){
                c.Enter+=delegate{
                    if(!reflowing && ready && !closing && viewport.Contains(c))viewport.ScrollControlIntoView(c);
                };
            }
            design.Add(c,c.Bounds);anchors.Add(c,c.Anchor);fontSpecs.Add(c,c.Font);
            c.Anchor=AnchorStyles.Left|AnchorStyles.Top;
            if(c is ComboBox){
                var combo=(ComboBox)c;
                var frame=new ChoiceFrame(this,combo);
                combo.HandleCreated+=delegate{frame.AssignHandle(combo.Handle);};
                if(combo.IsHandleCreated)frame.AssignHandle(combo.Handle);
                combo.SelectedIndexChanged+=delegate{combo.Invalidate();};
                combo.EnabledChanged+=delegate{combo.Invalidate();};
            }
            if(c is ButtonBase){
                c.Cursor=Cursors.Hand;c.Paint+=PaintButton;
                c.MouseEnter+=delegate{hover=c;Animate(c,true);};
                c.MouseLeave+=delegate{if(hover==c)hover=null;Animate(c,false);};
                var toggle=c as CheckBox;
                if(toggle!=null && toggle!=dark)toggle.CheckedChanged+=delegate{Animate(toggle,toggle.Checked,1);};
                c.MouseDown+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)Animate(c,true,2);};
                c.MouseCaptureChanged+=delegate{if(!c.Capture)Animate(c,false,2);};
                c.Enter+=delegate{c.Invalidate();};c.Leave+=delegate{c.Invalidate();};
                tip.SetToolTip(c,c.Text);c.AccessibleName=c.Text;
                c.TextChanged+=delegate{if(ready){tip.SetToolTip(c,c.Text);c.AccessibleName=c.Text;}};
            }
            if(c is Panel && TagOf(c)!="page"){
                c.Paint+=PaintPanel;c.Resize+=delegate{c.Invalidate();};
                if(TagOf(c)=="field"){
                    c.Enter+=delegate{Animate(c,true,5);};
                    c.Leave+=delegate{Animate(c,false,5);};
                    c.Click+=delegate{
                        if(c.Controls.Count==0)return;
                        if(c==modeBox)return;
                        Control input=c.Controls[0];input.Focus();
                        var selector=input as ComboBox;
                        if(selector!=null && selector.Enabled && selector.DropDownStyle==ComboBoxStyle.DropDownList)
                            selector.DroppedDown=true;
                    };
                }
            }
            if(c==status) c.Paint+=PaintStatus;
            if(c is Label){
                Label l=(Label)c;
                if(SectionGlyph(l)!=null)l.Paint+=PaintSection;
                if(TagOf(c)=="info" || c==status) l.TextAlign=ContentAlignment.MiddleRight;
                if(TagOf(c)=="center") l.TextAlign=ContentAlignment.MiddleCenter;
            }
            foreach(Control child in c.Controls)CaptureDesign(child);
        }
        void Go(int page){
            if(!ready)return;
            EndThemeTransition();
            CloseChoices();
            viewport.SuspendLayout();
            int direction=Math.Sign(links[page].Top-links[current].Top);
            viewport.Reset();
            if(current!=page){
                if(current==4)songList.FinishScroll();
                int previous=current;
                boards[current].Hide();
                current=page;
                if(page==3){updateAt=0;SyncDiagnostics(CanManage,link!=null && link.Connected);}
                // Create the page handles at their final size on the first visit.
                LayoutBoard();
                boards[current].Show();
                MoveMarker(links[previous]);
                Animate(links[previous],false,3);
                Animate(links[current],true,3);
            }else LayoutBoard();
            viewport.ResumeLayout(false);
            rail.Invalidate();
            if(page==1)query.Focus();
            if(page==2)RefreshAdapters();
            if(page==4){SyncLocalPage();localQuery.Focus();}
            viewport.EnterPage(direction);
        }
        void ApplyDpi(int value,Rectangle screen){
            if(!ready)return;
            markerMoving=false;
            density=Math.Max(72,Math.Min(value,Math.Min(screen.Width*96/870,screen.Height*96/525)));
            MinimumSize=new Size(Px(867),Px(510));
            reflowing=true;
            try{
                foreach(var pair in fontSpecs)pair.Key.Font=Face(pair.Value);
                song.DropDownHeight=Px(280);
                grid.FitColumns();
            }finally{reflowing=false;}
            LayoutBoard();Invalidate(true);
        }
        void LayoutBoard(){
            if(!ready || reflowing || WindowState==FormWindowState.Minimized || ClientSize.Width<100)return;
            reflowing=true;
            try{
                bool slim=ClientSize.Width<Px(978);
                int bar=slim?Px(76):Px(design[rail].Width);
                compact=slim;
                rail.SetBounds(0,0,bar,ClientSize.Height);
                Arrange(rail);
                bool shortRail=rail.Height<Px(552);
                if(!shortRail)manualInvite.Top=Px(345);
                brand.Visible=!slim;
                version.Visible=!slim && !shortRail;
                if(shortRail || slim){
                    locker.Top=rail.Height-Px(slim?104:61);
                    dark.Top=rail.Height-Px(slim?56:61);
                }
                if(slim)foreach(Control c in rail.Controls)
                    if(c is ButtonBase)c.SetBounds(Px(12),c.Top,Px(52),c.Height);
                viewport.SetBounds(bar,0,ClientSize.Width-bar,ClientSize.Height);
                Panel active=boards[current];
                shortHome=viewport.Height<Px(630);
                int natural=active==pageHome?design[launcher].Bottom+(shortHome?105:158):design[active].Height;
                viewport.Fit(active,Px(natural)-(active==pageDev?Px(106-diagnosticSpace):0));
                Arrange(active);
                rail.Invalidate();
            }finally{reflowing=false;}
        }
        void Arrange(Control parent){
            var rect=design[parent];
            int dx=parent.ClientSize.Width-Px(rect.Width),dy=parent.ClientSize.Height-Px(rect.Height);
            parent.SuspendLayout();
            foreach(Control child in parent.Controls){
                Rectangle original;
                if(!design.TryGetValue(child,out original))continue;
                AnchorStyles flags=anchors[child];
                int x=Px(original.X),y=Px(original.Y),w=Px(original.Width),h=Px(original.Height);
                bool relative=parent==network && (child is Panel || child.Name.EndsWith("Label",StringComparison.Ordinal));
                if(relative){
                    x+=dx*(original.X-24)/(rect.Width-48);
                    w+=dx*original.Width/(rect.Width-48);
                }else{
                    if((flags&AnchorStyles.Right)!=0){if((flags&AnchorStyles.Left)!=0)w+=dx;else x+=dx;}
                    if((flags&AnchorStyles.Bottom)!=0){if((flags&AnchorStyles.Top)!=0)h+=dy;else y+=dy;}
                }
                if(TagOf(parent)=="field"){
                    int hPref=child.PreferredSize.Height;
                    h=hPref>0?Math.Min(parent.Height-Px(4),hPref):h;
                    y=(parent.Height-h)/2;
                }
                if(child is Label && SectionGlyph(child)!=null)
                    child.Padding=new Padding(Px(36),0,0,0);
                if(child==query || child==localQuery){x+=Px(25);w-=Px(25);}
                if(child==songsPanel){
                    int space=Px(directoryOpen?78:155);
                    y-=space;h+=space;
                }
                if(parent==pageHome)LayoutHome(child,ref x,ref y,ref w,ref h);
                if(child==mode){x=Px(4);w=parent.Width-2*x;}
                if(parent==bench)PlaceReading(child,ref x,ref w);
                FitSettings(parent,child,ref x,ref y,ref w,ref h);
                child.SetBounds(x,y,Math.Max(1,w),Math.Max(1,h));
                if(child is Panel)Arrange(child);
            }
            parent.ResumeLayout(false);
        }
        void FitSettings(Control parent,Control c,ref int x,ref int y,ref int w,ref int h){
            if(parent==pageDev){
                int free=parent.ClientSize.Width-Px(80),left=free*55/100;
                if(c==syncPanel)w=left;
                if(c==skinPanel){x=Px(48)+left;y=Px(design[syncPanel].Top);w=free-left;h=Px(151);}
                if(c==logPanel){y+=Px(diagnosticSpace-106);h-=Px(diagnosticSpace-106);}
            }else if(parent==syncPanel){
                int right=parent.Width-Px(22);
                if(c==sim){x=right-Px(118);w=Px(118);}
                if(c==syncPanelTitle)w=right-Px(155);
                if(c==trimLabel)w=Px(127);
                if(c==trimBox){w=Math.Min(right-Px(155),Px(210));x=right-w;}
            }else if(parent==skinPanel){
                int space=parent.Width-Px(56);
                if(c==skinPanelTitle || c==styleLabel)w=parent.Width-Px(48);
                if(c==import || c==restore){
                    int first=space*53/100;
                    x=Px(22)+(c==import?0:first+Px(12));w=c==import?first:space-first;
                    y=Px(94);h=Px(38);
                }
            }
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(ready){
                if((key&Keys.Modifiers)==Keys.Control && (key&Keys.KeyCode)>=Keys.D1 && (key&Keys.KeyCode)<=Keys.D5){
                    int page=new[]{0,4,1,2,3}[(int)(key&Keys.KeyCode)-(int)Keys.D1];
                    Go(page);return true;
                }
                if(key==Keys.F5 && (current==1 || current==4) && scan.Enabled){StartScan();return true;}
                if(key==Keys.Escape && current==1 && query.Focused && query.Text.Length!=0){
                    query.Clear();return true;
                }
                if(key==(Keys.Control|Keys.F)){if(current==4){localQuery.Focus();localQuery.SelectAll();}else{Go(1);query.Focus();query.SelectAll();}return true;}
            }
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);
            if(!ready)return;
            try{
                int dpi=(int)GetDpiForWindow(Handle);
                if(dpi>0)ApplyDpi(dpi,Screen.FromHandle(Handle).WorkingArea);
            }catch(EntryPointNotFoundException){}
            SetDarkCaption();
        }
        void SetDarkCaption(){
            if(!IsHandleCreated)return;
            try{int modeValue=dark.Checked?1:0;DwmSetWindowAttribute(Handle,20,ref modeValue,4);}
            catch(EntryPointNotFoundException){}catch(DllNotFoundException){}
        }
        protected override void WndProc(ref Message m){
            if(ready && m.Msg==0x02e0 && m.LParam!=IntPtr.Zero){
                var r=m.LParam;
                var proposed=Rectangle.FromLTRB(Marshal.ReadInt32(r),Marshal.ReadInt32(r,4),Marshal.ReadInt32(r,8),Marshal.ReadInt32(r,12));
                var target=Screen.FromRectangle(proposed);
                var area=target.WorkingArea;
                ApplyDpi(m.WParam.ToInt32()&65535,area);
                if(WindowState==FormWindowState.Normal)SetBounds(proposed.X,proposed.Y,Math.Min(proposed.Width,area.Width),Math.Min(proposed.Height,area.Height));
                m.Result=IntPtr.Zero;return;
            }
            base.WndProc(ref m);
        }
        void ReleaseDashboard(){
            if(!ready)return;
            if(touchpadRegistered){RegisterTouchpadCapableThread(false);touchpadRegistered=false;}
            ReleaseControlStyles();
            ReleaseLocalPage();
            ready=false;closing=true;
            timer.Dispose();queryTimer.Dispose();tip.Dispose();
            StopPhone();Disconnect();
            foreach(var f in fonts.Values)f.Dispose();
            if(frames!=null)frames.Dispose();
            if(logo!=null){logo.Dispose();logo=null;}
        }
    }
}

