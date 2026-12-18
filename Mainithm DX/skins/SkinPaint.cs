using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;

namespace Mainithm
{
    // Shared rasterizer. Pixels from the editor are produced by the same
    // code as the live skin, before any movement by the game.
    internal static class SkinPaint
    {
        static readonly Regex Fields=new Regex(@"\{(song|artist)\}",RegexOptions.CultureInvariant);
        // PNG byte arrays are immutable and shared by undo snapshots.
        // Only visible images are decoded, once per blob. A discarded book
        // can release its images without relying on a manual cache reset.
        static readonly ConditionalWeakTable<byte[],Bitmap> Pictures=new ConditionalWeakTable<byte[],Bitmap>();
        static Bitmap Decode(byte[] bytes)
        {
            using(var stream=new MemoryStream(bytes,false))
            using(var image=Image.FromStream(stream,false,true))
                return new Bitmap(image);
        }
        static Color Parse(string s)
        {
            uint raw;
            if(String.IsNullOrEmpty(s)) return Color.Transparent;
            string digits=s.TrimStart('#');
            if(!UInt32.TryParse(digits,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out raw))
                return Color.Transparent;
            if(digits.Length==6) raw|=0xff000000;
            return Color.FromArgb(unchecked((int)raw));
        }

        internal static Bitmap Render(SkinBook book,SkinPage page,string song,string artist,Bitmap cover)
        {
            var bitmap=new Bitmap(page.Width,page.Height,PixelFormat.Format32bppArgb);
            try
            {
                using(var g=Graphics.FromImage(bitmap))
                {
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.Clear(Color.Transparent);
                    string title=!String.IsNullOrEmpty(song)?song:page.Id=="chu.8" || page.Id=="chu.5" ? "未找到乐曲信息":"曲目未收录";
                    foreach(var l in page.Layers)
                    {
                        if(!l.Visible || l.W<=0 || l.H<=0 || l.X>=page.Width || l.Y>=page.Height ||
                            l.X+l.W<=0 || l.Y+l.H<=0) continue;
                        var r=new Rectangle(l.X,l.Y,l.W,l.H);
                        var color=Parse(l.Color);
                        var border=Parse(l.Border);
                        switch(l.Kind)
                        {
                            case "text":
                                string value=Fields.Replace(l.Text??"",delegate(Match m){
                                    return m.Groups[1].Value=="song"?title:artist??"";
                                });
                                string weight;
                                bool bold=!l.More.TryGetValue("bold",out weight) || weight!="0";
                                string effect;
                                bool outlined=l.More.TryGetValue("effect",out effect) && effect=="outline";
                                Text(g,value,l.Font,l.Size,color,r,l.Align,border,l.Stroke,bold,outlined);
                                break;
                            case "rect": case "ellipse":
                                using(var shape=Shape(r,l.Radius,l.Kind=="ellipse"))
                                using(var brush=new SolidBrush(color))
                                {
                                    if(color.A>0) g.FillPath(brush,shape);
                                    Outline(g,r,l.Radius,l.Kind=="ellipse",border,l.Stroke);
                                }
                                break;
                            case "gradient":
                                using(var shape=Shape(r,l.Radius,false))
                                using(var brush=new LinearGradientBrush(r,color,border,l.Align=="right"?90f:0f))
                                    g.FillPath(brush,shape);
                                break;
                            case "stripe":
                                Stripe(g,r,l.Radius,color,l.Stroke);
                                break;
                            case "line":
                                using(var pen=new Pen(color,Math.Max(1,l.Stroke)))
                                {
                                    if(r.Width>=r.Height)
                                        g.DrawLine(pen,r.Left,r.Y+r.Height*.5f,r.Right,r.Y+r.Height*.5f);
                                    else
                                        g.DrawLine(pen,r.X+r.Width*.5f,r.Top,r.X+r.Width*.5f,r.Bottom);
                                }
                                break;
                            case "icon":
                                Icon(g,l.Text,r,color,border);
                                break;
                            case "jacket":
                                if(cover==null) Placeholder(g,r,l,color,page.Id=="chu.5");
                                else Picture(g,r,l.Radius,cover);
                                Outline(g,r,l.Radius,false,border,l.Stroke);
                                break;
                            case "image":
                                byte[] bytes;
                                if(!String.IsNullOrEmpty(l.Image) && book.Images.TryGetValue(l.Image,out bytes))
                                {
                                    var image=Pictures.GetValue(bytes,Decode);
                                    lock(image) Picture(g,r,l.Radius,image);
                                }
                                Outline(g,r,l.Radius,false,border,l.Stroke);
                                break;
                        }
                    }
                }
                return bitmap;
            }
            catch {bitmap.Dispose();throw;}
        }

        static GraphicsPath Shape(RectangleF r,float radius,bool oval)
        {
            var shape=new GraphicsPath();
            float d=Math.Min(Math.Min(r.Width,r.Height),radius*2f);
            if(oval) shape.AddEllipse(r);
            else if(d<=0) shape.AddRectangle(r);
            else
            {
                shape.AddArc(r.Left,r.Top,d,d,180,90);
                shape.AddArc(r.Right-d,r.Top,d,d,270,90);
                shape.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
                shape.AddArc(r.Left,r.Bottom-d,d,d,90,90);
                shape.CloseFigure();
            }
            return shape;
        }
        static void Outline(Graphics g,Rectangle bounds,int radius,bool oval,Color color,int stroke)
        {
            if(stroke<=0 || color.A==0) return;
            if(stroke*2>=Math.Min(bounds.Width,bounds.Height))
            {
                using(var shape=Shape(bounds,radius,oval))
                using(var brush=new SolidBrush(color)) g.FillPath(brush,shape);
                return;
            }
            RectangleF r=bounds;
            r.Inflate(-stroke*.5f,-stroke*.5f);
            using(var path=Shape(r,radius-stroke*.5f,oval))
            using(var pen=new Pen(color,stroke)) g.DrawPath(pen,path);
        }
        static void Stripe(Graphics g,Rectangle r,int radius,Color color,int stroke)
        {
            var saved=g.Save();
            using(var shape=Shape(r,radius,false)) g.SetClip(shape,CombineMode.Intersect);
            int width=Math.Max(1,stroke);
            using(var stripe=new Pen(color,width))
                for(int x=r.Left-r.Height;x<r.Right;x+=Math.Max(8,width*12/5))
                    g.DrawLine(stripe,x,r.Bottom,x+r.Height,r.Top);
            g.Restore(saved);
        }

        static void Picture(Graphics g,Rectangle r,int radius,Image image)
        {
            float scale=Math.Min((float)r.Width/image.Width,(float)r.Height/image.Height);
            int w=Math.Max(1,(int)Math.Round(image.Width*scale));
            int h=Math.Max(1,(int)Math.Round(image.Height*scale));
            var dest=new Rectangle(r.X+(r.Width-w)/2,r.Y+(r.Height-h)/2,w,h);
            var saved=g.Save();
            if(radius>0)
                using(var shape=Shape(dest,radius,false)) g.SetClip(shape,CombineMode.Intersect);
            using(var attr=new ImageAttributes())
            {
                attr.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(image,dest,0,0,image.Width,image.Height,GraphicsUnit.Pixel,attr);
            }
            g.Restore(saved);
        }

        static void Placeholder(Graphics g,Rectangle r,SkinLayer l,Color color,bool ready)
        {
            using(var box=Shape(r,l.Radius,false)) g.FillPath(Brushes.White,box);
            int size=Math.Min(r.Width,r.Height);
            int w=(ready?42:54)*size/100,h=42*size/100;
            if(w<1 || h<1) return;
            Icon(g,ready?"check":"link",new Rectangle(r.X+(r.Width-w)/2,r.Y+(r.Height-h)/2-size/10,w,h),
                color,Color.FromArgb(224,50,104));
            Text(g,l.Text,l.Font,Math.Max(1,size*28/300),Color.FromArgb(32,54,90),
                new Rectangle(r.X,r.Y+r.Height/2+size*13/100,r.Width,Math.Max(1,size/5)),
                "center",Color.Transparent,0,false);
        }

        static void Text(Graphics g,string value,string family,int size,Color ink,Rectangle r,
                         string align,Color shadow,int depth,bool bold,bool outlined=false)
        {
            if(String.IsNullOrEmpty(value)) return;
            FontStyle style=bold?FontStyle.Bold:FontStyle.Regular;
            using(var format=new StringFormat{
                Alignment=align=="left"?StringAlignment.Near:align=="right"?StringAlignment.Far:StringAlignment.Center,
                LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap,
                Trimming=StringTrimming.EllipsisCharacter})
            {
                // Bound the work for long song titles or very large fonts.
                int hi=Math.Min(Math.Max(1,size),Math.Max(1,r.Height)),lo=Math.Min(hi,Math.Max(1,Math.Min(12,r.Height*2/3)));
                int px=hi;
                while(hi>lo)
                {
                    SizeF measured;
                    using(var probe=GameFonts.FontAt(family,px,style)) measured=g.MeasureString(value,probe);
                    if(measured.Width<=r.Width && measured.Height<=r.Height) lo=px;
                    else hi=px-1;
                    px=(lo+hi+1)/2;
                }
                using(var font=GameFonts.FontAt(family,lo,style))
                using(var brush=new SolidBrush(ink))
                {
                    if(shadow.A>0 && depth>0)
                    {
                        if(outlined)
                        {
                            // Fill and outline the exact same contours. Mixing
                            // hinted DrawString with a path shifts the border.
                            // Intersecting strokes in SC glyphs must use the TrueType nonzero winding rule.
                            using(var path=new GraphicsPath(FillMode.Winding))
                            using(var pen=new Pen(shadow,2*depth){LineJoin=LineJoin.Round})
                            {
                                path.AddString(value,font.FontFamily,(int)font.Style,font.Size,r,format);
                                g.DrawPath(pen,path);
                                g.FillPath(brush,path);
                            }
                            return;
                        }
                        var offset=r;offset.Offset(0,depth);
                        using(var b=new SolidBrush(shadow)) g.DrawString(value,font,b,offset,format);
                    }
                    g.DrawString(value,font,brush,r,format);
                }
            }
        }

        static void Icon(Graphics g,string type,Rectangle r,Color color,Color accent)
        {
            var saved=g.Save();
            g.TranslateTransform(r.Left,r.Top);
            if(type=="left" || type=="right")
            {
                g.ScaleTransform(r.Width/63f,r.Height/48f);
                if(type=="left"){g.TranslateTransform(63,0);g.ScaleTransform(-1,1);}
                using(var pen=new Pen(color,4))
                    for(int i=0;i<3;i++)
                    {
                        int x=2+i*22;
                        g.DrawLines(pen,new[]{new Point(x,2),new Point(x+15,24),new Point(x,46)});
                    }
            }
            else if(type=="players")
            {
                // Four linked players, sized to the narrow header strip.
                g.ScaleTransform(r.Width/154f,r.Height/68f);
                using(var pen=new Pen(color,5){StartCap=LineCap.Round,EndCap=LineCap.Round})
                using(var fill=new SolidBrush(color))
                {
                    for(int n=0;n<4;n++)
                    {
                        int x=20+n*38;
                        g.FillEllipse(fill,x-8,3,16,16);
                        g.DrawLines(pen,new[]{new Point(x-17,4),new Point(x-9,22),
                            new Point(x+9,22),new Point(x+17,4)});
                        g.FillRectangle(fill,x-9,21,18,23);
                        g.FillRectangle(fill,x-8,44,7,22);
                        g.FillRectangle(fill,x+1,44,7,22);
                    }
                }
            }
            else if(type=="speaker")
            {
                g.ScaleTransform(r.Width/98f,r.Height/76f);
                using(var fill=new SolidBrush(color))
                using(var pen=new Pen(color,8){StartCap=LineCap.Round,EndCap=LineCap.Round})
                {
                    g.FillPolygon(fill,new[]{new Point(11,26),new Point(24,26),new Point(57,6),
                        new Point(57,68),new Point(24,49),new Point(11,49)});
                    g.DrawLine(pen,21,45,29,68);
                    g.DrawArc(pen,46,20,31,35,-47,94);
                    g.DrawArc(pen,28,4,66,67,-44,88);
                    g.DrawLine(pen,4,30,4,45);
                }
            }
            else
            {
                bool done=type=="check";
                g.TranslateTransform(r.Width*.5f,r.Height*.5f);
                g.ScaleTransform(r.Width/(done?94f:120f),r.Height/94f);
                using(var pen=new Pen(color,10){StartCap=LineCap.Round,EndCap=LineCap.Round})
                {
                    if(done)
                    {
                        g.DrawEllipse(pen,-42,-42,84,84);
                        g.DrawLines(pen,new[]{new Point(-19,0),new Point(-5,14),new Point(21,-14)});
                    }
                    else
                    {
                        g.RotateTransform(-32);
                        using(var light=new Pen(accent,10))
                        using(var first=Shape(new Rectangle(-54,-21,65,42),20,false))
                        using(var second=Shape(new Rectangle(-11,-21,65,42),20,false))
                        {
                            g.DrawPath(light,first);
                            g.DrawPath(pen,second);
                        }
                    }
                }
            }
            g.Restore(saved);
        }
    }
}
