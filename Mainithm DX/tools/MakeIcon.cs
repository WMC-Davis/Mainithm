// Generate a Windows application icon from a single resolution-independent path.
// From mods/: compile with Framework csc /r:System.Drawing.dll tools/MakeIcon.cs
// and run the resulting console tool. No input art, installed fonts or network.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Collections.Generic;

internal static class MakeIcon
{
    static readonly int[] Sizes={16,20,24,32,40,48,64,128,256};

    static GraphicsPath Tile(float r)
    {
        var path=new GraphicsPath();
        float w=2*r;
        path.AddArc(0,0,w,w,180,90);
        path.AddArc(256-w,0,w,w,270,90);
        path.AddArc(256-w,256-w,w,w,0,90);
        path.AddArc(0,256-w,w,w,90,90);
        path.CloseFigure();
        return path;
    }

    static Bitmap Render(int n)
    {
        // Paint small variants independently so the two beats do not merge
        // when Windows selects a 16px taskbar or 20px title bar image.
        int k=n<=32?24:n<=64?12:6;
        int side=k*n;
        using(var src=new Bitmap(side,side,PixelFormat.Format32bppArgb))
        {
            using(var g=Graphics.FromImage(src))
            using(var tile=Tile(n<32?57:62))
            using(var back=new LinearGradientBrush(new Point(-1,-1),new Point(257,257),
                Color.FromArgb(99,84,244),Color.FromArgb(42,48,150)))
            using(var color=new LinearGradientBrush(new Point(-1,0),new Point(257,0),
                Color.White,Color.FromArgb(85,255,212)))
            {
                g.Clear(Color.Transparent);
                g.ScaleTransform(side/256f,side/256f);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                color.WrapMode=WrapMode.TileFlipX;
                color.InterpolationColors=new ColorBlend {
                    Colors=new[]{Color.White,Color.White,Color.FromArgb(85,255,212),Color.FromArgb(85,255,212)},
                    Positions=new[]{0f,.44f,.56f,1f}
                };
                back.InterpolationColors=new ColorBlend {
                    Colors=new[]{Color.FromArgb(99,84,244),Color.FromArgb(73,63,213),Color.FromArgb(42,48,150)},
                    Positions=new[]{0f,.55f,1f}
                };
                g.FillPath(back,tile);
                using(var line=new Pen(color,n<24?29:27)) {
                    line.StartCap=line.EndCap=LineCap.Round;
                    line.LineJoin=LineJoin.Round;
                    g.DrawLines(line,new[]{
                        new Point(32,184),new Point(55,184),new Point(80,72),
                        new Point(128,155),new Point(176,72),new Point(201,184),new Point(224,184)
                    });
                }
            }
            // Area-average coverage in premultiplied alpha to keep diagonal
            // edges free of dark or white halos on both Windows themes.
            byte[] hi=Pixels(src);
            byte[] lo=new byte[n*n*4];
            for(int y=0;y<n;y++)for(int x=0;x<n;x++)
            {
                int b=0,g=0,r=0,a=0;
                for(int j=0;j<k;j++)for(int i=0;i<k;i++)
                {
                    int offset=4*((y*k+j)*side+x*k+i);
                    int alpha=hi[offset+3];
                    a+=alpha;
                    b+=hi[offset]*alpha;g+=hi[offset+1]*alpha;r+=hi[offset+2]*alpha;
                }
                int p=4*(y*n+x);
                if(a!=0)
                {
                    lo[p]=(byte)((b+a/2)/a);lo[p+1]=(byte)((g+a/2)/a);
                    lo[p+2]=(byte)((r+a/2)/a);lo[p+3]=(byte)((a+k*k/2)/(k*k));
                }
            }
            var icon=new Bitmap(n,n,PixelFormat.Format32bppArgb);
            var bits=icon.LockBits(new Rectangle(0,0,n,n),ImageLockMode.WriteOnly,icon.PixelFormat);
            try {Marshal.Copy(lo,0,bits.Scan0,lo.Length);}
            finally {icon.UnlockBits(bits);}
            return icon;
        }
    }
    static byte[] Pixels(Bitmap image)
    {
        var b=image.LockBits(new Rectangle(0,0,image.Width,image.Height),
            ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try {
            var buffer=new byte[4*image.Width*image.Height];
            Marshal.Copy(b.Scan0,buffer,0,buffer.Length);
            return buffer;
        } finally {image.UnlockBits(b);}
    }

    static byte[] Payload(Bitmap image)
    {
        int n=image.Width;
        using(var data=new MemoryStream())
        using(var w=new BinaryWriter(data))
        {
            if(n==256) image.Save(data,ImageFormat.Png);
            else
            {
                // Classic DIB with a DWORD-padded AND mask. ICO stores the
                // sum of the color bitmap and the mask as its DIB height.
                var bytes=Pixels(image);
                w.Write(40);w.Write(n);w.Write(n*2);w.Write((ushort)1);w.Write((ushort)32);
                w.Write(0);w.Write(bytes.Length);for(int i=0;i<4;i++)w.Write(0);
                for(int y=n-1;y>=0;y--)w.Write(bytes,y*n*4,n*4);
                int stride=((n+31)/32)*4;
                var mask=new byte[n*stride];
                for(int y=0;y<n;y++)for(int x=0;x<n;x++)
                    if(bytes[(x+y*n)*4+3]==0)
                        mask[(n-1-y)*stride+x/8]|=(byte)(0x80>>(x&7));
                w.Write(mask);
            }
            w.Flush();
            return data.ToArray();
        }
    }

    public static void Main()
    {
        Directory.CreateDirectory("out");
        var frames=new List<byte[]>();
        foreach(int size in Sizes)using(var icon=Render(size))
        {
            if(size==256)icon.Save("out/AppIcon.png",ImageFormat.Png);
            frames.Add(Payload(icon));
        }
        const string file="launcher/Mainithm.ico";
        using(var f=File.Create(file))
        using(var w=new BinaryWriter(f))
        {
            w.Write((ushort)0);w.Write((ushort)1);w.Write((ushort)Sizes.Length);
            int offset=6+16*Sizes.Length;
            for(int i=0;i<Sizes.Length;i++)
            {
                int n=Sizes[i];
                w.Write((byte)(n&255));w.Write((byte)(n&255));w.Write((ushort)0);
                w.Write((ushort)1);w.Write((ushort)32);w.Write(frames[i].Length);
                w.Write(offset);offset+=frames[i].Length;
            }
            foreach(var frame in frames)w.Write(frame);
        }
        foreach(int n in Sizes)if(n<256)using(var ico=new Icon(file,n,n))
        using(var bmp=ico.ToBitmap())
        {
            if(ico.Width!=n || ico.Height!=n || bmp.GetPixel(0,0).A!=0 || bmp.GetPixel(n/2,n/2).A!=255)
                throw new InvalidDataException("Invalid frame "+n);
            Console.WriteLine("PASS {0}x{0}",n);
        }
        // GDI+ in Framework 4 treats the ICO directory's width=0 as a 0px
        // entry. Decode the embedded high-DPI PNG directly instead.
        using(var data=new MemoryStream(frames[frames.Count-1]))
        using(var bmp=new Bitmap(data)) {
            if(bmp.Width!=256 || bmp.Height!=256 || bmp.GetPixel(0,0).A!=0 || bmp.GetPixel(128,128).A!=255)
                throw new InvalidDataException("Invalid high DPI frame");
            Console.WriteLine("PASS 256x256 (PNG)");
        }
    }
}

