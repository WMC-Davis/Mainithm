using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace Mainithm
{
    // Page ids and layer ids are part of the file format. Display names and
    // release numbers may change without breaking existing projects.
    internal sealed class SkinLayer
    {
        public string Id="",Name="",Kind="rect",Color="#FFFFFFFF",Border="#00000000",
            Text="",Font="Microsoft YaHei UI",Align="center",Image="";
        public bool Visible=true,Locked=false;
        public int X=0,Y=0,W=120,H=60,Radius=0,Stroke=0,Size=24;
        internal Dictionary<string,string> More=new Dictionary<string,string>();
        public SkinLayer Copy()
        {
            var l=(SkinLayer)MemberwiseClone();
            l.More=new Dictionary<string,string>(More);
            return l;
        }
    }

    internal sealed class SkinPage
    {
        public string Id="",Name="";
        public int Width=0,Height=0,X=0,Y=0,ScreenW=1920,ScreenH=1080,Scale=100;
        public bool Custom=false;
        public List<SkinLayer> Layers=new List<SkinLayer>();
        internal Dictionary<string,string> More=new Dictionary<string,string>();
        public SkinPage Copy()
        {
            var p=(SkinPage)MemberwiseClone();
            p.Layers=Layers.Select(l=>l.Copy()).ToList();
            p.More=new Dictionary<string,string>(More);
            return p;
        }
    }

    internal sealed class SkinBook
    {
        public List<SkinPage> Pages=new List<SkinPage>();
        public Dictionary<string,byte[]> Images=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        // Keep unsupported pages out of the running game but round-trip them.
        internal List<SkinPage> Other=new List<SkinPage>();
        internal Dictionary<string,string> More=new Dictionary<string,string>();
        public SkinPage Find(string id) {return Pages.Find(p=>p.Id==id);}
        public SkinBook Copy()
        {
            // Imported PNG blobs are immutable. Undo snapshots only duplicate
            // the reference map so one image does not cost 50 times its size.
            return new SkinBook {
                Pages=Pages.Select(p=>p.Copy()).ToList(),
                Other=Other.Select(p=>p.Copy()).ToList(),
                More=new Dictionary<string,string>(More),
                Images=new Dictionary<string,byte[]>(Images,StringComparer.Ordinal)
            };
        }
    }

    internal static class SkinIO
    {
        const int MiB=1024*1024, MaxZip=40*MiB, MaxXml=2*MiB, MaxPng=8*MiB;
        const int MaxPages=96,MaxImages=128, MaxPixels=4*MiB, MaxAllPixels=16*MiB;
        const string Manifest="skin.xml",ImageDir="images/";
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static void Check(bool valid,string reason)
        {
            if(!valid) throw new InvalidDataException("元素包无效，"+reason);
        }
        static bool Safe(string s)
        {
            return !string.IsNullOrEmpty(s) && s.Length<=96 && s[0]!='.' && !s.Contains("..") &&
                s.All(c=>c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='.'||c=='_'||c=='-');
        }
        static bool PngName(string s) { return Safe(s) && s.EndsWith(".png",StringComparison.Ordinal); }
        static bool IsColor(string s)
        {
            return s!=null && (s.Length==9 || s.Length==7) && s[0]=='#' && s.Skip(1).All(Uri.IsHexDigit);
        }
        static bool In(int x,int min,int max) {return x>=min && x<=max;}
        static bool Coord(int n) {return In(n,-4096,4096);}
        static bool Dim(int n) {return In(n,1,4096);}
        static void Validate(SkinPage p)
        {
            Check(Safe(p.Id) && p.Name!=null && p.Name.Length<=128,"页面标识或名称不正确");
            Check(Dim(p.Width) && Dim(p.Height) && Dim(p.ScreenW) && Dim(p.ScreenH) &&
                  Coord(p.X) && Coord(p.Y) && In(p.Scale,25,200),"页面尺寸、位置或缩放超出范围 "+p.Id);
            Check(p.Layers.Count<=128,"每个页面最多可含 128 个图层");
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var l in p.Layers)
            {
                Check(Safe(l.Id) && ids.Add(l.Id) && Safe(l.Kind),"图层标识缺失、重复或不合法 "+p.Id);
                Check(l.Name!=null && l.Name.Length<=128 && l.Text!=null && l.Text.Length<=2048 &&
                      l.Font!=null && l.Font.Length<=128 && l.Align!=null && l.Align.Length<=32,"图层文字或名称过长 "+l.Id);
                Check(Coord(l.X) && Coord(l.Y) && Dim(l.W) && Dim(l.H) && In(l.Radius,0,2048) &&
                      In(l.Stroke,0,256) && In(l.Size,l.Kind=="text"?1:0,512),"图层尺寸或位置超出范围 "+l.Id);
                Check(IsColor(l.Color) && IsColor(l.Border),"颜色格式应为 #AARRGGBB 或 #RRGGBB "+l.Id);
                Check(l.Image=="" || PngName(l.Image),"图片名称无效 "+l.Id);
            }
        }
        static int Big(byte[] bytes,int pos)
        {
            return bytes[pos]<<24|bytes[pos+1]<<16|bytes[pos+2]<<8|bytes[pos+3];
        }
        static int Area(int width,int height)
        {
            Check(Dim(width) && Dim(height) && width*height<=MaxPixels,
                "图片最长边需在 4096 像素以内，总像素不超过 4194304");
            return width*height;
        }
        static int CheckPng(byte[] bytes)
        {
            Check(bytes!=null && In(bytes.Length,45,MaxPng) && (uint)Big(bytes,0)==0x89504e47 &&
                Big(bytes,4)==0x0d0a1a0a && Big(bytes,8)==13 && Big(bytes,12)==0x49484452 &&
                Big(bytes,bytes.Length-8)==0x49454e44,"图片必须是有效 PNG，单张不超过 8 MiB");
            int w=Big(bytes,16),h=Big(bytes,20),pixels=Area(w,h);
            using(var stream=new MemoryStream(bytes,false))
            using(var img=Image.FromStream(stream,false,true))
                Check(w==img.Width && h==img.Height && img.RawFormat.Guid==ImageFormat.Png.Guid,"PNG 解码失败");
            return pixels;
        }
        public static string AddImage(SkinBook book,string path)
        {
            // Encode just the pixels. Neither file paths nor EXIF data are
            // included in the game package.
            using(var f=File.OpenRead(path))
            using(var ms=new MemoryStream())
            {
                Check(f.Length>0 && f.Length<=32*MiB,"原图文件不能超过 32 MiB");
                using(var img=Image.FromStream(f,false,false))
                {
                    var format=img.RawFormat.Guid;
                    Check(format==ImageFormat.Png.Guid || format==ImageFormat.Jpeg.Guid ||
                          format==ImageFormat.Bmp.Guid,"请选择 PNG、JPEG 或 BMP 文件");
                    Area(img.Width,img.Height);
                    using(var bmp=new Bitmap(img.Width,img.Height,PixelFormat.Format32bppArgb))
                    {
                        using(var g=Graphics.FromImage(bmp)) g.DrawImageUnscaled(img,0,0);
                        bmp.Save(ms,ImageFormat.Png);
                    }
                }
                byte[] bytes=ms.ToArray();
                CheckPng(bytes);
                string key;
                using(var hash=SHA256.Create())
                    key=BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant()+".png";
                book.Images[key]=bytes;
                return key;
            }
        }

        static void Write(XmlWriter w,Dictionary<string,string> extensions,params object[] attrs)
        {
            for(int i=0;i<attrs.Length;i+=2)
                w.WriteAttributeString((string)attrs[i],Convert.ToString(attrs[i+1],Inv));
            foreach(var pair in extensions) w.WriteAttributeString(pair.Key,pair.Value);
        }
        static byte[] Encode(SkinBook book,List<SkinPage> pages)
        {
            var settings=new XmlWriterSettings { Encoding=new UTF8Encoding(false),Indent=true,
                NewLineHandling=NewLineHandling.Entitize };
            using(var ms=new MemoryStream())
            {
                using(var w=XmlWriter.Create(ms,settings))
                {
                    w.WriteStartElement("MainithmSkin");
                    Write(w,book.More,"format",1,"release",BuildVersion.Number);
                    foreach(var p in pages)
                    {
                        w.WriteStartElement("page");
                        Write(w,p.More,"id",p.Id,"name",p.Name,"width",p.Width,"height",p.Height,
                              "x",p.X,"y",p.Y,"screenW",p.ScreenW,"screenH",p.ScreenH,"scale",p.Scale);
                        foreach(var l in p.Layers)
                        {
                            w.WriteStartElement("layer");
                            Write(w,l.More,"id",l.Id,"name",l.Name,"kind",l.Kind,"color",l.Color,
                                  "border",l.Border,"text",l.Text,"font",l.Font,"align",l.Align,"image",l.Image,
                                  "visible",l.Visible,"locked",l.Locked,"x",l.X,"y",l.Y,"w",l.W,"h",l.H,
                                  "radius",l.Radius,"stroke",l.Stroke,"size",l.Size);
                            w.WriteEndElement();
                        }
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();
                }
                Check(ms.Length<=MaxXml,"图层数据超过 2 MiB，请减少页面或长文本");
                return ms.ToArray();
            }
        }

        static Dictionary<string,string> Fields(XmlReader r)
        {
            var map=new Dictionary<string,string>(StringComparer.Ordinal);
            Check(r.AttributeCount<=64,"单个元素的字段数超过 64");
            for(int i=0;i<r.AttributeCount;i++)
            {
                r.MoveToAttribute(i);
                Check(Safe(r.Name) && r.Value.Length<=4096,"属性名称不合法或内容过长");
                map.Add(r.Name,r.Value);
            }
            r.MoveToElement();
            return map;
        }
        static string Get(Dictionary<string,string> a,string id,string fallback)
        {
            string v;
            if(!a.TryGetValue(id,out v))return fallback;
            a.Remove(id);return v;
        }
        static int Get(Dictionary<string,string> a,string id,int fallback)
        {
            string s=Get(a,id,null);
            if(s==null)return fallback;
            int n;
            Check(int.TryParse(s,NumberStyles.Integer,Inv,out n),"数值不合法 "+id);
            return n;
        }
        static bool Get(Dictionary<string,string> a,string id,bool fallback)
        {
            string s=Get(a,id,null);
            if(s==null)return fallback;
            bool flag;
            Check(bool.TryParse(s,out flag),"开关不合法 "+id);
            return flag;
        }
        static SkinLayer Layer(Dictionary<string,string> a,SkinPage template,Version source)
        {
            string id=Get(a,"id","");
            var seed=template==null ? null:template.Layers.Find(row=>row.Id==id);
            var l=seed==null?new SkinLayer():seed.Copy();
            if(seed==null && template!=null) l.Font=GameFonts.DefaultFor(template.Id);
            l.Id=id;l.Name=Get(a,"name",l.Name);l.Kind=Get(a,"kind",l.Kind);
            l.Color=Get(a,"color",l.Color);l.Border=Get(a,"border",l.Border);
            l.Text=Get(a,"text",l.Text);l.Font=Get(a,"font",l.Font);
            l.Align=Get(a,"align",l.Align);l.Image=Get(a,"image",l.Image);
            l.Visible=Get(a,"visible",l.Visible);l.Locked=Get(a,"locked",l.Locked);
            l.X=Get(a,"x",l.X);l.Y=Get(a,"y",l.Y);l.W=Get(a,"w",l.W);l.H=Get(a,"h",l.H);
            l.Radius=Get(a,"radius",l.Radius);l.Stroke=Get(a,"stroke",l.Stroke);l.Size=Get(a,"size",l.Size);
            l.More=a;
            if(template!=null)
            {
                l.Font=String.IsNullOrWhiteSpace(l.Font)?GameFonts.DefaultFor(template.Id):GameFonts.Canonical(l.Font);
                if(seed!=null && seed.Kind==l.Kind) LegacyLabels.Upgrade(source,template.Id,seed,l);
            }
            return l;
        }
        static int Rescale(int n,int from,int to)
        {
            return (int)Math.Round((double)n*to/from,MidpointRounding.AwayFromZero);
        }
        // The runtime owns texture and screen dimensions. Older layouts are
        // mapped into the current canvas; never allocate a game texture from
        // an untrusted width or height. An empty layer list stays empty.
        static void Merge(SkinBook book,SkinPage p,SkinPage seed)
        {
            Validate(p);
            if(seed==null){book.Other.Add(p);return;}
            p.X=Rescale(p.X,p.ScreenW,seed.ScreenW);p.Y=Rescale(p.Y,p.ScreenH,seed.ScreenH);
            p.ScreenW=seed.ScreenW;p.ScreenH=seed.ScreenH;
            if(p.Width!=seed.Width || p.Height!=seed.Height)
            {
                // 0.7 stored both Mai anchors relative to (540,540) and drew
                // onto a wide canvas. Center its content without stretching type.
                bool legacy=seed.Id.StartsWith("mai.",StringComparison.Ordinal) &&
                    p.Width*200==p.Height*350 && seed.Width==350 && seed.Height==350;
                int height=legacy?200:seed.Height;
                if(legacy)
                {
                    p.X=Math.Max(0,Math.Min(seed.ScreenW,p.X+seed.X-540));
                    p.Y=Math.Max(0,Math.Min(seed.ScreenH,p.Y+seed.Y-540));
                }
                foreach(var l in p.Layers)
                {
                    l.X=Rescale(l.X,p.Width,seed.Width);l.Y=Rescale(l.Y,p.Height,height)+(seed.Height-height)/2;
                    l.W=Math.Max(1,Rescale(l.W,p.Width,seed.Width));l.H=Math.Max(1,Rescale(l.H,p.Height,height));
                    l.Size=Math.Max(l.Size>0?1:0,Rescale(l.Size,p.Height,height));
                    l.Stroke=Rescale(l.Stroke,p.Height,height);l.Radius=Rescale(l.Radius,p.Height,height);
                }
                p.Width=seed.Width;p.Height=seed.Height;
            }
            Validate(p);
            book.Pages[book.Pages.IndexOf(seed)]=p;
        }
        static SkinBook Decode(byte[] xml)
        {
            var settings=new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,
                IgnoreComments=true,IgnoreWhitespace=true,MaxCharactersInDocument=MaxXml };
            var book=Templates.Create();
            var ids=new HashSet<string>(StringComparer.Ordinal);
            using(var r=XmlReader.Create(new MemoryStream(xml,false),settings))
            {
                Check(r.MoveToContent()==XmlNodeType.Element && r.Name=="MainithmSkin","未找到 Mainithm 元素包标记");
                var head=Fields(r);
                Check(Get(head,"format",0)==1,"不支持此格式，请升级 Mainithm 和元素编辑器");
                string release=Get(head,"release","");
                Version source;
                Check(Version.TryParse(release,out source) && source.Build>=0 && source.Revision<0 &&
                      source.ToString()==release,"缺少有效的三段式编辑器版本号");
                if(source>new Version(BuildVersion.Number))
                    throw new InvalidDataException("元素包由 v"+release+" 导出，当前版本为 v"+BuildVersion.Number+
                        "。请先升级 Mainithm 和元素编辑器，再导入此包");
                book.More=head;
                SkinPage p=null,seed=null;
                while(r.Read())
                {
                    if(r.NodeType==XmlNodeType.EndElement && r.Depth==0)continue;
                    if(r.NodeType==XmlNodeType.EndElement && r.Depth==2)continue;
                    if(r.NodeType==XmlNodeType.Element && r.Depth==1 && r.Name=="page")
                    {
                        var a=Fields(r);
                        string id=Get(a,"id","");
                        Check(ids.Add(id) && ids.Count<=MaxPages,"页面重复或超过 96 页");
                        seed=book.Find(id);
                        p=seed==null ? new SkinPage():seed.Copy();
                        p.Layers.Clear();
                        p.Id=id;p.Custom=true;p.Name=Get(a,"name",p.Name);
                        p.Width=Get(a,"width",p.Width);p.Height=Get(a,"height",p.Height);
                        p.ScreenW=Get(a,"screenW",p.ScreenW);p.ScreenH=Get(a,"screenH",p.ScreenH);
                        p.X=Get(a,"x",p.X);p.Y=Get(a,"y",p.Y);p.Scale=Get(a,"scale",p.Scale);
                        p.More=a;
                        if(!r.IsEmptyElement) continue;
                    }
                    else if(r.NodeType==XmlNodeType.Element && r.Depth==2 && r.Name=="layer" && p!=null)
                    {
                        Check(p.Layers.Count<128,"单页超过 128 层");
                        p.Layers.Add(Layer(Fields(r),seed,source));
                        continue;
                    }
                    else Check(p!=null && r.NodeType==XmlNodeType.EndElement && r.Depth==1,"页面结构不兼容");
                    Merge(book,p,seed);p=null;
                }
            }
            return book;
        }

        static List<SkinPage> Custom(SkinBook book)
        {
            var pages=book.Pages.Where(p=>p.Custom).Concat(book.Other).ToList();
            Check(pages.Count<=MaxPages && pages.Select(p=>p.Id).Distinct().Count()==pages.Count,
                "页面重复或超过 96 页");
            foreach(var p in pages) Validate(p);
            return pages;
        }
        static List<string> Assets(List<SkinPage> pages)
        {
            var keys=pages.SelectMany(p=>p.Layers).Select(l=>l.Image).Where(s=>s!="").Distinct().ToList();
            Check(keys.Count<=MaxImages && keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()==keys.Count,
                  "图片重名或超过 128 张");
            return keys;
        }
        static byte[] Read(ZipArchiveEntry e,int limit)
        {
            Check(e.Length>0 && e.Length<=limit,"文件大小不合法 "+e.FullName);
            var data=new byte[(int)e.Length];
            using(var src=e.Open())
            {
                for(int n=0;n<data.Length;)
                {
                    int got=src.Read(data,n,data.Length-n);
                    Check(got>0,"文件不完整 "+e.FullName);
                    n+=got;
                }
                Check(src.ReadByte()==-1,"文件超出标注长度 "+e.FullName);
            }
            return data;
        }
        public static SkinBook Load(string path)
        {
            using(var f=File.OpenRead(path))
            {
                Check(f.Length>0 && f.Length<=MaxZip,"压缩包不能超过 40 MiB");
                using(var zip=new ZipArchive(f,ZipArchiveMode.Read))
                {
                    Check(zip.Entries.Count<=MaxImages+1,"压缩包内的文件太多");
                    var entries=new Dictionary<string,ZipArchiveEntry>(StringComparer.Ordinal);
                    long total=0;
                    foreach(var e in zip.Entries)
                    {
                        string name=e.FullName;
                        Check((name==Manifest || name.StartsWith(ImageDir,StringComparison.Ordinal) &&
                               PngName(name.Substring(ImageDir.Length))) && !entries.ContainsKey(name),"检测到多余文件、非法路径或同名条目");
                        Check(e.Length>=0 && e.Length<=MaxPng && (total+=e.Length)<=MaxZip,"解压数据超过上限");
                        entries.Add(name,e);
                    }
                    Check(entries.ContainsKey(Manifest),"没有 skin.xml，请选择编辑器导出的 ZIP");
                    var book=Decode(Read(entries[Manifest],MaxXml));
                    var keys=Assets(Custom(book));
                    Check(keys.Count+1==entries.Count,"图片文件数量与清单不一致");
                    int area=0;
                    foreach(string key in keys)
                    {
                        ZipArchiveEntry e;
                        Check(entries.TryGetValue(ImageDir+key,out e),"缺少图片 "+key);
                        var data=Read(e,MaxPng);
                        Check((area+=CheckPng(data))<=MaxAllPixels,"图片总像素不能超过 16777216");
                        book.Images.Add(key,data);
                    }
                    return book;
                }
            }
        }
        static void Add(ZipArchive zip,string name,byte[] data)
        {
            var entry=zip.CreateEntry(name,CompressionLevel.Optimal);
            using(var dst=entry.Open()) dst.Write(data,0,data.Length);
        }
        public static void Save(string path,SkinBook book)
        {
            var pages=Custom(book);
            var xml=Encode(book,pages);
            var keys=Assets(pages);
            int total=xml.Length,area=0;
            foreach(string key in keys)
            {
                byte[] bytes;
                Check(book.Images.TryGetValue(key,out bytes),"缺少图片 "+key);
                Check((area+=CheckPng(bytes))<=MaxAllPixels,"图片总像素不能超过 16777216");
                Check((total+=bytes.Length)<=MaxZip,"解压数据超过 40 MiB");
            }
            string dest=Path.GetFullPath(path);
            string tmp=Path.Combine(Path.GetDirectoryName(dest),Guid.NewGuid().ToString("N")+".partial");
            var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            try
            {
                using(file)
                {
                    using(var zip=new ZipArchive(file,ZipArchiveMode.Create,true))
                    {
                        Add(zip,Manifest,xml);
                        foreach(string key in keys) Add(zip,ImageDir+key,book.Images[key]);
                    }
                    Check(file.Length<=MaxZip,"压缩包超过 40 MiB");
                    file.Flush(true);
                }
                if(File.Exists(dest)) File.Replace(tmp,dest,null);
                else File.Move(tmp,dest);
            }
            finally {if(File.Exists(tmp)) File.Delete(tmp);}
        }
    }
}
