// Offline developer-only smoke test. Compile separately with launcher/PhoneQr.cs,
// /r:System.Drawing.dll and /r:<path to zxing.unity.dll>. Pass the same DLL
// path as the only argument. The dependency stays outside the release.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.IO;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace Mainithm
{
    internal static class QrCheck
    {
        internal static int Main(string[] args)
        {
            try
            {
                string path=Path.GetFullPath(args[0]);
                if(!Path.GetFileName(path).Equals("zxing.unity.dll",StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Expected zxing.unity.dll");
                var name=AssemblyName.GetAssemblyName(path);
                AppDomain.CurrentDomain.AssemblyResolve+=delegate(object _,ResolveEventArgs a) {
                    return a.Name==name.FullName ? Assembly.LoadFrom(path) : null;
                };
                Run();
                return 0;
            }
            catch(Exception e){Console.WriteLine(e);return 1;}
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Run()
        {
            const string url="http://192.168.123.123:39271/#";
            const string fragment="x7a_2c-0Ghb-QjBC_pW4vZ96iM5NdkL3";
            if(fragment.Length!=32)throw new Exception("Test token length");
            Check(url+fragment,328);
            Console.WriteLine("PASS exact local URL with 32-character fragment, '-' and '_'");
            foreach(int width in new[]{164,189,205,236,246,328,410})
            {
                Check(url+fragment,width);
                Check("http://192.168.123.123:39271/admin",width);
            }
            Console.WriteLine("PASS player and admin URLs at 7 QR display sizes");
            var rng=new Random(38741);
            const int cases=512;
            for(int i=0;i<cases;i++) {
                byte[] token=new byte[24];rng.NextBytes(token);
                string address=i%2==0 ? "http://10.0.0."+(i%254+1)+":39271/#" : url;
                string text=address+Convert.ToBase64String(token).Replace('+','-').Replace('/','_');
                Check(text,328);
            }
            Console.WriteLine("PASS "+cases+" synthetic single-session tokens");
            Check(url+new string('Q',78-url.Length),328);
            bool rejected=false;
            try{using(PhoneQr.Draw(url+new string('Q',79-url.Length))){}}
            catch(ArgumentException){rejected=true;}
            if(!rejected)throw new Exception("79-byte payload must not fit V4-L");
            Console.WriteLine("PASS V4-L capacity boundary");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Check(string url,int width)
        {
            using(var original=PhoneQr.Draw(url))
            using(var image=new Bitmap(width,width,PixelFormat.Format32bppArgb))
            {
                if(original.Width!=41*8 || original.Height!=41*8)throw new Exception("Wrong V4 canvas size");
                using(var g=Graphics.FromImage(image))
                {
                    g.Clear(Color.White);
                    g.DrawImage(original,new Rectangle(0,0,width,width));
                }
                var bits=image.LockBits(new Rectangle(0,0,width,width),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                byte[] pixels=new byte[width*width*4];
                try {Marshal.Copy(bits.Scan0,pixels,0,pixels.Length);}
                finally {image.UnlockBits(bits);}
                var source=new RGBLuminanceSource(pixels,width,width,RGBLuminanceSource.BitmapFormat.BGRA32);
                var result=new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(source)));
                if(result==null || result.Text!=url || result.BarcodeFormat!=BarcodeFormat.QR_CODE ||
                    result.ResultMetadata[ResultMetadataType.ERROR_CORRECTION_LEVEL].ToString()!="L")
                    throw new Exception("Unexpected QR contents or ECC at width "+width+": "+url+" returned "+(result==null?"no decode":result.Text));
            }
        }
    }
}

