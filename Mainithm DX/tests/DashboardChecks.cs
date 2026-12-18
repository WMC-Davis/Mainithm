using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        // Off-screen rendering can paint an obscured button on top of its
        // label. Test the rectangles themselves, including the optional
        // phone controls, regardless of paint order or the current profile.
        void ValidateLayout(Control parent)
        {
            for(int i=0;i<parent.Controls.Count;i++) {
                Control a=parent.Controls[i];
                if(a==matchPanel && !directoryOpen)continue;
                if(parent==rail && a is Label &&
                    (compact || (a!=brand && rail.Height<Px(552)))) continue;
                if(!parent.ClientRectangle.Contains(a.Bounds))
                    throw new Exception(parent.Name+" clips "+a.Name+" "+a.Bounds+" in "+parent.ClientRectangle);
                for(int j=0;j<i;j++){
                    Control b=parent.Controls[j];
                    if(b==matchPanel && !directoryOpen)continue;
                    if(parent==rail && b is Label &&
                        (compact || (b!=brand && rail.Height<Px(552))))continue;
                    if(a.Bounds.IntersectsWith(b.Bounds))
                        throw new Exception(density+" DPI "+ClientSize+" "+parent.Name+" "+a.Name+" "+a.Bounds+" overlaps "+b.Name+" "+b.Bounds);
                }
                if(a is Panel) ValidateLayout(a);
            }
        }

        sealed partial class LocalSongs {
            void LoadPaintFixture(int count){
                var sample=new LocalRow[count][];
                for(int i=0;i<count;i++){
                    var track=new CatalogTrack(i+1,"Track "+i,"Mainithm"){
                        Type="STD",Bpm=120,GroupId=i+1,JacketPath="test/"+i
                    };
                    sample[i]=new[]{new LocalRow{Song=track,Values=new[]{"5","9","11","14"},State="ok"}};
                    using(var square=new Bitmap(X(72),X(72))){
                        using(var g=Graphics.FromImage(square))g.Clear(Color.FromArgb(25+i,100,150));
                        covers.Add(track.JacketPath,RoundCover(square,X(9)));
                        order.Enqueue(track.JacketPath);
                    }
                }
                ResetRows(sample);
            }
            internal void CheckRowPaint(){
                using(var b=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb)){
                    var p=window.palette;
                    Action<Rectangle> draw=delegate(Rectangle clip){
                        using(var g=Graphics.FromImage(b)){
                            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                            g.SetClip(clip);OnPaint(new PaintEventArgs(g,clip));
                        }
                    };
                    Action<int,int,Color> pixel=delegate(int x,int y,Color expected){
                        var actual=b.GetPixel(x,y);
                        if(actual.ToArgb()!=expected.ToArgb())throw new Exception(
                            "Local "+window.density+" DPI pixel "+x+","+y+" "+actual+" expected "+expected);
                    };
                    ResetRows(new LocalRow[0][]);
                    draw(new Rectangle(3,5,25,25));
                    pixel(3,5,p.Card);pixel(4,5,p.Card);pixel(3,6,p.Card);
                    LoadPaintFixture(44);
                    int h=RowHeight;
                    draw(ClientRectangle);
                    if(slots==null)throw new Exception("Expected bounded row cache");
                    foreach(int top in new[]{h/3,3*h+4,6*h,7*h+5,25*h,24*h+7,0,MaxScroll}){
                        scroll.Jump(top);PresentOffset();draw(ClientRectangle);
                        pixel(0,0,p.Card);pixel(0,Height/2,p.Card);pixel(Width-1,0,p.Card);
                        for(int k=0;k<rows.Length;k++){
                            int y=k*h-top+h/2;
                            if(y>=0 && y<Height)pixel(X(45),y,Color.FromArgb(25+k,100,150));
                        }
                    }
                    scroll.Jump(h/3);PresentOffset();draw(ClientRectangle);
                    int y0=h-offset;
                    var band=new Rectangle(0,y0,Gutter.Left,h);
                    var cover=CoverAt(y0);
                    int gap=cover.Left-X(1),left=X(1),topY=cover.Top-gap;
                    foreach(int direction in new[]{1,-1}){
                        inside=true;pointer=new Point(X(55),y0+h/2);PointAtPointer(false);
                        draw(band);
                        pixel(left,topY,p.Card);pixel(left+1,y0+h/2,p.Soft);
                        pixel(cover.Left,cover.Top,p.Soft);
                        pointer.Y+=direction*h;PointAtPointer(false);draw(band);
                        pixel(0,y0,p.Card);pixel(left+1,y0+h/2,p.Card);
                        pixel(cover.Left,cover.Top,p.Card);
                    }
                    inside=false;PointAtPointer(false);SelectRow(1,0);draw(band);
                    pixel(left,topY,p.Card);pixel(left+1,y0+h/2,p.Tint);
                    pixel(cover.Left,cover.Top,p.Tint);pixel(band.Right-left-2,y0+h/2,p.Tint);
                    pixel(band.Right-left-1,topY,p.Card);
                    var art=rows[1][0].Song.JacketPath;
                    covers[art].Dispose();covers[art]=null;draw(cover);
                    pixel(X(22),y0+h/2,p.Soft);
                    ClearCovers();ResetRows(new LocalRow[0][]);
                }
            }
            internal void PreviewSelection(){
                int i=Array.FindIndex(rows,g=>g[0].Song.GroupId==182);
                if(i<0)i=Math.Min(3,rows.Length-1);
                scroll.Jump(Math.Max(0,Math.Min(MaxScroll,(i-3)*RowHeight+RowHeight*3/8)));
                PresentOffset();SelectRow(i,0);FinishScroll();
            }
            internal void CheckBaseSong(int id){
                if(!rows.Any(group=>group.Any(r=>r.Song.Id==id && !r.Song.Special)))
                    throw new Exception("Missing regular song "+id);
                Console.WriteLine("PASS regular song search "+id);
            }
            internal void CheckShuffle(){
                if(rows.Length<2 || !window.localRandom.Enabled)throw new Exception("Random requires songs");
                for(int j=0;j<35;j++){
                    int last=pick;
                    PickRandom();
                    if(last==pick || pick<0 || pick>=rows.Length)throw new Exception("Random repeated selected song");
                }
                window.localQuery.Text="___no such song 91872632___";window.FilterLocal();
                PickRandom();
                if(window.localRandom.Enabled || rows.Length!=0 || pick!=-1)throw new Exception("Empty random");
                window.ClearLocalFilters();
                if(window.localQuery.Text!="" || rows.Length<2 || window.localOrder.SelectedIndex!=2)
                    throw new Exception("Clear filters must keep sorting");
                Console.WriteLine("PASS random song in current results, no immediate repeat, empty search, filter reset");
            }
            internal void CheckEdges(){
                int limit=MaxScroll;
                if(limit<=0)throw new Exception("Local song sample too small");
                foreach(int direction in new[]{1,-1}){
                    int edge=direction>0?limit:0;
                    scroll.Jump(edge);scroll.Shift(direction*RowHeight,limit,X(22),0,175);
                    scroll.Sample(90);PresentOffset();
                    if((offset-edge)*direction<=0 || Clamped!=edge)throw new Exception("Local edge pulse");
                    FinishScroll();
                    if(offset!=edge || scroll.Running)throw new Exception("Local edge settle");
                }
            }
        }
        // Optional local fixtures. No saved settings, game processes or LAN listener.
        internal static void CheckLocalData(string maiRoot,string chuRoot,string packs,int chuGroup)
        {
            var first=Catalog.Scan(true,maiRoot,"");
            var second=Catalog.Scan(false,chuRoot,packs);
            if(!first.Valid || !second.Valid)throw new Exception("Two installed game catalogs required");
            Console.WriteLine("MAI "+first.Summary+" / CHU "+second.Summary);
            var pairs=Catalog.Compare(first,second);
            Console.WriteLine("Shared "+pairs.Shared.Length+" / Cut "+pairs.Shared.Count(x=>x.Blocked));
            PhoneChecks.Libraries(first,second,pairs);
            using(var f=new MainWindow()){
                f.loading=true;f.role.SelectedIndex=0;f.pin.Text="";f.dark.Checked=true;
                f.local=first;f.secondary=second;f.match=pairs;
                f.CreateControl();var handle=f.Handle;
                f.ClientSize=new Size(f.Px(1096),f.Px(738));
                f.localGame.SelectedIndex=0;f.Go(4);
                string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"dashboard");
                Directory.CreateDirectory(folder);
                foreach(var c in new[]{first,second}){
                    f.localGame.SelectedIndex=c.Mai?0:1;
                    f.localQuery.Clear();f.localOrder.SelectedIndex=2;f.localDiff.SelectedIndex=3;
                    foreach(bool desc in new[]{true,false}){
                        f.descending=desc;f.FilterLocal();
                        f.songList.CheckOrder(c.AllTracks.Length,desc);
                    }
                    f.songList.CheckShuffle();
                    f.songList.CheckEdges();
                    f.localOrder.SelectedIndex=0;
                    if(c.Mai){
                        f.songList.PreviewSelection();
                        using(var preview=new Panel{Size=f.ClientSize,BackColor=f.BackColor})
                        using(var bmp=new Bitmap(f.ClientSize.Width,f.ClientSize.Height)){
                            preview.Controls.Add(f.rail);preview.Controls.Add(f.viewport);preview.CreateControl();
                            foreach(bool night in new[]{false,true}){
                                f.dark.Checked=night;f.EndThemeTransition();preview.BackColor=f.BackColor;
                                for(int k=0;k<4;k++){
                                    preview.DrawToBitmap(bmp,preview.ClientRectangle);
                                    for(int j=0;j<15;j++){Thread.Sleep(10);Application.DoEvents();}
                                }
                                bmp.Save(Path.Combine(folder,"Selected-"+(night?"Dark":"Light")+".png"));
                            }
                            f.Controls.Add(f.rail);f.Controls.Add(f.viewport);
                        }
                    }
                    // Some releases include Aragami only as a regular chart.
                    // Keep the title and jacket checks for 144 independent of
                    // the optional WORLD'S END fixture chosen on the CLI.
                    f.localQuery.Text=c.Mai?"圣诞":"Aragami";
                    if(!c.Mai && chuGroup!=144){
                        f.songList.CheckBaseSong(144);
                        f.localQuery.Text=chuGroup.ToString();
                    }
                    f.songList.CheckVariants(c.Mai?70:chuGroup);
                    using(var surface=new Panel{Size=f.ClientSize, BackColor=f.BackColor}){
                        surface.Controls.Add(f.rail);surface.Controls.Add(f.viewport);surface.CreateControl();
                        for(int i=0;i<3;i++){
                            using(var bmp=new Bitmap(f.ClientSize.Width,f.ClientSize.Height)){
                                surface.DrawToBitmap(bmp,surface.ClientRectangle);
                                for(int k=0;k<40;k++){Thread.Sleep(10);Application.DoEvents();}
                                surface.DrawToBitmap(bmp,surface.ClientRectangle);
                                bmp.Save(Path.Combine(folder,(c.Mai?"Mai":"Chu")+i+".png"));
                            }
                            f.songList.Rotate();
                        }
                        f.Controls.Add(f.rail);f.Controls.Add(f.viewport);
                    }
                }
                Console.WriteLine("PASS real libraries, difficulty order, aliases, special charts and covers");
            }
        }
        // Exercise the actual PictureBox Paint event with an inert address.
        void CheckQrControl(){
            using(var test=PhoneQr.Draw("http://192.168.1.150:39271/#0123456789abcdef0123456789abcdef")){
                try{
                    qrSource=test;qr.Visible=true;
                    using(var b=new Bitmap(qr.Width,qr.Height)){
                        qr.DrawToBitmap(b,qr.ClientRectangle);
                        int n=test.Width/8,step=Math.Min(b.Width,b.Height)/n;
                        for(int y=0;y<n;y++)for(int x=0;x<n;x++){
                            int dx=(b.Width-n*step)/2+x*step+step/2,dy=(b.Height-n*step)/2+y*step+step/2;
                            if(test.GetPixel(x*8+4,y*8+4).R!=b.GetPixel(dx,dy).R)
                                throw new Exception("Dashboard QR raster at "+density+" DPI");
                        }
                    }
                }finally{qrSource=null;qr.Visible=false;}
            }
        }
        static void CheckPrintableQr(){
            foreach(bool management in new[]{false,true}){
                string url="http://192.168.1.150:39271/"+(management?"admin":"#0123456789abcdef0123456789abcdef");
                using(var code=PhoneQr.Draw(url))
                using(var page=new Bitmap(1200,1520)){
                    page.SetResolution(300,300);
                    using(var g=Graphics.FromImage(page))DrawPrintCard(g,page.Size,code,"Mainithm",management);
                    int n=code.Width/8,step=1080/n,center=(1200-n*step)/2+step/2;
                    for(int y=0;y<n;y++)for(int x=0;x<n;x++)
                        if(page.GetPixel(center+step*x,155+center+step*y).R!=code.GetPixel(8*x+4,8*y+4).R)
                            throw new Exception("Printed QR payload mismatch");
                }
            }
        }
        // All preferences here are in memory, including the temporary verifier.
        // Invoke the actual switch Click events on the hidden form.
        void CheckDashboardAccess(){
            var press=typeof(CheckBox).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|
                System.Reflection.BindingFlags.NonPublic);
            Action<CheckBox> toggle=c=>press.Invoke(c,new object[]{EventArgs.Empty});
            if(!admin.KeepAlive || !CanManage || phone!=null)throw new Exception("Dashboard startup policy");
            admin.SetStartup(true,"192.0.2.1");
            AutoStartPhone();
            if(!waitingForAdapter || !adapterMissing || phone!=null || admin.Adapter!="192.0.2.1")
                throw new Exception("Missing adapter must preserve the saved player URL");
            admin.SetStartup(false,"");AutoStartPhone();
            if(waitingForAdapter)throw new Exception("Retry while startup disabled");
            admin.SetStartup(true,"");RefreshAdapters();
            toggle(showSongInfo);
            if(admin.DetailFlags!=1 || !detailSwitch.Checked)throw new Exception("Score only");
            toggle(showScoreInfo);
            if(admin.DetailFlags!=3 || detailSwitch.Checked)throw new Exception("Empty details still enabled");
            toggle(detailSwitch);
            if(admin.DetailFlags!=0 || !showScoreInfo.Checked || !showSongInfo.Checked)throw new Exception("Restore both details");
            toggle(keepAlive);
            if(admin.KeepAlive)throw new Exception("Cannot disable assistant on startup");
            admin.SetPassword("","test-in-memory");admin.SetEnabled(true,"test-in-memory");RefreshState();
            if(CanManage || start.Enabled || connect.Enabled || webToggle.Enabled || remove.Enabled ||
                benchMark.Enabled || benchExport.Enabled || benchFolder.Enabled || !pin.UseSystemPasswordChar || pairTransfer.Enabled || manualInvite.Enabled || password.Enabled || allowQueue.Enabled)
                throw new Exception("Locked dashboard exposes controls");
            GrantAccess();RefreshState();
            if(!CanManage || !start.Enabled || !manualInvite.Enabled || pin.UseSystemPasswordChar)
                throw new Exception("Unlock did not restore controls");
            toggle(requireCode);toggle(allowJump);toggle(allowQueue);
            if(!admin.RequireCode || admin.AllowJump || admin.AllowQueue)throw new Exception("Player access switches");
            ToggleLock();
            if(CanManage || adminView || !pin.UseSystemPasswordChar)throw new Exception("Relock");
            admin=new AdminSettings(null);RefreshState();
            Console.WriteLine("PASS desktop lock, player access, startup and detail switches");
        }
        // A hidden control cannot receive focus. Use a real off-screen window
        // as well as the hidden checks above, without touching global input.
        static void CheckDetailFocus(){
            using(var f=new MainWindow()){
                f.scanning=true; // suppress the initial filesystem scan in Shown
                f.ShowInTaskbar=false;
                f.StartPosition=FormStartPosition.Manual;
                f.Location=new Point(SystemInformation.VirtualScreen.Left-6000,SystemInformation.VirtualScreen.Top);
                f.Show();Application.DoEvents();f.timer.Stop();
                f.navDev.Focus();f.navDev.PerformClick();
                bool reachedRail=false;
                f.navLocal.Enter+=delegate{reachedRail=true;};
                foreach(int dpi in new[]{96,144}){
                    f.ApplyDpi(dpi,new Rectangle(0,0,3840,2160));
                    f.ClientSize=new Size(f.Px(dpi==96?1096:867),f.Px(550));
                    f.LayoutBoard();Application.DoEvents();
                    foreach(bool songFirst in new[]{true,false}){
                        CheckBox first=songFirst?f.showSongInfo:f.showScoreInfo;
                        CheckBox last=songFirst?f.showScoreInfo:f.showSongInfo;
                        f.viewport.AutoScrollPosition=new Point(0,f.Px(songFirst?180:126));
                        Application.DoEvents();
                        Point scroll=f.viewport.AutoScrollPosition,page=f.pageDev.Location;
                        if(!f.Visible || !f.pageDev.Visible || scroll.Y>=0)throw new Exception("Missing settings scroll fixture");
                        Action<CheckBox> space=delegate(CheckBox control){
                            if(!control.Focus() || !control.Focused)throw new Exception("Cannot focus "+control.Name);
                            SendMessage(control.Handle,0x100,new IntPtr((int)Keys.Space),null);
                            SendMessage(control.Handle,0x101,new IntPtr((int)Keys.Space),null);
                            Application.DoEvents();
                            if(reachedRail || f.current!=3 || !f.pageDev.Visible || f.viewport.AutoScrollPosition!=scroll ||
                               f.pageDev.Location!=page)throw new Exception("Detail toggle changed page, scroll position or rail focus");
                        };
                        space(first);
                        if(!first.Focused || first.Checked || !last.Checked)throw new Exception("Single detail focus");
                        space(last);
                        if(first.Visible || last.Visible || f.detailSwitch.Checked || !f.detailSwitch.Focused)
                            throw new Exception("Last detail must transfer focus to the master switch");
                        space(f.detailSwitch);
                        if(!f.detailSwitch.Focused || !first.Visible || !last.Visible || !first.Checked || !last.Checked)
                            throw new Exception("Cannot restore both details with Space");
                    }
                }
            }
            Console.WriteLine("PASS detail focus and scroll, both toggle orders and sidebar widths");
        }
        static void CheckScrollSurfaces(){
            using(var f=new MainWindow()){
                f.scanning=true;f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;
                f.Location=new Point(SystemInformation.VirtualScreen.Left-6000,SystemInformation.VirtualScreen.Top);
                f.dark.Checked=true;f.Show();Application.DoEvents();f.timer.Stop();
                f.logBox.Text=String.Join(Environment.NewLine,Enumerable.Range(1,160).Select(i=>"Line "+i));
                foreach(int dpi in new[]{96,144,192}){
                    f.ApplyDpi(dpi,new Rectangle(0,0,3840,2160));
                    f.ClientSize=new Size(f.Px(1096),f.Px(550));
                    f.Go(3);Application.DoEvents();
                    var vp=f.viewport;
                    if(vp.AutoScroll || vp.Horizontal.Maximum!=0 || vp.Vertical.Maximum<=0)
                        throw new Exception("Unexpected native or horizontal page scrollbar");
                    vp.FinishScroll();
                    SendMessage(f.detailPanel.Handle,0x20a,new IntPtr(-120<<16),null);
                    vp.FinishScroll();
                    if(SystemInformation.MouseWheelScrollLines!=0 && vp.AutoScrollPosition.Y>=0)
                        throw new Exception("Wheel did not move page");
                    vp.AutoScrollPosition=new Point(0,Int32.MaxValue);
                    if(vp.AutoScrollPosition.Y!=-vp.Vertical.Maximum || f.pageDev.Bottom!=vp.Height)
                        throw new Exception("Page scroll extent");
                    f.CheckNativePane(f.logPane);
                    f.Go(1);Application.DoEvents();
                    if(f.MotionEnabled){
                        f.dark.Checked=false;
                        if(f.transition==null || f.transition.After==null)throw new Exception("Missing theme preview");
                        f.CheckThemeFrames();
                        f.transition.Progress=.47f;
                        using(var halfway=f.ThemeSnapshot()){
                            if(halfway.Width!=f.ClientSize.Width || halfway.Height!=f.ClientSize.Height)
                                throw new Exception("Theme snapshot size");
                        }
                        f.dark.Checked=true;
                        if(f.transition==null || f.transition.After==null)throw new Exception("Theme reversal");
                        f.EndThemeTransition();
                    }
                }
                Console.WriteLine("PASS custom page wheel, grid and log scrollbars, dark snapshots at 96/144/192 DPI");
            }
        }
        void CheckNativePane(NativePane host){
            host.Sync();host.CheckClip();
            if(host.Vertical.Maximum<=0)
                throw new Exception(host.Name+" invalid extent "+host.Vertical.Maximum);
            foreach(int value in new[]{0,host.Vertical.Maximum/2,host.Vertical.Maximum,0}){
                host.MoveBar(value);Application.DoEvents();host.CheckClip();
                if(Math.Abs(host.Vertical.Position-value)>1)throw new Exception(host.Name+" drag "+value+" reached "+host.Vertical.Position);
                using(var image=new Bitmap(host.Width,host.Height)){
                    host.DrawToBitmap(image,host.ClientRectangle);
                    // A system trough next to the custom rail is a tall white stripe.
                    for(int x=host.Width-Px(38);x<host.Width;x+=2){
                        int whites=0;
                        for(int y=0;y<host.Height;y+=3)if(image.GetPixel(x,y).GetBrightness()>.83f)whites++;
                        if(whites>host.Height/6)throw new Exception(host.Name+" bright native rail at "+x);
                    }
                }
            }
        }
        internal static void CheckDashboard(bool save)
        {
            CheckDetailFocus();
            CheckScrollSurfaces();
            CheckGridMotion();
            using(var sample=new MainWindow()){
                sample.scanning=true;sample.Go(4);
                foreach(int dpi in new[]{96,120,144,192,240}){
                    sample.ApplyDpi(dpi,new Rectangle(0,0,3840,2160));
                    sample.ClientSize=new Size(sample.Px(1096),sample.Px(738));
                    sample.LayoutBoard();
                    foreach(var palette in new[]{sample.daylight,sample.midnight}){
                        sample.SetPalette(palette);sample.songList.CheckRowPaint();
                    }
                }
                Console.WriteLine("PASS local full and partial repaint, hover both ways, selection, cached wrap, jumps and jacket replacement at 5 DPIs");
            }
            CheckGestures();
            CheckChoiceFocus();
            CheckAdapters();
            using(var f=new MainWindow()){
                // No Show(), network, game launch, phone service or saved preferences.
                f.loading=true;
                f.role.SelectedIndex=0;f.mode.SelectedIndex=0;
                f.pin.Text="12345678";f.ip.Items.Clear();f.ip.Items.Add("192.168.1.150");f.ip.SelectedIndex=0;
                f.game.Text=f.extra.Text=f.script.Text=f.song.Text="";
                f.dark.Checked=false;f.logBox.Clear();
                f.loading=false;
                f.CreateControl();
                var handle=f.Handle;
                f.RefreshState();
                f.CheckDashboardAccess();
                f.SyncPhone();
                if(f.codeLabel.Text!="玩家授权码" || DisplayCode("001928",true)!="001 928" ||
                    DisplayCode("001928",false)!="••••••" || f.webCode.Text!="—")
                    throw new Exception("Player code label, leading zeros or lock mask");
                if(UiText.Prompt("版本 1.70。再试一次。 ")!="版本 1.70。再试一次" ||
                    UiText.Prompt("Access denied.")!="Access denied" || UiText.Prompt("Connecting...")!="Connecting..." ||
                    UiText.Prompt("继续？")!="继续？" || f.webHint.Text.EndsWith("。"))
                    throw new Exception("Prompt punctuation");
                Console.WriteLine("PASS player code, locked display, prompt punctuation and ellipses");
                CheckPrintableQr();
                if(f.rail.Controls.Find("fullscreen",true).Length!=0 || !f.MaximizeBox || f.FormBorderStyle!=FormBorderStyle.Sizable)
                    throw new Exception("Unexpected window controls");
                int count=0;
                foreach(int dpi in new[]{96,120,144,168,192,240,144,96}){
                    f.ApplyDpi(dpi,new Rectangle(0,0,3840,2160));
                    foreach(var size in new[]{new Size(867,488),new Size(977,551),new Size(978,552),new Size(1000,706),new Size(1096,738),new Size(1536,856)}){
                        f.ClientSize=new Size(f.Px(size.Width),f.Px(size.Height));
                        for(int page=0;page<f.boards.Length;page++){
                            f.Go(page);
                            f.LayoutBoard();
                            if(page==2)f.CheckQrControl();
                            f.ValidateLayout(f.rail);
                            f.ValidateLayout(f.boards[page]);
                            if(page==1){
                                int before=f.grid.Height;
                                f.SetDirectoryOpen(true);f.ValidateLayout(f.pageLibrary);
                                if(f.grid.Height>=before)throw new Exception("Library directory extent");
                                f.SetDirectoryOpen(false);
                                if(f.grid.Height!=before)throw new Exception("Library directory collapse");
                            }
                            count++;
                        }
                    }
                }
                Console.WriteLine("PASS dashboard: "+count+" page layouts, 100-250% DPI, compact and normal sidebar");
                if(!save)return;
                string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"dashboard");
                Directory.CreateDirectory(folder);
                f.ApplyDpi(144,new Rectangle(0,0,3840,2160));
                f.ClientSize=new Size(f.Px(1096),f.Px(738));
                foreach(bool isDark in new[]{false,true}){
                    f.dark.Checked=isDark;
                    for(int page=0;page<f.boards.Length;page++){
                        f.Go(page); f.LayoutBoard();
                        if(page==2){
                            string original=f.webCode.Text;
                            var area=Rectangle.Union(f.codeLabel.Bounds,f.webCode.Bounds);
                            area.Inflate(f.Px(10),f.Px(8));
                            using(var preview=new Bitmap(area.Width,area.Height)){
                                using(var g=Graphics.FromImage(preview))g.Clear(f.webPanel.BackColor);
                                f.webCode.Text=DisplayCode("026591",true);
                                foreach(var control in new Control[]{f.codeLabel,f.webCode}){
                                    var box=control.Bounds;box.Offset(-area.X,-area.Y);
                                    control.DrawToBitmap(preview,box);
                                }
                                f.webCode.Text=original;
                                preview.Save(Path.Combine(folder,"PlayerCode-"+(isDark?"Dark":"Light")+".png"));
                            }
                        }
                        using(var b=new Bitmap(f.ClientSize.Width,f.ClientSize.Height))
                        using(var surface=new Panel{Size=f.ClientSize, BackColor=f.BackColor}){
                            surface.Controls.Add(f.rail);surface.Controls.Add(f.viewport);
                            surface.CreateControl();surface.DrawToBitmap(b,surface.ClientRectangle);
                            f.Controls.Add(f.rail);f.Controls.Add(f.viewport);
                            b.Save(Path.Combine(folder,new[]{"Home","Library","Phone","Dev","Local"}[page]+(isDark?"-Dark":"-Light")+".png"));
                        }
                    }
                }
            }
        }
    }
}
