using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Mainithm
{
    internal static class Studio
    {
        [STAThread] static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException+=delegate(object sender,System.Threading.ThreadExceptionEventArgs e){
                MessageBox.Show(UiText.Prompt(e.Exception.Message),"Mainithm 元素编辑器",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            };
            using(var f=new Editor()){
                if(args.Length==1) f.OpenBook(args[0]);
                Application.Run(f);
            }
        }
    }
    internal sealed partial class Editor : Form
    {
        static readonly Color Dark=Color.FromArgb(19,23,31),Paper=Color.FromArgb(33,39,51),
            Tile=Color.FromArgb(48,57,73),Light=Color.FromArgb(231,237,246),
            Muted=Color.FromArgb(168,184,204),Accent=Color.FromArgb(77,222,206);
        readonly ArtCanvas detail=new ArtCanvas(), scene=new ArtCanvas{Scene=true};
        readonly Panel top=new Panel(),bottom=new Panel(),left=new Panel(),right=new Panel(),
            middle=new Panel(),toolbar=new Panel(),tools=new Panel(),sceneBar=new Panel(),listBar=new Panel();
        readonly ListBox pages=new ListBox(),layers=new ListBox();
        readonly Label context=new Label(),status=new Label(),location=new Label();
        readonly Button undo=new Button(),redo=new Button();
        readonly Dictionary<string,Bitmap> backdrops=new Dictionary<string,Bitmap>();
        readonly SkinBook originals=Templates.Create();
        readonly string[] kinds={"text","rect","ellipse","line","image","jacket","stripe","gradient","icon"};
        readonly string[] names={"文字","矩形","椭圆","线条","图片","曲绘","条纹","渐变","图标"};
        internal SkinBook book=Templates.Create();
        internal int index=8,sel=-1;
        bool syncing,dirty;
        int focusMode,filter;
        string file="";
        internal SkinPage Page {get{return book.Pages[index];}}
        SkinLayer Layer {get{return sel<0 || sel>=Page.Layers.Count?null:Page.Layers[sel];}}
        string SceneKey {get{return Page.Id.StartsWith("mai.")?"mai":new[]{"chu.1","chu.2","chu.3","chu.4","chu.5","chu.6","chu.7"}.Contains(Page.Id)?"menu":"music";}}
        Bitmap art,cover;
        string sample="Swift Swing",artist="Laur";
        internal Editor()
        {
            AutoScaleMode=AutoScaleMode.None;
            BackColor=Dark; ForeColor=Light;
            StartPosition=FormStartPosition.CenterScreen;
            var desk=Screen.PrimaryScreen.WorkingArea;
            ApplyDpi(SystemDpi(),desk);
            ClientSize=new Size(Math.Min(Px(1500),desk.Width-Px(44)),Math.Min(Px(940),desk.Height-Px(68)));
            KeyPreview=true;
            foreach(var p in new[]{top,bottom,left,right,middle}) {p.BackColor=Paper;Controls.Add(p);}
            middle.BackColor=Dark;
            foreach(var c in new Control[]{toolbar,tools,sceneBar,detail,scene})middle.Controls.Add(c);
            foreach(var p in new[]{toolbar,tools,sceneBar,listBar})p.BackColor=Paper;
            wordmark=Lab(top,"Mainithm",18,2,135,44,Accent);
            wordmark.Font=logo;
            Lab(top,"元素编辑器   /   v"+BuildVersion.Number,158,3,190,43,Light);
            Put(top,context,356,3,230,43);
            context.ForeColor=Muted;context.TextAlign=ContentAlignment.MiddleLeft;context.AutoEllipsis=true;
            SetButton(top,undo,"撤销",0,9,56,30,Undo);
            SetButton(top,redo,"重做",0,9,56,30,Redo);
            Btn(top,"新建",0,9,56,NewBook).Name="new";
            Btn(top,"打开包",0,9,78,OpenDialog).Name="load";
            Btn(top,"导出 ZIP",0,9,104,Export,true).Name="export";
            Btn(left,"全部",10,9,59,delegate{Filter(0);});
            Btn(left,"中二",74,9,64,delegate{Filter(1);});
            Btn(left,"舞萌",143,9,64,delegate{Filter(2);});
            MakeList(pages,true);MakeList(layers,false);left.Controls.Add(listBar);
            Lab(listBar,"图层",10,0,48,36,Light).Font=bold;
            Btn(listBar,"上移",60,4,46,delegate{Reorder(1);});
            Btn(listBar,"下移",110,4,46,delegate{Reorder(-1);});
            Btn(listBar,"复制",160,4,48,Duplicate);
            Btn(left,"可见",10,0,61,delegate{Toggle(false);}).Name="vis";
            Btn(left,"锁定",76,0,61,delegate{Toggle(true);}).Name="lock";
            Btn(left,"删除",142,0,65,Delete).Name="remove";
            pages.SelectedIndexChanged+=delegate{if(!syncing && pages.SelectedItem!=null) SwitchPage((int)pages.SelectedItem);};
            layers.SelectedIndexChanged+=delegate{if(!syncing && layers.SelectedItem!=null) SelectLayer((int)layers.SelectedItem);};
            Lab(toolbar,"元素画板",12,0,85,38,Light).Font=bold;
            Lab(toolbar,"滚轮缩放    中键平移",98,0,167,38,Muted);
            Btn(toolbar,"−",0,4,32,delegate{detail.ZoomBy(.8f);}).Name="minus";
            Btn(toolbar,"+",0,4,32,delegate{detail.ZoomBy(1.25f);}).Name="plus";
            Btn(toolbar,"1:1",0,4,45,detail.ActualPixels).Name="actual";
            Btn(toolbar,"适应",0,4,51,detail.Fit).Name="fit";
            Btn(toolbar,"放大",0,4,55,delegate{ViewMode(1);}).Name="full";
            int x=8;
            for(int j=0;j<5;j++) {
                string kind=kinds[j];
                Btn(tools,"+ "+names[j],x,4,61,delegate{Add(kind);});
                x+=65;
            }
            var extra=new ContextMenuStrip();
            for(int j=5;j<names.Length;j++){
                string kind=kinds[j];
                extra.Items.Add(names[j],null,delegate{Add(kind);});
            }
            var more=Btn(tools,"更多",x,4,56,delegate{});more.Click+=delegate{extra.Show(more,0,more.Height);};
            var snap=new CheckBox{Text="吸附",Checked=true,ForeColor=Accent};
            Put(tools,snap,x+66,4,63,30);snap.CheckedChanged+=delegate{detail.Snap=scene.Snap=snap.Checked;};
            Lab(sceneBar,"游戏预览",12,0,75,38,Light).Font=bold;
            Btn(sceneBar,"载入截图",86,4,78,delegate{Backdrop(false);});
            Btn(sceneBar,"粘贴截图",169,4,78,delegate{Backdrop(true);});
            Btn(sceneBar,"示意图",252,4,68,delegate{SetBackdrop(null);});
            Btn(sceneBar,"1:1",0,4,45,scene.ActualPixels).Name="actual";
            Btn(sceneBar,"适应",0,4,51,scene.Fit).Name="fit";
            Btn(sceneBar,"放大",0,4,55,delegate{ViewMode(2);}).Name="full";
            detail.SelectionChanged+=SelectLayer;
            foreach(var canvas in new[]{detail,scene}){
                canvas.EditStarted+=delegate{Remember(null);};
                canvas.Edited+=delegate{Changed();ReadProperties();};
            }
            Put(bottom,status,14,0,660,30);status.TextAlign=ContentAlignment.MiddleLeft;status.ForeColor=Muted;
            Put(bottom,location,0,0,345,30);location.TextAlign=ContentAlignment.MiddleRight;location.ForeColor=Accent;
            BuildInspector();built=true;
            Resize+=delegate{LayoutAll();}; LayoutAll();
            FormClosing+=delegate(object o,FormClosingEventArgs e){if(!MayClose())e.Cancel=true;};
            FormClosed+=delegate{
                foreach(var img in backdrops.Values)img.Dispose();
                if(art!=null)art.Dispose();if(cover!=null)cover.Dispose();bold.Dispose();body.Dispose();logo.Dispose();extra.Dispose();
            };
            SwitchPage(index);
        }
        void ViewMode(int n){focusMode=focusMode==n?0:n;LayoutAll();}
        void LayoutAll()
        {
            int w=ClientSize.Width,h=ClientSize.Height;
            top.SetBounds(0,0,w,Px(48));bottom.SetBounds(0,h-Px(30),w,Px(30));
            int pos=top.Width-Px(14);
            foreach(var b in new Control[]{top.Controls["export"],top.Controls["load"],top.Controls["new"],redo,undo}){
                pos-=b.Width;b.Left=pos;pos-=Px(6);
            }
            context.Width=Math.Max(Px(10),pos-Px(362));
            status.Width=w-Px(385);location.Left=w-Px(361);
            left.SetBounds(0,Px(50),Px(218),h-Px(82));right.SetBounds(w-Px(290),Px(50),Px(290),h-Px(82));
            middle.SetBounds(Px(220),Px(50),w-Px(512),h-Px(82));
            int listH=(left.Height-Px(136))/2;
            pages.SetBounds(Px(5),Px(46),Px(209),listH);listBar.SetBounds(0,Px(47)+listH,Px(218),Px(38));
            layers.SetBounds(Px(5),listBar.Bottom+Px(3),Px(209),left.Height-listBar.Bottom-Px(49));
            foreach(var n in new[]{"vis","lock","remove"})left.Controls[n].Top=left.Height-Px(39);
            int mw=middle.Width,mh=middle.Height;
            toolbar.Visible=detail.Visible=tools.Visible=focusMode!=2;
            sceneBar.Visible=scene.Visible=focusMode!=1;
            int divider=focusMode==2?0:focusMode==1?mh:(mh+Px(38))/2;
            toolbar.SetBounds(0,0,mw,Px(38));tools.SetBounds(0,Px(39),mw,Px(38));
            detail.SetBounds(0,Px(78),mw,Math.Max(0,divider-Px(80)));
            sceneBar.SetBounds(0,divider,mw,Px(38));scene.SetBounds(0,divider+Px(39),mw,Math.Max(0,mh-divider-Px(39)));
            foreach(var bar in new[]{sceneBar,toolbar}){
                bar.Controls["actual"].Left=mw-Px(169);
                bar.Controls["fit"].Left=mw-Px(119);bar.Controls["full"].Left=mw-Px(62);
                bar.Controls["full"].Text=focusMode==0?"放大":"双视图";
            }
            toolbar.Controls["minus"].Left=mw-Px(244);toolbar.Controls["plus"].Left=mw-Px(207);
        }
        Label Lab(Control p,string label,int x,int y,int w,int h,Color color){
            var l=new Label{Text=label,ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false};
            Put(p,l,x,y,w,h);return l;
        }
        Button Btn(Control p,string name,int x,int y,int width,Action click,bool hot=false){
            var b=new Button();SetButton(p,b,name,x,y,width,30,click,hot);return b;
        }
        void SetButton(Control p,Button b,string name,int x,int y,int w,int h,Action click,bool hot=false){
            b.Text=name;b.Cursor=Cursors.Hand;b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;
            b.ForeColor=hot?Dark:Light;b.BackColor=hot?Accent:Tile;b.TabStop=false;
            b.Click+=delegate{Try(click);};Put(p,b,x,y,w,h);
        }
        void Try(Action a){try{a();}catch(Exception e){MessageBox.Show(this,UiText.Prompt(e.Message),"Mainithm",MessageBoxButtons.OK,MessageBoxIcon.Warning);}}
        void MakeList(ListBox box,bool isPages)
        {
            box.DrawMode=DrawMode.OwnerDrawFixed;box.ItemHeight=Px(30);box.IntegralHeight=false;
            box.BorderStyle=BorderStyle.None;box.ForeColor=Light;box.BackColor=Paper;
            box.DrawItem+=delegate(object sender,DrawItemEventArgs e){
                if(e.Index<0 || e.Index>=box.Items.Count)return;
                int i=(int)box.Items[e.Index];
                bool chosen=(e.State&DrawItemState.Selected)!=0;
                using(var b=new SolidBrush(chosen?Color.FromArgb(22,77,80):Paper))e.Graphics.FillRectangle(b,e.Bounds);
                if(chosen)using(var b=new SolidBrush(Accent))e.Graphics.FillRectangle(b,0,e.Bounds.Top,Px(3),e.Bounds.Height);
                string s;bool dim=false;
                if(isPages){var p=book.Pages[i];s=(p.Custom?"●  ":"    ")+p.Name;}
                else {
                    if(i>=Page.Layers.Count)return;
                    var l=Page.Layers[i];dim=!l.Visible;
                    s=(l.Locked?"锁  ":!l.Visible?"隐  ":"    ")+l.Name;
                }
                var r=new Rectangle(Px(7),e.Bounds.Top,box.ClientSize.Width-Px(10),e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics,s,Font,r,chosen?Accent:dim?Muted:Light,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
            };
            left.Controls.Add(box);
        }
    }
}
