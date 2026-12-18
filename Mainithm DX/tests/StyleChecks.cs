using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Mainithm
{
    internal static class StyleChecks
    {
        static void Test(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
        static void Capture(Editor editor,string name){
            Application.DoEvents();
            using(var preview=new Bitmap(editor.Width,editor.Height)){
                editor.DrawToBitmap(preview,new Rectangle(0,0,preview.Width,preview.Height));
                preview.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png"),ImageFormat.Png);
            }
        }
        static byte[] Argb(Bitmap image)
        {
            var bits=image.LockBits(new Rectangle(0,0,image.Width,image.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try{
                var pixels=new byte[image.Width*image.Height*4];
                Marshal.Copy(bits.Scan0,pixels,0,pixels.Length);return pixels;
            }finally{image.UnlockBits(bits);}
        }
        internal static void CheckBuiltins()
        {
            foreach(var name in new[]{GameFonts.Maru,GameFonts.Rodin,GameFonts.Kaku})
                using(var font=GameFonts.FontAt(name,24,FontStyle.Regular))
                    Test(font.Name==name,"native font "+name);
            var book=Templates.Create();
            Test(book.Pages.All(p=>p.Layers.Where(l=>l.Kind=="text").All(l=>p.Id.StartsWith("mai.")?
                l.Font==GameFonts.Maru || l.Font==GameFonts.Rodin:l.Font==GameFonts.Kaku)),"native template faces");
            using(var m=new Bridge(true,"_Stock"))
            using(var c=new Bridge(false,"_Stock"))
            {
                m.PublishMai(MaiAtlas.Create(null));
                var art=new CabinetArt(c,Console.WriteLine);
                var buf=new byte[Bridge.MaiBytes];
                for(int i=0;i<Bridge.MaiSlots;i++){
                    int x,y,s;
                    if(!m.ReadMai(m.MaiRevision,i,buf,out x,out y,out s) || x!=0 || y!=0 || s!=100)
                        throw new Exception("invalid anchor for slot "+i);
                    using(var img=SkinPaint.Render(book,book.Find("mai."+i),"","",null)){
                        img.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"mai"+i+".png"),ImageFormat.Png);
                        byte[] expected=Argb(img);
                        for(int row=0;row<img.Height;row++)
                            for(int u=0;u<img.Width;u++){
                                int a=(row*img.Width+u)*4,b=((img.Height-1-row)*img.Width+u)*4;
                                if(expected[a]!=buf[b+2] || expected[a+1]!=buf[b+1] ||
                                   expected[a+2]!=buf[b] || expected[a+3]!=buf[b+3])throw new Exception("Mai texture mismatch "+i);
                            }
                    }
                }
                for(int i=1;i<=15;i++){
                    int music=i==14?464:2399; c[Bridge.Mode]=i==14?6:i;c[Bridge.SongId]=music;c[Bridge.ViewTick]=1;
                    art.Refresh(1);
                    using(var img=SkinPaint.Render(book,book.Find("chu."+i),Song.FromChu(music).Title,"",null)){
                        var bytes=new byte[img.Width*img.Height*4];
                        Marshal.Copy(IntPtr.Add(c.TestPointer,256),bytes,0,bytes.Length);
                        if(c[Bridge.Width]!=img.Width || c[Bridge.Height]!=img.Height || !Argb(img).SequenceEqual(bytes))
                            throw new Exception("CHU texture mismatch "+i);
                    }
                }
                Test(true,"all 24 stock textures match editor pixels and native transforms");
            }
        }
        static void CheckDpi(Editor editor)
        {
            var change=typeof(Editor).GetMethod("ApplyDpi",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
            foreach(int dpi in new[]{120,144,192,96})
            {
                change.Invoke(editor,new object[]{dpi,new Rectangle(0,0,3840,2160)});
                editor.ClientSize=new Size(1350*dpi/96,880*dpi/96);
                editor.PerformLayout();Application.DoEvents();
                var views=editor.Controls.OfType<Panel>().SelectMany(c=>c.Controls.OfType<ArtCanvas>()).ToArray();
                Test(views.Length==2 && views.All(c=>c.Visible && c.Width>420*dpi/96 && c.Height>130*dpi/96)
                    && editor.Font.Size>=12*dpi/96,"editor layout "+dpi+" DPI");
                if(dpi==192)Capture(editor,"Studio200");
            }
        }
        public static void Run()
        {
            CheckBuiltins();
            var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".zip");
            try{
                using(var e=new Editor()){
                    e.ShowInTaskbar=false;e.Opacity=0;e.ClientSize=new Size(1350,880);
                    e.Show();e.PerformLayout();Application.DoEvents();
                    Test(e.book.Pages.Count==24 && e.Text.Contains(BuildVersion.Number),"paired editor version and 24 editable screens");
                    e.SwitchPage(0);CheckDpi(e);
                    Capture(e,"Studio");
                    e.SwitchPage(14);Capture(e,"StudioMai");
                    e.Add("text");Test(e.Page.Layers.Last().Font==GameFonts.Maru,"new Mai text face");e.ResetPage();
                    e.SwitchPage(0);e.Add("text");Test(e.Page.Layers.Last().Font==GameFonts.Kaku,"new CHU text face");e.ResetPage();
                    e.ClientSize=new Size(1040,640);
                    foreach(var p in e.book.Pages.ToArray()){
                        e.SwitchPage(e.book.Pages.IndexOf(p));
                        Test(e.Page.Id==p.Id && !p.Custom && e.Controls.OfType<Panel>().SelectMany(c=>c.Controls.OfType<ArtCanvas>()).Count(c=>c.Visible)==2,"two artboards "+p.Id);
                    }
                    e.SwitchPage(13);e.Add("rect");int n=e.Page.Layers.Count;e.Duplicate();e.Reorder(-1);e.Undo();e.Undo();
                    Test(e.Page.Layers.Count==n,"editor undo move and duplicate");
                    e.Redo();Test(e.Page.Layers.Count==n+1,"editor redo");
                    e.ResetPage();Test(!e.Page.Custom,"page reset");
                    e.Add("rect");var l=e.Page.Layers.Last();
                    l.X=0;l.Y=0;l.W=350;l.H=100;l.Color="#FFAB2134";l.Radius=0;
                    e.Page.X=590;e.Page.Y=585;e.Page.Scale=85;
                    e.SwitchPage(8);e.Add("rect");var r=e.Page.Layers.Last();r.X=0;r.Y=0;r.W=100;r.H=100;
                    r.Radius=0;r.Color="#FF512364";e.Page.X-=123;e.Page.Y+=40;e.Page.Scale=73;
                    SkinIO.Save(path,e.book);e.OpenBook(path);
                    Test(e.book.Pages.Count(p=>p.Custom)==2,"ZIP preserves exactly two overrides");
                    Test(e.book.Find("mai.0").Scale==85,"editor reloads edited placement");
                    e.SetBackdrop(new Bitmap(640,360));e.SetBackdrop(null);
                    using(var m=new Bridge(true,"_Style")){
                        m.PublishMai(MaiAtlas.Create(e.book));
                        int rev=m.MaiRevision,x,y,s;byte[] buf=new byte[Bridge.MaiBytes];
                        Test(m.ReadMai(rev,0,buf,out x,out y,out s) && x==374 && y==5 && s==85,"Unity position and scale");
                        int q=350*330*4+60;
                        Test(buf[q]==0xab && buf[q+1]==0x21 && buf[q+2]==0x34 && buf[q+3]==255,"Unity bottom-up RGBA");
                        Test(m.ReadMai(rev,2,buf,out x,out y,out s) && x==0 && y==0 && s==100,"unmodified page uses built-in artwork");
                        m.PublishMai(MaiAtlas.Create(null));
                        Test(!m.ReadMai(rev,0,buf,out x,out y,out s) && m.ReadMai(m.MaiRevision,0,buf,out x,out y,out s) &&
                             x==0 && y==0 && s==100 && buf[q]!=0xab,"restore built-ins live");
                        m.PublishMai(null);Test(!m.ReadMai(rev,0,buf,out x,out y,out s),"clearing atlas invalidates Mai pixels");
                    }
                    using(var b=new Bridge(false,"_Style")){
                        var art=new CabinetArt(b,Console.WriteLine);
                        b[Bridge.Mode]=9;b[Bridge.SongId]=2399;b[Bridge.ViewTick]=1;
                        art.ApplySkin(e.book);art.Refresh(1);
                        Test(b[Bridge.ArtX]==-123 && b[Bridge.ArtY]==40 && b[Bridge.ArtScale]==73,"CHU overlay transform");
                        int pixel=Marshal.ReadInt32(b.TestPointer,256+4*(b[Bridge.Width]*40+40));
                        Test(pixel==unchecked((int)0xff512364),"CHU launcher custom layer");
                        art.ApplySkin(null);art.Refresh(2);
                        Test(b[Bridge.ArtX]==0 && b[Bridge.ArtScale]==100 && pixel!=Marshal.ReadInt32(b.TestPointer,256+4*(b[Bridge.Width]*40+40)),"CHU restore without reconnecting");
                    }
                    Application.DoEvents();
                    Test(!e.Text.EndsWith("*"),"loaded document unmodified");
                    e.Close();
                    Console.WriteLine("PASS editor closed");
                }
            }finally{if(File.Exists(path))File.Delete(path);}
        }
    }
}
