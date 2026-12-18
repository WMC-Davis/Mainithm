using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using MelonLoader;
using Process;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;
using UObject=UnityEngine.Object;

namespace Mainithm.Maimai
{
    // SDEZ 1.70 uses TMP SDF assets, not the desktop fonts. Keep original
    // glyphs and effects. Only marked Mainithm windows receive a private
    // font variant with a TextCore-generated fallback for missing characters.
    [HarmonyPatch(typeof(CommonWindow),"CommonPrepare")]
    internal static class WindowFonts
    {
        internal const string ReadyMarker="Mainithm/Ready";
        const int Side=1024, Size=72, Padding=7;
        static readonly FieldInfo Title=AccessTools.Field(typeof(CommonWindow),"_titleText");
        static readonly FieldInfo Body=AccessTools.Field(typeof(CommonWindow),"_messageText");
        static readonly List<Binding> Bindings=new List<Binding>(4);
        // All four 1.70 CommonWindow prefabs use NewRodinN EB for the
        // heading and MaruGothic DB for the body. Each gets its own atlas.
        static readonly Face Heading=new Face("Mainithm.MaiRodin.SC.ttf","Mainithm Mai NewRodin SC");
        static readonly Face Message=new Face("Mainithm.MaiMaru.SC.ttf","Mainithm Mai Maru SC");

        // Same single-glyph packer as TMP_FontAsset.TryAddCharacterInternal.
        // This build of TextCore does not expose it as a public method.
        delegate bool PackGlyph(uint glyphIndex,int padding,GlyphPackingMode mode,List<GlyphRect> free,
            List<GlyphRect> used,GlyphRenderMode renderMode,Texture2D texture,out Glyph glyph);
        static PackGlyph pack;

        sealed class Binding
        {
            internal CommonWindow Owner;
            internal TMP_Text Label;
            internal TMP_FontAsset Original,Variant;
            internal Material OriginalMaterial;
            internal void Use(TMP_FontAsset face)
            {
                Label.font=face;
                if(OriginalMaterial && Label.fontSharedMaterial!=OriginalMaterial)
                    Label.fontSharedMaterial=OriginalMaterial;
            }
        }

        sealed class Face
        {
            readonly string resource,name;
            internal Face(string resource,string name){this.resource=resource;this.name=name;}
            readonly Dictionary<TMP_FontAsset,TMP_FontAsset> Variants=new Dictionary<TMP_FontAsset,TMP_FontAsset>();
            readonly List<GlyphRect> Free=new List<GlyphRect>(),Used=new List<GlyphRect>();
            byte[] bytes;
            TMP_FontAsset extra;
            Texture2D atlas;
            Material material;
            bool failed;
            // If a rare character fills the atlas while another player still
            // displays it, keep the old pages alive until that binding ends.
            readonly List<UObject> Retired=new List<UObject>();

            void Init(TMP_FontAsset native)
            {
                // Initialize exactly the same static font fields as the game's
                // CreateFontAsset(Font,...), using the embedded face instead.
                var op=AccessTools.Method(typeof(FontEngine),"TryAddGlyphToTexture");
                pack=(PackGlyph)Delegate.CreateDelegate(typeof(PackGlyph),op);
                atlas=new Texture2D(Side,Side,TextureFormat.Alpha8,false);
                atlas.name=name+" Atlas";
                atlas.LoadRawTextureData(new byte[Side*Side]);
                atlas.Apply(false,false);
                material=new Material(native.material){name=name+" Material",mainTexture=atlas};
                material.SetFloat("_TextureWidth",Side);
                material.SetFloat("_TextureHeight",Side);
                material.SetFloat("_GradientScale",Padding+1);
                extra=ScriptableObject.CreateInstance<TMP_FontAsset>();
                extra.name=name;
                extra.atlasPopulationMode=AtlasPopulationMode.Static;
                extra.atlasTextures=new[]{atlas};
                extra.material=material;
                AccessTools.Field(typeof(TMP_FontAsset),"m_Version").SetValue(extra,"1.1.0");
                AccessTools.Field(typeof(TMP_FontAsset),"m_FaceInfo").SetValue(extra,FontEngine.GetFaceInfo());
                AccessTools.Field(typeof(TMP_FontAsset),"m_AtlasWidth").SetValue(extra,Side);
                AccessTools.Field(typeof(TMP_FontAsset),"m_AtlasHeight").SetValue(extra,Side);
                AccessTools.Field(typeof(TMP_FontAsset),"m_AtlasPadding").SetValue(extra,Padding);
                AccessTools.Field(typeof(TMP_FontAsset),"m_AtlasRenderMode").SetValue(extra,GlyphRenderMode.SDFAA);
                Free.Clear();Used.Clear();
                Free.Add(new GlyphRect(0,0,Side-1,Side-1));
                extra.ReadFontAssetDefinition();
            }

            void Load(TMP_FontAsset native)
            {
                if(bytes==null)
                {
                    using(var stream=typeof(WindowFonts).Assembly.GetManifestResourceStream(resource))
                    {
                        if(stream==null) throw new FileNotFoundException(resource);
                        using(var reader=new BinaryReader(stream)) bytes=reader.ReadBytes(checked((int)stream.Length));
                    }
                    FontEngine.InitializeFontEngine();
                }
                // Reload before each batch. Other TMP clients share the engine.
                var error=FontEngine.LoadFontFace(bytes,Size);
                if(error!=FontEngineError.Success) throw new InvalidDataException("TextCore: "+error);
                if(!extra || !atlas || !material) Init(native);
            }

            bool Add(uint cp,out bool full)
            {
                full=false;
                uint index;
                if(!FontEngine.TryGetGlyphIndex(cp,out index) || index==0) return false;
                Glyph glyph;
                if(!extra.glyphLookupTable.TryGetValue(index,out glyph))
                {
                    if(!pack(index,Padding,GlyphPackingMode.BestShortSideFit,Free,Used,
                        GlyphRenderMode.SDFAA,atlas,out glyph))
                    {
                        full=true;
                        return false;
                    }
                    extra.glyphTable.Add(glyph);
                    extra.glyphLookupTable.Add(index,glyph);
                }
                var entry=new TMP_Character(cp,glyph);
                extra.characterTable.Add(entry);
                extra.characterLookupTable.Add(cp,entry);
                return true;
            }

            bool Supplement(TMP_FontAsset native,string text,bool retry=false)
            {
                bool loaded=false,used=false;
                var covered=native.characterLookupTable;
                for(int i=0;i<text.Length;i++)
                {
                    if(char.IsControl(text[i])) continue;
                    uint cp=text[i];
                    if(char.IsSurrogatePair(text,i)){ cp=(uint)char.ConvertToUtf32(text,i);i++; }
                    if(covered.ContainsKey(cp)) continue;
                    if(extra && atlas && material && extra.characterLookupTable.ContainsKey(cp)){used=true;continue;}
                    if(!loaded){Load(native);loaded=true;}
                    bool full;
                    used|=Add(cp,out full);
                    // Rebuild the complete current label exactly once, not just
                    // its tail. There can be at most one active and one retired
                    // page. A glyph larger than a fresh page stays on native TMP.
                    if(full && !retry && Retired.Count==0)
                    {
                        Retire();
                        return Supplement(native,text,true);
                    }
                }
                return used;
            }

            internal void Apply(CommonWindow window,FieldInfo field,string text)
            {
                if(failed) return;
                try { Bind(window,field,text); }
                catch(Exception ex)
                {
                    failed=true;
                    MelonLogger.Warning("[Mainithm] Native TMP fallback for "+name+": "+ex.GetBaseException().Message);
                }
            }

            void Bind(CommonWindow window,FieldInfo field,string text)
            {
                if(field==null || string.IsNullOrEmpty(text)) return;
                var label=field.GetValue(window) as TMP_Text;
                if(!label || !label.font || !label.font.material) return;
                var font=label.font;
                if(!Supplement(font,text)) return;
                TMP_FontAsset variant;
                if(!Variants.TryGetValue(font,out variant) || !variant ||
                   variant.fallbackFontAssetTable==null || !variant.fallbackFontAssetTable.Contains(extra))
                {
                    variant=UObject.Instantiate(font);
                    variant.name=font.name+" (Mainithm SC)";
                    var fallbacks=new List<TMP_FontAsset>{extra};
                    if(font.fallbackFontAssetTable!=null) fallbacks.AddRange(font.fallbackFontAssetTable);
                    variant.fallbackFontAssetTable=fallbacks;
                    variant.ReadFontAssetDefinition();
                    Variants[font]=variant;
                    MelonLogger.Msg("[Mainithm] TMP simplified Chinese fallback: "+font.name);
                }
                var binding=new Binding{Owner=window,Label=label,Original=font,Variant=variant,OriginalMaterial=label.fontSharedMaterial};
                try { binding.Use(variant); Bindings.Add(binding); }
                catch { binding.Use(font); throw; }
            }

            internal void Collect()
            {
                if(Bindings.Count!=0) return;
                foreach(var obj in Retired) if(obj) UObject.Destroy(obj);
                Retired.Clear();
            }

            void Retire()
            {
                foreach(var font in Variants.Values) if(font) Retired.Add(font);
                Variants.Clear();
                if(extra) Retired.Add(extra);
                if(material) Retired.Add(material);
                if(atlas) Retired.Add(atlas);
                extra=null;material=null;atlas=null;
                Free.Clear();Used.Clear();
                Collect();
            }

            internal void Release()
            {
                Retire();
                bytes=null;failed=false;
            }
        }

        static bool Owned(string token)
        {
            return token==ReadyMarker || (token!=null && token.StartsWith(Invite.Marker,StringComparison.Ordinal));
        }

        // Prepare before CommonPrepare measures text, restore before a native
        // message reuses the same window. Never patch the shared fallback list.
        static void Prefix(CommonWindow __instance,WindowParam __2)
        {
            Restore(__instance);
            if(__2==null || !Owned(__2.imageName)) return;
            if(__2.replaceText) Message.Apply(__instance,Body,__2.text);
            if(__2.replaceTitle) Heading.Apply(__instance,Title,__2.title);
        }

        static void Restore(CommonWindow window)
        {
            for(int i=Bindings.Count-1;i>=0;--i)
            {
                var b=Bindings[i];
                if(!ReferenceEquals(window,null) && b.Owner && b.Owner!=window) continue;
                Bindings.RemoveAt(i);
                try { if(b.Label && b.Label.font==b.Variant && b.Original) b.Use(b.Original); }
                catch(Exception ex){MelonLogger.Warning("[Mainithm] Restore TMP font: "+ex.Message);}
            }
            Message.Collect();Heading.Collect();
        }

        [HarmonyPatch(typeof(CommonWindow),"Refresh")]
        static class End
        {
            static void Postfix(CommonWindow __instance){Restore(__instance);}
        }
        [HarmonyPatch(typeof(CommonWindow),"Interrupt")]
        static class Interrupted
        {
            static void Postfix(CommonWindow __instance){Restore(__instance);}
        }

        internal static void Release()
        {
            Restore(null);
            Message.Release();Heading.Release();
        }
    }
}

