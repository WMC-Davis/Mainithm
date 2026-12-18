using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Xml;

namespace Mainithm
{
    // Read the selected song only. No game artwork is stored in the launcher.
    internal sealed class Jacket : IDisposable
    {
        internal Bitmap Cover;
        internal string Artist="", Title="";

        internal static Jacket Load(string root,int id)
        {
            var result=new Jacket();
            if(string.IsNullOrWhiteSpace(root) || id<=0 || id>=1000000) return result;
            try
            {
                string bin=Path.GetFullPath(root);
                string option=Path.Combine(bin,"option");
                var packs=Directory.Exists(option)?Directory.GetDirectories(option,"A*"):new string[0];
                Array.Sort(packs,StringComparer.OrdinalIgnoreCase);
                var folder=Path.Combine("music","music"+id.ToString("D4",CultureInfo.InvariantCulture));
                // Same precedence as the ID catalog. A metadata-only update may
                // still refer to a DDS supplied by an earlier pack.
                string file=null;
                for(int i=packs.Length-1;i>=-1;i--)
                {
                    string pack=i<0?Path.Combine(bin,"..","data","A000"):packs[i];
                    string dir=Path.Combine(pack,folder);
                    if(file==null)
                    {
                        string xml=Path.Combine(dir,"Music.xml");
                        if(!File.Exists(xml)) continue;
                        var settings=new XmlReaderSettings {
                            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=262144
                        };
                        var doc=new XmlDocument { XmlResolver=null };
                        using(var reader=XmlReader.Create(xml,settings)) doc.Load(reader);
                        int actual;
                        if(!int.TryParse(Value(doc,"name/id"),out actual) || actual!=id ||
                           string.Equals(Value(doc,"disableFlag"),"true",StringComparison.OrdinalIgnoreCase)) return result;
                        result.Title=Value(doc,"name/str");
                        result.Artist=Value(doc,"artistName/str");
                        // The asset tag is spelled "jaketFile" in MATE Music.xml.
                        file=Value(doc,"jaketFile/path");
                        if(file.Length==0 || file!=Path.GetFileName(file) || file.IndexOf(':')>=0 ||
                           !file.EndsWith(".dds",StringComparison.OrdinalIgnoreCase)) return result;
                    }
                    string path=Path.Combine(dir,file);
                    if(!File.Exists(path)) continue;
                    result.Cover=Decode(path);
                    break;
                }
            }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            catch(ArgumentException) {}
            catch(NotSupportedException) {}
            catch(XmlException) {}
            catch(ExternalException) {}
            catch(System.Security.SecurityException) {}
            return result;
        }

        static string Value(XmlDocument doc,string name)
        {
            var node=doc.SelectSingleNode("/MusicData/"+name);
            return node==null?"":node.InnerText.Trim();
        }

        static int Color565(int c)
        {
            int r=c>>11,g=c>>5&63,b=c&31;
            return unchecked((int)0xff000000) | (r<<3|r>>2)<<16 | (g<<2|g>>4)<<8 | (b<<3|b>>2);
        }

        static int Mix(int x,int y,int weight)
        {
            int value=unchecked((int)0xff000000);
            for(int shift=0;shift<24;shift+=8)
                value|=(((x>>shift&255)*weight+(y>>shift&255))/(weight+1))<<shift;
            return value;
        }

        // Caller owns the returned bitmap. Catalog rows received over the
        // network intentionally have no local path.
        internal static Bitmap Thumbnail(CatalogTrack track,int size)
        {
            if(track==null || !track.HasJacket || size<1 || size>1024)return null;
            try {
                string file=track.JacketPath;
                string type=Path.GetExtension(file).ToLowerInvariant();
                if(type==".dds"){
                    using(var source=Decode(file))return Resize(source,size);
                }
                using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    if(stream.Length<8 || stream.Length>Bundle.Limit)return null;
                    if(type==".ab"){
                        using(var reader=new BinaryReader(stream))
                        using(var source=Bundle.Read(reader.ReadBytes((int)stream.Length)))
                            return Resize(source,size);
                    }
                    if(type==".png" || type==".jpg" || type==".jpeg"){
                        using(var source=Image.FromStream(stream,false,false)){
                            if(source.Width<=2048 && source.Height<=2048)return Resize(source,size);
                        }
                    }
                }
            }catch(Exception e){
                // Corrupt or partially updated covers never hide a track.
                if(!(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException ||
                     e is ArgumentException || e is NotSupportedException || e is ExternalException ||
                     e is System.Security.SecurityException || e is OutOfMemoryException ||
                     e is IndexOutOfRangeException || e is OverflowException))throw;
            }
            return null;
        }

        static Bitmap Resize(Image source,int size)
        {
            if(source==null)return null;
            var result=new Bitmap(size,size,PixelFormat.Format32bppArgb);
            try {
                using(var g=Graphics.FromImage(result))
                using(var attributes=new ImageAttributes()){
                    g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    attributes.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
                    g.DrawImage(source,new Rectangle(0,0,size,size),0,0,source.Width,source.Height,
                                GraphicsUnit.Pixel,attributes);
                }
                return result;
            } catch {result.Dispose();throw;}
        }

        // Decode only the top mip. Some old CHU packs use RGB565 or
        // DXT5 instead of DXT1. Unity jackets can also use BC7.
        static Bitmap Decode(string path)
        {
            int w,h,format;
            byte[] blocks;
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new BinaryReader(file))
            {
                byte[] header=reader.ReadBytes(128);
                if(header.Length!=128 || BitConverter.ToInt32(header,0)!=0x20534444 ||
                   BitConverter.ToInt32(header,4)!=124 || BitConverter.ToInt32(header,76)!=32) return null;
                w=BitConverter.ToInt32(header,16);
                h=BitConverter.ToInt32(header,12);
                if(w<1 || h<1 || w>1024 || h>1024) return null;
                int code=BitConverter.ToInt32(header,84);
                if(code==0 && BitConverter.ToInt32(header,88)==16 &&
                   BitConverter.ToInt32(header,92)==0xf800 && BitConverter.ToInt32(header,96)==0x7e0 &&
                   BitConverter.ToInt32(header,100)==31){
                    int pitch=BitConverter.ToInt32(header,20);
                    if(pitch==0)pitch=w*2;
                    if(pitch<w*2 || pitch>w*2+3)return null;
                    var pixels=new int[w*h];
                    for(int y=0;y<h;y++){
                        var row=reader.ReadBytes(pitch);
                        if(row.Length!=pitch)return null;
                        for(int x=0;x<w;x++)pixels[y*w+x]=Color565(BitConverter.ToUInt16(row,2*x));
                    }
                    return BitmapOf(pixels,w,h);
                }
                if(code==0x31545844)format=10;
                else if(code==0x35545844)format=12;
                else return null;
                int bytes=((w+3)/4)*((h+3)/4)*(format==10?8:16);
                blocks=reader.ReadBytes(bytes);
                if(blocks.Length!=bytes) return null;
            }
            return FromBlocks(blocks,0,format,w,h,false);
        }

        static Bitmap FromBlocks(byte[] blocks,int p,int format,int w,int h,bool flip)
        {
            var pixels=new int[w*h];
            var colors=new int[4];
            var tile=new int[16];
            var bc7=format==25 ? new Bc7(blocks):null;
            for(int y=0;y<h;y+=4)
            for(int x=0;x<w;x+=4,p+=format==10?8:16)
            {
                if(bc7!=null)bc7.Decode(p,tile);
                else {
                    int offset=format==12?p+8:p;
                    int a=BitConverter.ToUInt16(blocks,offset),b=BitConverter.ToUInt16(blocks,offset+2);
                    bool four=a>b || format==12;
                    colors[0]=Color565(a);
                    colors[1]=Color565(b);
                    colors[2]=Mix(colors[0],colors[1],four?2:1);
                    colors[3]=four?Mix(colors[1],colors[0],2):0;
                    uint indices=BitConverter.ToUInt32(blocks,offset+4);
                    ulong alpha=format==12 ? BitConverter.ToUInt64(blocks,p)>>16 : 0;
                    for(int i=0;i<16;i++,indices>>=2,alpha>>=3){
                        tile[i]=colors[indices&3];
                        if(format==12)tile[i]=(tile[i]&0xffffff)|(Alpha(blocks[p],blocks[p+1],(int)(alpha&7))<<24);
                    }
                }
                for(int j=0;j<4 && y+j<h;j++){
                    int row=flip ? h-1-y-j : y+j;
                    Array.Copy(tile,j*4,pixels,row*w+x,Math.Min(4,w-x));
                }
            }
            return BitmapOf(pixels,w,h);
        }

        static Bitmap BitmapOf(int[] pixels,int w,int h)
        {
            var bitmap=new Bitmap(w,h,PixelFormat.Format32bppArgb);
            try
            {
                var rect=new Rectangle(0,0,w,h);
                var data=bitmap.LockBits(rect,ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
                try {Marshal.Copy(pixels,0,data.Scan0,pixels.Length);}
                finally {bitmap.UnlockBits(data);}
                return bitmap;
            }
            catch {bitmap.Dispose();throw;}
        }

        static int Alpha(int a,int b,int i)
        {
            if(i<2)return i==0?a:b;
            if(a>b)return ((8-i)*a+(i-1)*b)/7;
            if(i<6)return ((6-i)*a+(i-1)*b)/5;
            return i==6?0:255;
        }

        // Read one small, local UnityFS jacket only. The directory names
        // in the bundle are never opened as filesystem paths.
        sealed class Bundle
        {
            internal const int Limit=4*1024*1024;
            readonly byte[] data;
            int pos;
            Bundle(byte[] bytes){data=bytes;}
            static void Check(bool valid){if(!valid)throw new InvalidDataException();}
            int Integer(int bytes=4)
            {
                int n=0;
                for(int i=0;i<bytes;i++)n=checked(n*256+data[pos++]);
                return n;
            }
            string Name()
            {
                int start=pos;
                while(data[pos]!=0){pos++;Check(pos-start<=256);}
                return System.Text.Encoding.ASCII.GetString(data,start,pos++-start);
            }
            void Align(){pos=(pos+15)&~15;}
            internal static Bitmap Read(byte[] data)
            {
                var file=new Bundle(data);
                if(file.Name()!="UnityFS")return null;
                int version=file.Integer();
                if(version<6 || version>8)return null;
                file.Name();file.Name();
                if(file.Integer(8)!=data.Length)return null;
                int packed=file.Integer(),size=file.Integer(),flags=file.Integer();
                if(size>65536 || packed>data.Length)return null;
                if(version>=7)file.Align();
                int begin=file.pos;
                if((flags&128)!=0)file.pos=data.Length-packed;
                byte[] dir=new byte[size];
                file.Unpack(packed,dir,0,size,flags&63);
                if((flags&128)!=0)file.pos=begin;
                if((flags&512)!=0)file.Align();
                var info=new Bundle(dir){pos=16};
                int blocks=info.Integer(),total=0;
                if(blocks<1 || blocks>256)return null;
                int start=info.pos;
                for(int i=0;i<blocks;i++){
                    total=checked(total+info.Integer());
                    if(total>Limit)return null;
                    info.pos+=6;
                }
                byte[] raw=new byte[total];
                info.pos=start;
                int offset=0;
                for(int i=0;i<blocks;i++){
                    int length=info.Integer(),stored=info.Integer();
                    file.Unpack(stored,raw,offset,length,info.Integer(2)&63);
                    offset+=length;
                }
                int nodes=info.Integer(),meta=0,metaEnd=0,texture=0,bytes=0;
                if(nodes<1 || nodes>32)return null;
                for(int i=0;i<nodes;i++){
                    int at=info.Integer(8),length=info.Integer(8);
                    if(length>total-at)return null;
                    info.Integer();
                    if(info.Name().EndsWith(".resS",StringComparison.OrdinalIgnoreCase)){
                        texture=at;bytes=length;
                    }else{
                        meta=at;metaEnd=at+length;
                    }
                }
                // The Unity 2018 texture header contains consecutive LE
                // width, height, resource size and TextureFormat fields.
                for(int i=meta;i<=metaEnd-72;i+=4){
                    int w=BitConverter.ToInt32(raw,i);
                    if(w<1 || w>1024 || w!=BitConverter.ToInt32(raw,i+4))continue;
                    int fmt=BitConverter.ToInt32(raw,i+12),tiles=(w+3)/4;
                    if(fmt!=10 && fmt!=12 && fmt!=25)continue;
                    int expected=tiles*tiles*(fmt==10?8:16);
                    if(expected!=BitConverter.ToInt32(raw,i+8))continue;
                    int inline=BitConverter.ToInt32(raw,i+68);
                    if(inline==expected && inline<=metaEnd-i-72)return FromBlocks(raw,i+72,fmt,w,w,true);
                    if(inline==0 && expected==bytes)return FromBlocks(raw,texture,fmt,w,w,true);
                }
                return null;
            }

            void Unpack(int packed,byte[] output,int at,int count,int method)
            {
                Check(packed<=data.Length-pos);
                int end=pos+packed;
                if(method==0){
                    Check(count==packed);
                    Array.Copy(data,pos,output,at,count);
                }else if(method==1)new Lzma(data,pos,end).Read(output,at,count);
                else if(method==2 || method==3)Lz4(end,output,at,count);
                else throw new InvalidDataException();
                pos=end;
            }
            int Length(int value,int end)
            {
                if(value==15){
                    int extra;
                    do {Check(pos<end);extra=data[pos++];value+=extra;}while(extra==255);
                }
                return value;
            }
            void Lz4(int end,byte[] output,int start,int count)
            {
                int at=start,last=start+count;
                while(pos<end){
                    int tag=data[pos++];
                    int n=Length(tag>>4,end);
                    Check(n<=end-pos && n<=last-at);
                    Array.Copy(data,pos,output,at,n);
                    pos+=n;at+=n;
                    if(pos==end)break;
                    Check(pos<=end-2);
                    int distance=BitConverter.ToUInt16(data,pos);
                    pos+=2;
                    n=Length(tag&15,end)+4;
                    Check(distance>0 && distance<=at-start && n<=last-at);
                    while(n-->0){output[at]=output[at-distance];at++;}
                }
                Check(at==last);
            }

            // Unity writes raw LZMA1 blocks with lc=3, lp=0, pb=2. The
            // decompressed block is its own dictionary and bounded by Limit.
            sealed class Lzma
            {
                const int IsMatch=0,Rep=48,G0=60,G1=72,G2=84,Short=96,
                          Length=144,RepLength=Length+322,Slot=RepLength+322,
                          Special=Slot+256,Align=Special+114,Literal=Align+16;
                readonly ushort[] probabilities=new ushort[Literal+8*768];
                readonly byte[] source;
                readonly int end;
                int pos;
                uint range=UInt32.MaxValue,code;
                internal Lzma(byte[] data,int start,int last)
                {
                    Check(last-start>=10 && data[start]==0x5d && data[start+5]==0);
                    source=data;pos=start+6;end=last;
                    for(int i=0;i<4;i++)code=(code<<8)|source[pos++];
                    for(int i=0;i<probabilities.Length;i++)probabilities[i]=1024;
                }
                void Normalize()
                {
                    if(range>=1<<24)return;
                    Check(pos<end);
                    range<<=8;code=(code<<8)|source[pos++];
                }
                int Bit(int model)
                {
                    int p=probabilities[model];
                    uint bound=(range>>11)*(uint)p;
                    int bit=code<bound?0:1;
                    if(bit==0){
                        range=bound;
                        p+=(2048-p)>>5;
                    }else{
                        range-=bound;code-=bound;
                        p-=p>>5;
                    }
                    probabilities[model]=(ushort)p;
                    Normalize();
                    return bit;
                }
                int Tree(int model,int width,bool reverse=false)
                {
                    int node=1,result=0;
                    for(int i=0;i<width;i++){
                        int bit=Bit(model+node);
                        node=node*2+bit;
                        if(reverse)result|=bit<<i;
                    }
                    return reverse?result:node-(1<<width);
                }
                int MatchLength(int model,int state)
                {
                    if(Bit(model)==0)return 2+Tree(model+2+state*8,3);
                    if(Bit(model+1)==0)return 10+Tree(model+34+state*8,3);
                    return 18+Tree(model+66,8);
                }
                int Distance(int length)
                {
                    int slot=Tree(Slot+64*Math.Min(length-2,3),6);
                    if(slot<4)return slot+1;
                    int width=(slot>>1)-1;
                    Check(width<=21);
                    int n=(2|(slot&1))<<width;
                    if(slot<14)return n+1+Tree(Special+n-slot-1,width,true);
                    for(int i=width-1;i>=4;i--){
                        range>>=1;
                        if(code>=range){code-=range;n|=1<<i;}
                        Normalize();
                    }
                    return n+1+Tree(Align,4,true);
                }
                internal void Read(byte[] output,int start,int count)
                {
                    int state=0,d0=1,d1=1,d2=1,d3=1,last=start+count;
                    int at=start;
                    while(at<last){
                        int p=(at-start)&3,index=state*4+p;
                        if(Bit(IsMatch+index)==0){
                            int model=Literal+(at==start?0:output[at-1]>>5)*768;
                            int symbol=1;
                            if(state>=7){
                                int match=output[at-d0];
                                while(symbol<256){
                                    int expected=(match>>7)&1;
                                    match<<=1;
                                    int bit=Bit(model+256+(expected<<8)+symbol);
                                    symbol=symbol*2+bit;
                                    if(bit!=expected)break;
                                }
                            }
                            while(symbol<256)symbol=symbol*2+Bit(model+symbol);
                            output[at++]=(byte)symbol;
                            state=state<4?0:state<10?state-3:state-6;
                            continue;
                        }
                        int length=0;
                        if(Bit(Rep+state)==0){
                            length=MatchLength(Length,p);
                            d3=d2;d2=d1;d1=d0;d0=Distance(length);
                            state=state<7?7:10;
                        }else{
                            if(Bit(G0+state)==0){
                                if(Bit(Short+index)==0)length=1;
                            }else{
                                int next;
                                if(Bit(G1+state)==0)next=d1;
                                else{
                                    if(Bit(G2+state)==0)next=d2;
                                    else{next=d3;d3=d2;}
                                    d2=d1;
                                }
                                d1=d0;d0=next;
                            }
                            if(length==1)state=state<7?9:11;
                            else{length=MatchLength(RepLength,p);state=state<7?8:11;}
                        }
                        Check(d0<=at-start && length<=last-at);
                        while(length-->0){output[at]=output[at-d0];at++;}
                    }
                }
            }
        }

        // BC7 bit layout and fixed partitions:
        // https://learn.microsoft.com/windows/win32/direct3d11/bc7-format-mode-reference
        sealed class Bc7
        {
            static readonly int[] Subsets={3,2,3,2,1,1,1,2},ColorBits={4,6,5,7,5,7,7,5},
                AlphaBits={0,0,0,0,6,8,7,5},IndexBits={3,3,2,2,2,2,4,2};
            static readonly int[][] Weights={
                new[]{0,21,43,64},
                new[]{0,9,18,27,37,46,55,64},
                new[]{0,4,9,13,17,21,26,30,34,38,43,47,51,55,60,64}
            };
            // Two bits per pixel name its subset. The anchor masks mark
            // pixels whose index has an implicit high zero bit.
            static readonly uint[] Pairs={
                0x50505050,0x40404040,0x54545454,0x54505040,0x50404000,0x55545450,0x55545040,0x54504000,
                0x50400000,0x55555450,0x55544000,0x54400000,0x55555440,0x55550000,0x55555500,0x55000000,
                0x55150100,0x00004054,0x15010000,0x00405054,0x00004050,0x15050100,0x05010000,0x40505054,
                0x00404050,0x05010100,0x14141414,0x05141450,0x01155440,0x00555500,0x15014054,0x05414150,
                0x44444444,0x55005500,0x11441144,0x05055050,0x05500550,0x11114444,0x41144114,0x44111144,
                0x15055054,0x01055040,0x05041050,0x05455150,0x14414114,0x50050550,0x41411414,0x00141400,
                0x00041504,0x00105410,0x10541000,0x04150400,0x50410514,0x41051450,0x05415014,0x14054150,
                0x41050514,0x41505014,0x40011554,0x54150140,0x50505500,0x00555050,0x15151010,0x54540404,
            };
            static readonly ushort[] PairAnchors={
                0x8001,0x8001,0x8001,0x8001,0x8001,0x8001,0x8001,0x8001,
                0x8001,0x8001,0x8001,0x8001,0x8001,0x8001,0x8001,0x8001,
                0x8001,0x0005,0x0101,0x0005,0x0005,0x0101,0x0101,0x8001,
                0x0005,0x0101,0x0005,0x0005,0x0101,0x0101,0x0005,0x0005,
                0x8001,0x8001,0x0041,0x0101,0x0005,0x0101,0x8001,0x8001,
                0x0005,0x0101,0x0005,0x0005,0x0005,0x8001,0x8001,0x0041,
                0x0041,0x0005,0x0041,0x0101,0x8001,0x8001,0x0005,0x0005,
                0x8001,0x8001,0x8001,0x8001,0x8001,0x0005,0x0005,0x8001,
            };
            static readonly uint[] Triples={
                0xaa685050,0x6a5a5040,0x5a5a4200,0x5450a0a8,0xa5a50000,0xa0a05050,0x5555a0a0,0x5a5a5050,
                0xaa550000,0xaa555500,0xaaaa5500,0x90909090,0x94949494,0xa4a4a4a4,0xa9a59450,0x2a0a4250,
                0xa5945040,0x0a425054,0xa5a5a500,0x55a0a0a0,0xa8a85454,0x6a6a4040,0xa4a45000,0x1a1a0500,
                0x0050a4a4,0xaaa59090,0x14696914,0x69691400,0xa08585a0,0xaa821414,0x50a4a450,0x6a5a0200,
                0xa9a58000,0x5090a0a8,0xa8a09050,0x24242424,0x00aa5500,0x24924924,0x24499224,0x50a50a50,
                0x500aa550,0xaaaa4444,0x66660000,0xa5a0a5a0,0x50a050a0,0x69286928,0x44aaaa44,0x66666600,
                0xaa444444,0x54a854a8,0x95809580,0x96969600,0xa85454a8,0x80959580,0xaa141414,0x96960000,
                0xaaaa1414,0xa05050a0,0xa0a5a5a0,0x96000000,0x40804080,0xa9a8a9a8,0xaaaaaa44,0x2a4a5254,
            };
            static readonly ushort[] TripleAnchors={
                0x8009,0x0109,0x8101,0x8009,0x8101,0x8009,0x8009,0x8101,
                0x8101,0x8101,0x8041,0x8041,0x8041,0x8021,0x8009,0x0109,
                0x8009,0x0109,0x8101,0x8009,0x8009,0x0109,0x8041,0x0501,
                0x0029,0x8101,0x0141,0x0441,0x8101,0x8021,0x8401,0x8101,
                0x8101,0x8009,0x8009,0x0421,0x0441,0x0501,0x0301,0x8401,
                0x8041,0x8009,0x8101,0x8021,0x8009,0x8041,0x8041,0x8101,
                0x8009,0x8009,0x8021,0x8021,0x8021,0x8101,0x8021,0x8401,
                0x8021,0x8401,0x8101,0xa001,0x8009,0x9001,0x8009,0x0109,
            };
            readonly byte[] data;
            readonly int[] points=new int[24],primary=new int[16],rgba=new int[4];
            int cursor;
            internal Bc7(byte[] bytes){data=bytes;}
            int Bits(int count)
            {
                int i=cursor>>3,shift=cursor&7;
                int word=data[i];
                if(shift+count>8)word|=data[i+1]<<8;
                cursor+=count;
                return (word>>shift)&((1<<count)-1);
            }
            internal void Decode(int offset,int[] tile)
            {
                cursor=offset*8;
                int mode=0;
                while(mode<8 && Bits(1)==0)mode++;
                if(mode==8){Array.Clear(tile,0,16);return;}
                int groups=Subsets[mode],pointsCount=2*groups;
                int partition=groups==1?0:Bits(mode==0?4:6);
                uint map=groups==1?0:groups==2?Pairs[partition]:Triples[partition];
                int anchors=groups==1?1:groups==2?PairAnchors[partition]:TripleAnchors[partition];
                int rotation=mode==4 || mode==5?Bits(2):0;
                bool swap=mode==4 && Bits(1)==1;
                int color=ColorBits[mode],alpha=AlphaBits[mode];
                for(int c=0;c<4;c++)
                for(int k=0;k<pointsCount;k++)
                    points[k*4+c]=c==3?(alpha==0?255:Bits(alpha)):Bits(color);
                int extra=-1;
                for(int k=0;k<pointsCount;k++){
                    if(mode==0 || mode==3 || mode==6 || mode==7 || (mode==1 && k%2==0))extra=Bits(1);
                    for(int c=0;c<4;c++){
                        int width=c==3?alpha:color;
                        if(width==0)continue;
                        int v=points[k*4+c];
                        if(extra>=0){width++;v=v*2+extra;}
                        v<<=8-width;
                        points[k*4+c]=v|(v>>width);
                    }
                }
                int bits=IndexBits[mode],second=mode==4?3:mode==5?2:0;
                for(int i=0;i<16;i++)
                    primary[i]=Weights[bits-2][Bits(bits-((anchors>>i)&1))];
                for(int i=0;i<16;i++){
                    int first=primary[i],other=second==0?first:Weights[second-2][Bits(second-(i==0?1:0))];
                    int group=(int)((map>>(i*2))&3)*8;
                    for(int c=0;c<4;c++){
                        int w=((c==3)^swap)?other:first;
                        rgba[c]=(points[group+c]*(64-w)+points[group+4+c]*w+32)>>6;
                    }
                    if(rotation>0){
                        int t=rgba[rotation-1];
                        rgba[rotation-1]=rgba[3];rgba[3]=t;
                    }
                    tile[i]=(rgba[3]<<24)|(rgba[0]<<16)|(rgba[1]<<8)|rgba[2];
                }
            }
        }

        public void Dispose()
        {
            if(Cover!=null) Cover.Dispose();
            Cover=null;
        }
    }
}
