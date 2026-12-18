#pragma once
// Small deterministic TrueType reader for the supplied static TTFs and the
// single-axis, two-master SC reference faces. No platform font engine.
#include <vector>
#include <map>
#include <array>
#include <fstream>
#include <stdexcept>
#include <algorithm>
#include <set>
#include <cmath>
#include <cstdint>
#include <string>
#include <iostream>
#include <numeric>
#include <iterator>
#include <limits>
namespace localtype {
using namespace std;
using U=unsigned;
using Data=vector<unsigned char>;
inline void check(bool ok,const string& s){if(!ok)throw runtime_error(s);}
struct Cursor{
    const Data& d;
    size_t p;
    int u8(){return d.at(p++);}
    int b8(){return int8_t(u8());}
    int u16(){auto a=u8();return (a<<8)|u8();}
    int i16(){return int16_t(u16());}
    U u32(){auto a=U(u16());return (a<<16)|u16();}
};
struct Pt {double x=0,y=0,dx=0,dy=0;bool on=true;};
struct Shape {
    vector<Pt> pts;
    vector<int> ends;
    // Total variation in x and y estimates stroke complexity independently
    // of the number of quadratic curve subdivisions.
    double detail() const {
        double s=0;int k=0;
        for(int end:ends){
            auto last=pts[end];
            for(;k<=end;k++){
                auto n=pts[k];
                s+=abs(n.x-last.x+.55*(n.dx-last.dx))+abs(n.y-last.y+.55*(n.dy-last.dy));
                last=n;
            }
        }
        return s/1000.;
    }
};
struct Reader {
    Data d;map<string,U> offsets;map<U,U> cm;
    U u32(U p)const{return Cursor{d,p}.u32();}
    int u16(U p)const{return Cursor{d,p}.u16();}
    explicit Reader(const string& file){
        ifstream src(file,ios::binary|ios::ate);
        check(bool(src),"Cannot read "+file);
        d.resize(src.tellg());src.seekg(0);src.read((char*)d.data(),d.size());
        for(int i=0;i<u16(4);i++){
            U at=12+i*16;offsets[string((char*)&d.at(at),4)]=u32(at+8);
        }
        U cm0=offsets.at("cmap"), chosen=0;
        for(int i=0;i<u16(cm0+2);i++){
            U q=cm0+u32(cm0+8+8*i);
            if(u16(q)==4&&!chosen)chosen=q;
            if(u16(q)==12){chosen=q;break;}
        }
        check(chosen,"No Unicode cmap");
        if(u16(chosen)==12){
            for(U i=0;i<u32(chosen+12);i++){
                Cursor r{d,chosen+16+i*12};U first=r.u32(),last=r.u32(),glyph=r.u32();
                check(first<=last&&last<=0x10ffff,"Group range");
                for(U j=first;j<=last;j++)cm[j]=glyph++;
            }
        }else{
            int n=u16(chosen+6)/2;
            for(int i=0;i<n;i++){
                U e=chosen+14+2*i, s=e+2*n+2, b=s+2*n, p=b+2*n;
                U lo=u16(s),hi=u16(e),delta=u16(b),off=u16(p);
                for(U j=lo;j<=hi&&j!=0xffff;j++){
                    U id=off?u16(p+off+2*(j-lo)):j;
                    if(!off||id) cm[j]=(id+delta)&65535;
                }
            }
        }
    }
    static vector<int> deltas(Cursor& r,int count){
        vector<int> a;
        while(int(a.size())<count){
            int opt=r.u8(),n=(opt&63)+1;
            check(int(a.size())+n<=count,"Tuple delta length");
            while(n--)a.push_back((opt&128)?0:(opt&64)?r.i16():r.b8());
        }
        return a;
    }
    static double interp(double a,double b,double v,double da,double db){
        if(a==b)return da==db?da:0;
        double t=clamp((v-a)/(b-a),0.,1.);
        return da+t*(db-da);
    }
    void vary(Shape& sh,U id)const {
        const U g=offsets.at("gvar");
        check(u16(g+4)==1 && u16(g+14)==1,"Variable font format");
        U seq=g+u32(g+16), at=seq+u32(g+20+4*id);
        if(at==seq+u32(g+24+4*id))return;
        check(u16(at)==0x8001 && u16(at+6)==0 && u16(g+u32(g+8))==16384,"Unsupported variation master");
        Cursor r{d,at+U(u16(at+2))};
        int n=r.u8();if(n&128)n=(n&127)*256+r.u8();
        const int count=int(sh.pts.size());
        vector<int> touched;
        int j=0;
        while(int(touched.size())<n){
            int op=r.u8(),k=(op&127)+1;
            while(k--){
                j+=(op&128)?r.u16():r.u8();
                touched.push_back(j);
            }
        }
        if(!n){n=count+4;touched.resize(n);iota(touched.begin(),touched.end(),0);}
        auto dx=deltas(r,n),dy=deltas(r,n);
        vector<bool> known(count);
        for(int i=0;i<n;i++)if(touched[i]<count){
            int ix=touched[i];known[ix]=true;
            sh.pts[ix].dx=dx[i];sh.pts[ix].dy=dy[i];
        }
        if(n==count+4)return;
        int lo=0;
        for(int end:sh.ends){
            int first=lo;
            while(first<=end&&!known[first])first++;
            if(first<=end){
                auto next=[lo,end](int t){return t==end?lo:t+1;};
                int a=first;
                do{
                    int b=next(a);while(!known[b])b=next(b);
                    auto A=sh.pts[a],B=sh.pts[b];
                    for(int h=next(a);h!=b;h=next(h)){
                        auto& z=sh.pts[h];
                        z.dx=interp(A.x,B.x,z.x,A.dx,B.dx);z.dy=interp(A.y,B.y,z.y,A.dy,B.dy);
                    }
                    a=b;
                }while(a!=first);
            }
            lo=end+1;
        }
    }
    Shape glyph(U cp)const{
        U id=cm.at(cp);U loca=offsets.at("loca")+4*id;
        check(u16(offsets.at("head")+50)==1 && u16(offsets.at("head")+18)==1000,"Expected reference design grid");
        Shape sh;
        if(u32(loca)==u32(loca+4))return sh;
        Cursor r{d,offsets.at("glyf")+u32(loca)};
        int contours=r.i16();r.p+=8;
        check(contours>0&&contours<2000,"Unexpected component U+"+to_string(cp));
        for(int i=0;i<contours;i++)sh.ends.push_back(r.u16());
        int n=sh.ends.back()+1;
        int instructions=r.u16();r.p+=instructions;
        vector<int> flags;
        while(int(flags.size())<n){
            int f=r.u8();flags.insert(flags.end(),f&8?1+r.u8():1,f);
        }
        sh.pts.resize(n);
        for(int axis=0;axis<2;axis++){
            int pos=0;
            for(int i=0;i<n;i++){
                bool shortCoord=flags[i]&(2<<axis),same=flags[i]&(16<<axis);
                pos+=shortCoord ? r.u8()*(same?1:-1):same?0:r.i16();
                (axis?sh.pts[i].y:sh.pts[i].x)=pos;sh.pts[i].on=(flags[i]&1)!=0;
            }
        }
        vary(sh,id);return sh;
    }
};
}
