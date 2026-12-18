using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.IO;

namespace Mainithm
{
    internal static class Draw
    {
        [DllImport("d3d9.dll")] static extern IntPtr Direct3DCreate9(uint version);
        [DllImport("TestChu.dll",CallingConvention=CallingConvention.Cdecl)] static extern int software(IntPtr bus,int t,IntPtr pixels,int w,int h);
        delegate int DrawFrame(IntPtr bus,int t,IntPtr pixels,int w,int h);
        [DllImport("TestChu.dll",CallingConvention=CallingConvention.Cdecl)] static extern int setup(IntPtr api,IntPtr window,int w,int h);
        [DllImport("TestChu.dll",CallingConvention=CallingConvention.Cdecl)] static extern int sample(IntPtr bus,int t,IntPtr pixels,int w,int h);
        [DllImport("TestChu.dll",CallingConvention=CallingConvention.Cdecl)] static extern void releaseDevice();
        internal static void Run()
        {
            using(var window=new Form { ShowInTaskbar=false })
            using(var bus=new Bridge(false,"_DrawTest"))
            {
                window.Opacity=0;window.Show();Application.DoEvents();
                var art=new CabinetArt(bus,Console.WriteLine);
                bus[Bridge.SongId]=2399;
                bus[Bridge.Stage]=2;
                foreach(int w in new[]{1280,1920})
                {
                    int h=w*9/16;
                    int hr=setup(Direct3DCreate9(32),window.Handle,w,h);
                    bool cpu=hr<0;
                    if(cpu)Console.WriteLine("D3D9 device unavailable "+hr.ToString("X8")+", using CPU test double");
                    DrawFrame frame=cpu?(DrawFrame)software:sample;
                    try
                    {
                        for(int mode=1;mode<=24;mode++)
                        using(var img=new Bitmap(w,h,PixelFormat.Format32bppArgb))
                        {
                            int now=Bridge.GetTickCount();
                            if(mode==20){
                                var pack=Templates.Create();
                                var page=pack.Find("chu.9");
                                page.Custom=true;page.X=530;page.Y=250;page.Scale=50;
                                page.Layers.Add(new SkinLayer{Id="marker",X=0,Y=0,W=page.Width,H=page.Height,Color="#FF199D92"});
                                art.ApplySkin(pack);
                            }
                            bool phone=mode>=23;
                            bus[Bridge.Stage]=phone?0:2;
                            bus[Bridge.PhoneBeat]=phone?now:0;
                            bus[Bridge.PhoneSeq]=phone?1:0;
                            bus[Bridge.Mode]=phone?mode-7:mode>=21?15:mode==20?9:mode<=13?mode:mode<=16?1:mode==17?8:5;
                            bus[Bridge.Pos]=mode==14 || mode==15 || mode==22 ? 3:4;
                            bus[Bridge.NativeBar]=mode==17?1:0;
                            bus[Bridge.SlideFrom]=mode==16?4:3;
                            bus[Bridge.SlideTo]=mode==16?3:4;
                            bus[Bridge.SlideAt]=mode==15 || mode==16 ? now-50:0;
                            bus[Bridge.Beat]=bus[Bridge.UiBeat]=bus[Bridge.ViewTick]=now;
                            art.Refresh(now,"",phone);
                            if(mode==18) bus[Bridge.ViewTick]=now-500;
                            if(mode==19) bus[Bridge.Revision]|=1;
                            var bits=img.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
                            int ok;
                            try
                            {
                                ok=frame(bus.TestPointer,now,bits.Scan0,w,h);
                                if(ok==1 && mode!=15 && mode!=16)ok=frame(bus.TestPointer,now+175,bits.Scan0,w,h);
                            }
                            finally {img.UnlockBits(bits);}
                            if(ok!=1)throw new Exception("D3D readback "+ok);
                            int count=0;
                            for(int x=0;x<w;x+=8)for(int y=0;y<h;y+=8)
                                if((img.GetPixel(x,y).ToArgb()&0xffffff)!=0xfef1bc)count++;
                            bool hidden=mode==18 || mode==19;
                            if(mode==20){
                                if((img.GetPixel(530*w/1920,250*h/1080).ToArgb()&0xffffff)!=0x199d92 ||
                                   (img.GetPixel(720*w/1920,250*h/1080).ToArgb()&0xffffff)!=0xfef1bc ||
                                   (img.GetPixel(1510*w/1920,520*h/1080).ToArgb()&0xffffff)!=0xfef1bc)
                                    throw new Exception("custom scene transform");
                                art.ApplySkin(null);
                            }
                            if(!hidden && mode!=20){
                                int x=mode==14 || mode==22?532:mode==15 || mode==16?746:mode>=9 && mode<=12?1510:960;
                                int y=mode==4?270:mode==5 || mode==8 || mode==17?509:(mode==13 || phone)?100:mode>=14?664:mode>=9?520:640;
                                if(mode==5 || mode==8 || mode==17){
                                    Color l=img.GetPixel(w/4,1030*h/1080),r=img.GetPixel(3*w/4,1030*h/1080);
                                    if(mode==17) {
                                        int top=img.GetPixel(w/4,993*h/1080).R, mid=img.GetPixel(w/4,1010*h/1080).R;
                                        if(!(top<mid && mid<l.R))throw new Exception("native footer fade");
                                    }
                                    if(mode==17 ? (l.ToArgb()&0xffffff)!=0xfef1bc : (mode==8?l.R<=l.B:l.B<=l.R) || r.B<=r.R)
                                        throw new Exception("footer color "+mode);
                                }
                                if((mode==15 || mode==16) && (img.GetPixel(960*w/1920,y*h/1080).ToArgb()&0xffffff)!=0xfef1bc)
                                    throw new Exception("slide snapped");
                                if((img.GetPixel(x*w/1920,y*h/1080).ToArgb()&0xffffff)==0xfef1bc)throw new Exception("missing center "+mode);
                            }
                            if(hidden?count!=0:count<200 || bus[Bridge.RenderStatus]!=4)
                                throw new Exception("D3D9 mode "+mode+" status "+bus[Bridge.RenderStatus]+" pixels "+count);
                            Console.WriteLine((cpu?"PASS software ":"PASS D3D9 ")+w+" mode "+mode+" pixels "+count);
                            if(w==1280 && (mode==5 || mode==8 || mode==13 || mode==15 || phone))
                                img.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"frame"+mode+".png"));
                        }
                    }
                    finally { releaseDevice(); }
                }
            }
        }
    }
}

