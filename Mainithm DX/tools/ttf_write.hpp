#pragma once
// Static TrueType writer for the three reconstructed Mainithm masters.
// All sfnt numbers are big endian. Original GIDs and glyf bytes are retained.
#include <algorithm>
#include <cstdint>
#include <fstream>
#include <map>
#include <stdexcept>
#include <string>
#include <vector>

namespace sc {
using Bytes = std::vector<unsigned char>;
struct Addition { Bytes glyf; unsigned short advance; short lsb; };

namespace ttf_detail {
using U = std::uint32_t;
using I = std::int32_t;
using Size = std::size_t;
using Mapping = std::map<unsigned, unsigned>;
using Tables = std::map<std::string, Bytes>;

inline void require(bool ok, const std::string& what) {
    if (!ok) throw std::runtime_error("Mainithm TTF: " + what);
}
inline U u16(const Bytes& b, Size p) {
    return U(b.at(p))*256u + b.at(p+1);
}
inline I s16(const Bytes& b, Size p) {
    I v=I(u16(b,p)); return v>=32768 ? v-65536 : v;
}
inline U u32(const Bytes& b, Size p) {
    return (u16(b,p)<<16) | u16(b,p+2);
}
inline void set16(Bytes& b, Size p, U n) {
    b.at(p)=static_cast<unsigned char>(n>>8);
    b.at(p+1)=static_cast<unsigned char>(n);
}
inline void set32(Bytes& b, Size p, U n) {
    set16(b,p,n>>16);set16(b,p+2,n);
}
inline void word(Bytes& b, U n) {
    const Size p=b.size();b.resize(p+2);set16(b,p,n);
}
inline void dword(Bytes& b, U n) {
    word(b,n>>16);word(b,n);
}
inline void append(Bytes& b, const Bytes& payload) {
    b.insert(b.end(),payload.begin(),payload.end());
}
inline void pad(Bytes& b) {while (b.size()%4) b.push_back(0);}
inline U sum(const Bytes& b) {
    U s=0;
    for (Size i=0;i<b.size();i++) s+=U(b[i])<<(24u-8u*U(i%4));
    return s;
}
inline void searchParams(Bytes& b, U count, U stride) {
    U power=1,log=0;
    while (power*2<=count) {power*=2;log++;}
    word(b,power*stride);word(b,log);word(b,(count-power)*stride);
}

inline Tables readMaster(const std::string& path) {
    std::ifstream in(path,std::ios::binary|std::ios::ate);
    require(bool(in),"cannot open "+path);
    const auto length=in.tellg();
    require(length>=12 && length<128*1024*1024,"invalid sfnt length");
    Bytes buf(static_cast<Size>(length));
    in.seekg(0);in.read(reinterpret_cast<char*>(buf.data()),std::streamsize(buf.size()));
    require(bool(in) && u32(buf,0)==0x10000,"expected a static TrueType font");
    Tables t;
    for (U i=0;i<u16(buf,4);i++) {
        Size p=12+16*i,offset=u32(buf,p+8),n=u32(buf,p+12);
        require(offset<=buf.size() && n<=buf.size()-offset,"invalid table extent");
        std::string tag(buf.begin()+p,buf.begin()+p+4);
        t[tag]=Bytes(buf.begin()+offset,buf.begin()+offset+n);
    }
    require(u32(t.at("post"),0)==0x30000 && u32(t.at("maxp"),0)==0x10000,
        "expected unlabelled static TrueType outlines");
    t.erase("DSIG");
    return t;
}

inline Mapping readCmap(const Bytes& cmap,U count) {
    Mapping result;
    for (U i=0;i<u16(cmap,2);i++) {
        Size rec=4+i*8,base=u32(cmap,rec+4);
        U platform=u16(cmap,rec),encoding=u16(cmap,rec+2);
        if (platform!=0 && !(platform==3 && (encoding==1 || encoding==10))) continue;
        U format=u16(cmap,base);
        if (format==4) {
            U n=u16(cmap,base+6)/2;
            for (U j=0;j<n;j++) {
                const Size end=base+14+2*j,start=end+2*n+2,delta=start+2*n,range=delta+2*n;
                const U last=u16(cmap,end),first=u16(cmap,start),add=u16(cmap,delta),off=u16(cmap,range);
                for (U c=first;c<=last && c<65535;c++) {
                    U value=off ? u16(cmap,range+off+2*(c-first)) : c;
                    if (off && !value) continue;
                    U gid=(value+add)&65535u;
                    require(gid<count,"out-of-range source glyph");
                    if (gid) result[c]=gid;
                }
            }
        } else if (format==12) {
            for (U j=0;j<u32(cmap,base+12);j++) {
                Size pos=base+16+12*j;
                U a=u32(cmap,pos),z=u32(cmap,pos+4),id=u32(cmap,pos+8);
                require(a<=z && z<=0x10ffff && id<count && z-a<count-id,"invalid format 12 range");
                for (U c=a;c<=z;c++,id++) if (id) result[c]=id;
            }
        }
    }
    require(!result.empty(),"no Unicode cmap");
    return result;
}

struct Group { U first,last,id; };
inline Bytes makeCmap(const Mapping& map) {
    // Format 12 is complete, including supplementary Han. In format 4,
    // compact adjacent BMP runs either as deltas or an explicit ID array.
    std::vector<Group> full;
    for (const auto& pair:map) {
        U c=pair.first,id=pair.second;
        if (!full.empty() && full.back().last+1==c &&
            full.back().id+c-full.back().first==id) full.back().last=c;
        else full.push_back({c,c,id});
    }
    Bytes f12;
    word(f12,12);word(f12,0);dword(f12,16+12*U(full.size()));dword(f12,0);dword(f12,U(full.size()));
    for (auto g:full) {dword(f12,g.first);dword(f12,g.last);dword(f12,g.id);}
    std::vector<Group> seg;
    for (auto g:full) {
        if (g.first>=65535) break;
        if (g.last>65534) g.last=65534;
        // A long sequential range costs only 8 bytes on its own.
        if (g.last-g.first<8 && !seg.empty() && !seg.back().id && seg.back().last+1==g.first)
            seg.back().last=g.last;
        else seg.push_back({g.first,g.last,g.last-g.first<8 ? 0u : g.id});
    }
    seg.push_back({65535,65535,0});
    Bytes f4,extra;
    U n=U(seg.size());
    word(f4,4);word(f4,0);word(f4,0);word(f4,n*2);searchParams(f4,n,2);
    for (auto g:seg) word(f4,g.last);
    word(f4,0);
    for (auto g:seg) word(f4,g.first);
    for (auto g:seg) word(f4,g.first==65535 ? 1 : g.id ? g.id-g.first : 0);
    for (U i=0;i<n;i++) {
        auto g=seg[i];
        if (g.id || g.first==65535) {word(f4,0);continue;}
        word(f4,2*(n-i)+U(extra.size()));
        for (U c=g.first;c<=g.last;c++) word(extra,map.at(c));
    }
    append(f4,extra);
    require(f4.size()<=65535,"BMP cmap overflow");
    set16(f4,2,U(f4.size()));
    Bytes cm;
    word(cm,0);word(cm,4);
    U off4=36,off12=off4+U(f4.size());
    word(cm,0);word(cm,3);dword(cm,off4);
    word(cm,0);word(cm,4);dword(cm,off12);
    word(cm,3);word(cm,1);dword(cm,off4);
    word(cm,3);word(cm,10);dword(cm,off12);
    append(cm,f4);append(cm,f12);
    return cm;
}

inline Bytes makeNames(const std::string& family) {
    std::string ps;
    for (unsigned char c:family) {
        require(c>=32 && c<=126,"family must be ASCII");
        if (c!=' ') ps.push_back(char(c));
    }
    ps+="-Regular";
    require(!family.empty() && family.size()<=31 && ps.size()<=63,"invalid family length");
    std::map<U,std::string> names={
        {0,"Original game glyphs remain the property of their respective owners. Additional outlines: "
           "Noto Sans SC Copyright 2014-2021 Adobe (http://www.adobe.com/), with Reserved Font Name 'Source'. "
           "Noto Serif SC Copyright 2017-2023 Adobe (http://www.adobe.com/)."},
        {1,family},{2,"Regular"},{3,"1.100;MNTH;"+ps},{4,family},{5,"Version 1.100"},{6,ps},
        {10,"Mainithm Simplified Chinese edition. Original glyphs and metrics preserved. "
            "Added Chinese outlines adapted from Noto Sans SC and Noto Serif SC with per-face optical fitting."},
        {13,"Additional Noto Sans SC and Noto Serif SC outlines are licensed under the SIL Open Font License, Version 1.1. "
            "Rights to the original cabinet glyphs remain with their respective owners."},
        {14,"https://openfontlicense.org/"}
    };
    Bytes b,text;
    word(b,0);word(b,2*U(names.size()));word(b,6+24*U(names.size()));
    for (U platform:{1u,3u}) for (auto& entry:names) {
        word(b,platform);word(b,platform==3);word(b,platform==3 ? 0x409 : 0);word(b,entry.first);
        word(b,U(entry.second.size())*(platform==3 ? 2u : 1u));word(b,U(text.size()));
        for (unsigned char c:entry.second) {
            if (platform==3) text.push_back(0);
            text.push_back(c);
        }
    }
    append(b,text);
    return b;
}

inline void save(Tables& t,const std::string& path) {
    Bytes out;
    U n=U(t.size());
    dword(out,0x10000);word(out,n);searchParams(out,n,16);
    out.resize(12+16*n);
    Size rec=12,head=0;
    set32(t.at("head"),8,0);
    for (auto& table:t) {
        const auto& tag=table.first;
        const auto& data=table.second;
        if (tag=="head") head=out.size();
        std::copy(tag.begin(),tag.end(),out.begin()+rec);
        set32(out,rec+4,sum(data));set32(out,rec+8,U(out.size()));set32(out,rec+12,U(data.size()));
        rec+=16;append(out,data);pad(out);
    }
    set32(out,head+8,0xB1B0AFBAu-sum(out));
    require(sum(out)==0xB1B0AFBAu,"whole-font checksum mismatch");
    std::ofstream stream(path,std::ios::binary|std::ios::trunc);
    require(bool(stream),"cannot create "+path);
    stream.write(reinterpret_cast<const char*>(out.data()),std::streamsize(out.size()));
    stream.close();require(bool(stream),"font write failed");
}

inline void build(const std::string& src,const std::string& dest,const std::string& family,
                  const std::map<unsigned,Addition>& added) {
    require(src!=dest,"refusing to replace source");
    auto t=readMaster(src);
    auto& head=t.at("head");auto& hhea=t.at("hhea");auto& maxp=t.at("maxp");
    auto& data=t.at("glyf");auto& os=t.at("OS/2");auto& hmtx=t.at("hmtx");
    const auto& loc=t.at("loca");
    U count=u16(maxp,4),metrics=u16(hhea,34);
    require(metrics && metrics<=count && os.size()>=86,"invalid metrics");
    auto mapping=readCmap(t.at("cmap"),count);
    Bytes offsets,widths;
    bool longLoc=u16(head,50)!=0;
    U end=0;
    for (U i=0;i<=count;i++) {
        U next=longLoc ? u32(loc,4*i) : u16(loc,2*i)*2;
        require(next>=end && next<=data.size(),"bad source loca");end=next;
        if (i==count) break;
        dword(offsets,next);
        word(widths,u16(hmtx,4*(i<metrics ? i : metrics-1)));
        word(widths,u16(hmtx,i<metrics ? 4*i+2 : 4*metrics+2*(i-metrics)));
    }
    data.resize(end);
    for (const auto& pair:added) {
        U c=pair.first;
        if (mapping.count(c)) continue;
        require(c<=0x10ffff && c!=65535 && (c<0xd800 || c>0xdfff),"invalid Unicode scalar");
        require(count<65535,"glyph limit");
        auto& item=pair.second;
        auto& g=item.glyf;
        require(g.size()>=12 && s16(g,0)>0,"expected a nonempty simple glyph");
        U contours=u16(g,0),points=u16(g,8+contours*2)+1;
        require(points<65536,"glyph point limit");
        pad(data);dword(offsets,U(data.size()));append(data,g);
        mapping[c]=count++;
        word(widths,item.advance);word(widths,item.lsb);
        if (points>u16(maxp,6)) set16(maxp,6,points);
        if (contours>u16(maxp,8)) set16(maxp,8,contours);
        for (U i=0;i<4;i++) {
            I x=s16(g,2+2*i),current=s16(head,36+2*i);
            if (i<2 ? x<current : x>current) set16(head,36+2*i,U(x));
        }
        I extent=I(item.lsb)+s16(g,6)-s16(g,2),right=I(item.advance)-extent;
        if (item.advance>u16(hhea,10)) set16(hhea,10,item.advance);
        if (item.lsb<s16(hhea,12)) set16(hhea,12,U(item.lsb));
        if (right<s16(hhea,14)) set16(hhea,14,U(right));
        if (extent>s16(hhea,16)) set16(hhea,16,U(extent));
    }
    pad(data);dword(offsets,U(data.size()));
    t.at("loca").swap(offsets);hmtx.swap(widths);
    set16(maxp,4,count);set16(hhea,34,count);set16(head,50,1);
    set32(head,4,72090); // 1.100 in fixed 16.16
    set16(os,64,mapping.begin()->first);
    U highest=mapping.rbegin()->first;
    set16(os,66,highest>65535 ? 65535 : highest);
    if (s16(head,42)>I(u16(os,74))) set16(os,74,U(s16(head,42)));
    if (-s16(head,38)>I(u16(os,76))) set16(os,76,U(-s16(head,38)));
    U unicode2=u32(os,46)|(1u<<(59-32));
    if (highest>65535) unicode2|=1u<<(57-32);
    set32(os,46,unicode2);
    set32(os,78,u32(os,78)|(1u<<18)); // CP936, simplified Chinese
    t.at("cmap")=makeCmap(mapping);
    t.at("name")=makeNames(family);
    save(t,dest);
}
} // namespace ttf_detail

inline void writeFont(const std::string& originalFile,const std::string& targetFile,
                      const std::string& family,const std::map<unsigned, Addition>& added) {
    ttf_detail::build(originalFile,targetFile,family,added);
}
} // namespace sc
