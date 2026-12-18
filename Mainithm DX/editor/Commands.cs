using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class Editor
    {
        sealed class State
        {
            public int Index,Sel;
            public SkinBook Book;
        }
        readonly List<State> previous=new List<State>(),next=new List<State>();
        string lastGroup;
        int lastEdit;
        State Snapshot(){return new State{Book=book.Copy(),Index=index,Sel=sel};}
        void Remember(string group)
        {
            string id=group==null?null:Page.Id+":"+sel+":"+group;
            int now=Environment.TickCount;
            if(id==null || id!=lastGroup || (uint)(now-lastEdit)>650){
                previous.Add(Snapshot());
                if(previous.Count>40) previous.RemoveAt(0);
            }
            next.Clear();lastGroup=id;lastEdit=now;
        }
        void Travel(List<State> from,List<State> to){
            if(from.Count==0)return;
            var state=from[from.Count-1];from.RemoveAt(from.Count-1);to.Add(Snapshot());
            book=state.Book;dirty=true;lastGroup=null;filter=0;SwitchPage(state.Index,state.Sel);
        }
        internal void Undo(){Travel(previous,next);}
        internal void Redo(){Travel(next,previous);}
        void Changed(){Page.Custom=true;dirty=true;pages.Invalidate();PaintCurrent();}
        void PaintCurrent()
        {
            var page=Page;
            bool mai=page.Id.StartsWith("mai.");
            var img=SkinPaint.Render(book,page,mai?"":sample,mai?"":artist,mai?null:cover);
            var old=art;art=img;
            detail.SetContent(page,img,sel);scene.SetContent(page,img,sel);
            Bitmap bg;backdrops.TryGetValue(SceneKey,out bg);scene.Backdrop=bg;
            if(old!=null)old.Dispose();
            undo.Enabled=previous.Count!=0;redo.Enabled=next.Count!=0;
            context.Text=Path.GetFileName(file==""?"未命名元素包":file)+(dirty?"  *":"");
            Text="Mainithm 元素编辑器   v"+BuildVersion.Number+"    "+context.Text;
            status.Text=page.Name+"   /   "+page.Width+" × "+page.Height+"    /    "+(page.Custom?"自定义":"内置")+"    "+
                (page.Id=="chu.5" || page.Id=="chu.8"?"底条仅用于备用按键，原生键位固定":mai?"舞萌卡片相对原生中心定位":"拖动下方预览调整游戏内位置");
            location.Text=page.ScreenW+" × "+page.ScreenH+"     X  "+page.X+"     Y  "+page.Y+"     "+page.Scale+"%";
        }
        void Filter(int n)
        {
            filter=n;
            int i=index;
            if(!InFilter(i))i=book.Pages.FindIndex(p=>p.Id.StartsWith(n==2?"mai.":"chu."));
            SwitchPage(i);
        }
        bool InFilter(int i){return filter==0 || book.Pages[i].Id.StartsWith(filter==2?"mai.":"chu.");}
        internal void SwitchPage(int i,int chosen=-2)
        {
            if(i<0 || i>=book.Pages.Count)return;
            syncing=true;
            index=i;
            int first=Page.Layers.FindLastIndex(l=>l.Kind=="text" && (l.Id=="title" || l.Id=="song"));
            sel=chosen==-2 ? first>=0?first:Page.Layers.Count-1 : Math.Min(chosen,Page.Layers.Count-1);
            pages.BeginUpdate();pages.Items.Clear();
            for(int j=0;j<book.Pages.Count;j++)if(InFilter(j))pages.Items.Add(j);
            pages.SelectedItem=i;pages.EndUpdate();
            syncing=false;LayerList();PaintCurrent();
        }
        void LayerList()
        {
            syncing=true;layers.BeginUpdate();layers.Items.Clear();
            for(int i=Page.Layers.Count-1;i>=0;i--)layers.Items.Add(i);
            layers.EndUpdate();syncing=false;SelectLayer(sel);
        }
        internal void SelectLayer(int n){
            syncing=true;sel=n;detail.Selected=scene.Selected=n;
            if(n<0)layers.ClearSelected();else layers.SelectedItem=n;
            syncing=false;ReadProperties();
        }
        string ImageFile(){
            using(var d=new OpenFileDialog{Title="选择本地图片",Filter="图片|*.png;*.jpg;*.jpeg;*.bmp"}){
                return d.ShowDialog(this)==DialogResult.OK?d.FileName:null;
            }
        }
        internal void Add(string kind)
        {
            if(Page.Layers.Count>=128)throw new InvalidOperationException("每页最多 128 个图层");
            bool mai=Page.Id.StartsWith("mai.");
            if(mai && kind=="jacket")throw new InvalidOperationException("舞萌卡片只支持静态图片，动态曲绘仅用于中二");
            string path=kind=="image"?ImageFile():null;
            if(kind=="image" && path==null)return;
            var l=new SkinLayer{Id="custom."+Guid.NewGuid().ToString("N"),Kind=kind,Font=GameFonts.DefaultFor(Page.Id),
                Name=names[Array.IndexOf(kinds,kind)],Color="#FF159C98",Size=mai?26:34,
                W=Math.Min(Page.Width-12,kind=="text"?300:170),H=Math.Min(Page.Height-12,kind=="text"?60:90)};
            if(kind=="text"){l.Text="新文字";l.Color="#FF172D50";l.More["bold"]="0";}
            if(kind=="icon"){l.Text="check";l.W=l.H;}
            if(kind=="jacket" || kind=="image")l.W=l.H=Math.Min(Page.Height-12,mai?100:180);
            if(kind=="rect")l.Radius=12;
            if(kind=="gradient")l.Border="#FF20365A";
            if(kind=="line" || kind=="stripe")l.Stroke=3;
            l.X=(Page.Width-l.W)/2;l.Y=(Page.Height-l.H)/2;
            if(path!=null)l.Image=SkinIO.AddImage(book,path);
            Remember(null);Page.Layers.Add(l);sel=Page.Layers.Count-1;LayerList();Changed();
        }
        void ReplaceImage()
        {
            if(Layer==null || Layer.Locked)return;
            string path=ImageFile();if(path==null)return;
            var key=SkinIO.AddImage(book,path);
            Change(null,l=>{l.Kind="image";l.Image=key;}); ReadProperties();
        }
        void Toggle(bool locked){
            if(Layer==null)return;
            Remember(null);
            if(locked)Layer.Locked=!Layer.Locked;else Layer.Visible=!Layer.Visible;
            ReadProperties();layers.Invalidate();Changed();
        }
        void Delete(){
            if(Layer==null || Layer.Locked)return;
            Remember(null);Page.Layers.RemoveAt(sel);sel=Math.Min(Page.Layers.Count-1,sel);
            LayerList();Changed();
        }
        internal void Duplicate(){
            if(Layer==null || Page.Layers.Count>=128)return;
            Remember(null);
            var n=Layer.Copy();n.Id="copy."+Guid.NewGuid().ToString("N");n.Name=n.Name.Length>120?"副本":n.Name+" 副本";
            n.X=Math.Min(4096,n.X+8);n.Y=Math.Min(4096,n.Y+8);n.Locked=false;n.Visible=true;
            Page.Layers.Insert(++sel,n);LayerList();Changed();
        }
        internal void Reorder(int d){
            if(Layer==null || Layer.Locked || sel+d<0 || sel+d>=Page.Layers.Count)return;
            Remember(null);
            var current=Layer;Page.Layers.RemoveAt(sel);sel+=d;Page.Layers.Insert(sel,current);
            LayerList();Changed();
        }
        internal void ResetPage(){
            if(!Page.Custom)return;
            Remember(null);book.Pages[index]=originals.Find(Page.Id).Copy();dirty=true;SwitchPage(index);
        }
        bool MayClose(){
            if(!dirty)return true;
            var ans=MessageBox.Show(this,"当前修改还没有导出。要先保存元素包吗？","Mainithm 元素编辑器",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
            if(ans==DialogResult.Yes){Try(Export);return !dirty;}
            return ans==DialogResult.No;
        }
        void NewBook(){if(MayClose())ReplaceBook(Templates.Create(),"");}
        void ReplaceBook(SkinBook b,string path){
            book=b;file=path;dirty=false;lastGroup=null;filter=0;previous.Clear();next.Clear();
            int first=b.Pages.FindIndex(p=>p.Custom);SwitchPage(first<0?8:first);
        }
        internal void OpenBook(string path){Try(delegate{ReplaceBook(SkinIO.Load(path),path);});}
        void OpenDialog(){
            if(!MayClose())return;
            using(var d=new OpenFileDialog{Title="打开 Mainithm 元素包",Filter="Mainithm 元素包|*.zip"})
                if(d.ShowDialog(this)==DialogResult.OK)OpenBook(d.FileName);
        }
        void Export(){
            using(var d=new SaveFileDialog{Title="导出可编辑元素包",Filter="Mainithm 元素包|*.zip",DefaultExt="zip",
                FileName=file==""?"Mainithm-Style-"+BuildVersion.Number+".zip":Path.GetFileName(file)}){
                if(d.ShowDialog(this)!=DialogResult.OK)return;
                SkinIO.Save(d.FileName,book);file=d.FileName;dirty=false;lastGroup=null;
                PaintCurrent();status.Text="已导出 "+book.Pages.Count(p=>p.Custom)+" 个自定义页面。可在启动器中导入";
            }
        }
        static Bitmap Picture(string path){
            using(var src=Image.FromFile(path)){
                if(src.Width*(long)src.Height>26000000)throw new IOException("请选择 2600 万像素以内的图片");
                return new Bitmap(src);
            }
        }
        void SampleCover(){
            string path=ImageFile();if(path==null)return;
            var img=Picture(path);
            if(cover!=null)cover.Dispose();cover=img;PaintCurrent();
        }
        void SampleText(){
            using(var f=new Form{Text="中二预览样本",FormBorderStyle=FormBorderStyle.FixedDialog,Font=Font,AutoScaleMode=AutoScaleMode.None,
                ClientSize=new Size(Px(390),Px(150)),BackColor=Paper,StartPosition=FormStartPosition.CenterParent,MaximizeBox=false,MinimizeBox=false}){
                var title=new TextBox{Text=sample};var maker=new TextBox{Text=artist};
                Lab(f,"曲名",14,16,50,26,Light);Input(f,title,70,16,300);
                Lab(f,"曲师",14,54,50,26,Light);Input(f,maker,70,54,300);
                f.AcceptButton=Btn(f,"应用",270,102,100,delegate{f.DialogResult=DialogResult.OK;},true);
                if(f.ShowDialog(this)==DialogResult.OK){sample=title.Text;artist=maker.Text;PaintCurrent();}
            }
        }
        void Backdrop(bool paste){
            if(paste){
                using(var img=Clipboard.GetImage()){
                    if(img==null)throw new InvalidOperationException("请先将截图复制到剪贴板");
                    SetBackdrop(new Bitmap(img));
                }
            }else{
                string path=ImageFile();if(path!=null)SetBackdrop(Picture(path));
            }
        }
        internal void SetBackdrop(Bitmap img){
            Bitmap old;backdrops.TryGetValue(SceneKey,out old);
            if(img==null)backdrops.Remove(SceneKey);else backdrops[SceneKey]=img;
            scene.Backdrop=img;if(old!=null && old!=img)old.Dispose();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keys){
            var c=ActiveControl;
            if(keys==(Keys.Control|Keys.S)){Try(Export);return true;}
            if(keys==(Keys.Control|Keys.O)){Try(OpenDialog);return true;}
            if(keys==(Keys.Control|Keys.Z)){Undo();return true;}
            if(keys==(Keys.Control|Keys.Y) || keys==(Keys.Control|Keys.Shift|Keys.Z)){Redo();return true;}
            if(c is TextBoxBase || c is NumericUpDown || c is ComboBox)return base.ProcessCmdKey(ref msg,keys);
            if(keys==(Keys.Control|Keys.D)){Duplicate();return true;}
            if(keys==Keys.Delete){Delete();return true;}
            int step=(keys&Keys.Shift)!=0?10:1;
            Keys key=keys&Keys.KeyCode;
            if((c==detail || c==scene) && (key==Keys.Left || key==Keys.Right || key==Keys.Up || key==Keys.Down)){
                int dx=key==Keys.Left?-step:key==Keys.Right?step:0;
                int dy=key==Keys.Up?-step:key==Keys.Down?step:0;
                if(c==scene){
                    Remember("move");Page.X=Math.Max(0,Math.Min(Page.ScreenW,Page.X+dx));
                    Page.Y=Math.Max(0,Math.Min(Page.ScreenH,Page.Y+dy));Changed();
                }else Change("move",l=>{l.X=Math.Max(-4096,Math.Min(4096,l.X+dx));l.Y=Math.Max(-4096,Math.Min(4096,l.Y+dy));});
                ReadProperties();return true;
            }
            return base.ProcessCmdKey(ref msg,keys);
        }
    }
}
