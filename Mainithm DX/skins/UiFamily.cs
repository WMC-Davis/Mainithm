using System;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

namespace Mainithm
{
    internal static class UiText
    {
        internal static string Prompt(string text){
            if(string.IsNullOrEmpty(text))return text;
            string value=text.TrimEnd();
            return value.EndsWith("...",StringComparison.Ordinal)?value:value.TrimEnd('。','.');
        }
    }

    internal static class UiFamily
    {
        [DllImport("gdi32.dll")]
        static extern IntPtr AddFontMemResourceEx(IntPtr data,uint size,IntPtr reserved,ref uint count);
        static readonly PrivateFontCollection fonts=new PrivateFontCollection();
        static readonly GCHandle[] memory=new GCHandle[2];
        internal static readonly FontFamily Face=Load();

        static bool Register(int index,string file){
            using(var stream=typeof(UiFamily).Assembly.GetManifestResourceStream("Mainithm."+file)){
                if(stream==null)return false;
                byte[] data=new BinaryReader(stream).ReadBytes(checked((int)stream.Length));
                // Native EDIT uses GDI. GDI+ also needs these bytes for the lifetime of the family.
                memory[index]=GCHandle.Alloc(data,GCHandleType.Pinned);
                uint count=0;
                IntPtr ptr=memory[index].AddrOfPinnedObject();
                if(AddFontMemResourceEx(ptr,(uint)data.Length,IntPtr.Zero,ref count)==IntPtr.Zero || count==0){
                    memory[index].Free();return false;
                }
                fonts.AddMemoryFont(ptr,data.Length);
                return true;
            }
        }
        static FontFamily Load(){
            try{
                if(!Register(0,"Mainithm-Round.ttf") || !Register(1,"Mainithm-Round-Bold.ttf"))return null;
                return new FontFamily("Mainithm Round",fonts);
            }catch(ArgumentException){return null;}
            catch(ExternalException){return null;}
        }
        internal static Font Make(float pixels,FontStyle style){
            if(Face==null)return new Font("Microsoft YaHei UI",pixels,style,GraphicsUnit.Pixel);
            return new Font(Face,pixels,style,GraphicsUnit.Pixel);
        }
    }
}
