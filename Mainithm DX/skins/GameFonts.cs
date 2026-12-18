using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

namespace Mainithm
{
    // Use the family names from the TTF name tables, including the prefix.
    // New Font(string,...) silently substitutes Microsoft Sans Serif when a
    // per-user installation isn't visible to the account running the game.
    internal static class GameFonts
    {
        internal const string Maru="Mainithm Mai Maru DB SC";
        internal const string Rodin="Mainithm Mai NewRodin EB SC";
        internal const string Kaku="Mainithm Chu Kaku DB SC";

        static readonly Dictionary<string,FontFamily> Faces =
            new Dictionary<string,FontFamily>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string,string> Names =
            new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        static readonly PrivateFontCollection Local=new PrivateFontCollection();
        // GDI+ can consult the original memory after AddMemoryFont returns.
        // These three resources and their collection live for the process.
        static readonly List<GCHandle> Buffers=new List<GCHandle>();

        static GameFonts()
        {
            Register(Maru,"Mainithm-MaiMaru-SC.ttf");
            Register(Rodin,"Mainithm-MaiNewRodin-SC.ttf");
            Register(Kaku,"Mainithm-ChuKaku-SC.ttf");
        }

        static void Register(string name,string resource)
        {
            // Keep exported type names stable across 0.8, the SC fonts and
            // projects where only the short aliases were saved.
            string old=name.Substring(0,name.Length-" SC".Length);
            foreach(var alias in new[]{name,old})
            {
                Names.Add(alias,name);
                Names.Add(alias.Substring("Mainithm ".Length),name);
            }
            // Prefer the exact same shipped revision on both cabinets even
            // when a previous rebuild was installed for the current user.
            using(var stream=typeof(GameFonts).Assembly.GetManifestResourceStream("Mainithm."+resource))
            {
                if(stream==null)
                {
                    try { Faces.Add(name,new FontFamily(name)); }
                    catch(ArgumentException) { }
                    return;
                }
                using(var reader=new BinaryReader(stream))
                {
                    byte[] data=reader.ReadBytes(checked((int)stream.Length));
                    var handle=GCHandle.Alloc(data,GCHandleType.Pinned);
                    Buffers.Add(handle);
                    Local.AddMemoryFont(handle.AddrOfPinnedObject(),data.Length);
                }
                Faces.Add(name,new FontFamily(name,Local));
            }
        }

        internal static string Canonical(string family)
        {
            string name;
            return family!=null && Names.TryGetValue(family,out name) ? name : family;
        }

        internal static string DefaultFor(string pageId)
        {
            return pageId!=null && pageId.StartsWith("mai.",StringComparison.Ordinal) ? Maru : Kaku;
        }

        internal static Font FontAt(string family,float px,FontStyle style)
        {
            if(String.IsNullOrWhiteSpace(family)) family="Microsoft YaHei UI";
            FontFamily face;
            if(Faces.TryGetValue(Canonical(family),out face))
                return new Font(face,px,style,GraphicsUnit.Pixel);
            try { return new Font(family,px,style,GraphicsUnit.Pixel); }
            catch(ArgumentException) { return new Font(FontFamily.GenericSansSerif,px,style,GraphicsUnit.Pixel); }
        }
    }
}
