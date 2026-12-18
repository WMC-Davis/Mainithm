using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.IO;

namespace Mainithm
{
    internal static class MaiAtlas
    {
        const int Side=Bridge.MaiSide, Row=Side*4;
        // Render on connect and on import. The Unity mod never opens an archive or uses GDI.
        internal static byte[] Create(SkinBook skin)
        {
            if(skin==null)skin=Templates.Create();
            var atlas=new byte[Bridge.MaiSlots*Bridge.MaiStride];
            for(int slot=0;slot<Bridge.MaiSlots;slot++)
            {
                var page=skin.Find("mai."+slot);
                if(page==null || page.Width!=Side || page.Height!=Side || page.X<0 || page.Y<0 ||
                   page.X>1080 || page.Y>1080) throw new InvalidDataException("舞萌卡片中心必须在圆屏画布内");
                int start=slot*Bridge.MaiStride;
                atlas[start]=1;
                Array.Copy(BitConverter.GetBytes(page.X-(slot==0?216:540)),0,atlas,start+4,4);
                Array.Copy(BitConverter.GetBytes(page.Y-(slot==0?580:565)),0,atlas,start+8,4);
                Array.Copy(BitConverter.GetBytes(page.Scale),0,atlas,start+12,4);
                using(var img=SkinPaint.Render(skin,page,"","",null))
                {
                    var data=img.LockBits(new Rectangle(0,0,Side,Side),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                    try {
                        for(int y=0;y<Side;y++) Marshal.Copy(IntPtr.Add(data.Scan0,data.Stride*y),atlas,start+16+Row*(Side-1-y),Row);
                        for(int i=start+16;i<start+Bridge.MaiStride;i+=4) {
                            byte b=atlas[i];atlas[i]=atlas[i+2];atlas[i+2]=b;
                        }
                    } finally {img.UnlockBits(data);}
                }
            }
            return atlas;
        }
    }
}
