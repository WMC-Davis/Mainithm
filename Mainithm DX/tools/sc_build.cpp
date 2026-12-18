// Offline static font generation. Run in mods with the original TTFs in
// ../../Mainithm-Fonts/. Profiles measured with fit_sc.py on 768 shared forms.
#include "sc_outline.hpp"
#include "ttf_write.hpp"
#include <codecvt>
#include <locale>
namespace localtype {
using Knots=array<double,5>;
struct Face {
    string file,slug,family;
    Knots w,sx,sy;
    double cx,cy,radius,grow;
};
const Face faces[]={
    {"maimai-MaruDB","MaiMaru","Mainithm Mai Maru DB SC",
     {618.22,651.03,681.62,718.64,743.4},{.9619,.95283,.9524,.9517,.9439},{.9615,.9524,.9524,.9524,.9524},0,-4.46,88,0},
    {"maimai-NewRodinEB","MaiNewRodin","Mainithm Mai NewRodin EB SC",
     {900,900,900,900,900},{1,1,.9907,.9907,.9907},{1,1,1,1,1},0,0,0,4.5},
    {"CHUNITHM-KakuDB","ChuKaku","Mainithm Chu Kaku DB SC",
     {564.75,587.72,602.38,613.68,634.58},{1.0099,1,1,1,1},{1.0096,1.0095,1.0095,1.0095,1},4.464,0,0,0}
};
template<size_t N> double fit(const array<double,N>& knots,const array<double,N>& y,double t){
    for(size_t i=1;i<N;i++)
        if(t<=knots[i])return Reader::interp(knots[i-1],knots[i],t,y[i-1],y[i]);
    return y.back();
}
void put16(Data& d,int a){d.push_back((a>>8)&255);d.push_back(a&255);}
int delta(Data& d,int q,int axis){
    if(!q)return 16<<axis;
    if(abs(q)<=255){d.push_back(abs(q));return (q>0?18:2)<<axis;}
    put16(d,q);return 0;
}
sc::Addition encode(const Shape& s){
    int x0=32767,y0=32767,x1=-32768,y1=-32768,px=0,py=0;
    Data glyph,flags,dx,dy;
    for(auto& p:s.pts){
        int x=lround(p.x),y=lround(p.y);
        x0=min(x0,x);x1=max(x1,x);y0=min(y0,y);y1=max(y1,y);
        flags.push_back((p.on?1:0)|delta(dx,x-px,0)|delta(dy,y-py,1));
        px=x;py=y;
    }
    // OVERLAP_SIMPLE preserves ink at intersections of overlapping strokes.
    flags.at(0)|=0x40;
    put16(glyph,int(s.ends.size()));
    for(int a:{x0,y0,x1,y1})put16(glyph,a);
    for(int a:s.ends)put16(glyph,a);
    put16(glyph,0);
    for(auto d:{&flags,&dx,&dy})glyph.insert(glyph.end(),d->begin(),d->end());
    return {move(glyph),2048,short(x0)};
}
Shape style(Shape s,bool rare,const Knots& knots,const Face& f){
    const double rank=s.detail(),sx=fit(knots,f.sx,rank),sy=fit(knots,f.sy,rank);
    double w=fit(knots,f.w,rank)+(f.radius?21:0);
    // Normalised wght remapping measured from each local variable master.
    double amt=rare?fit<7>({200,300,400,500,600,700,900},{0,.09497,.21002,.35998,.51001,.72998,1},w+35):
                    fit<7>({100,300,350,400,500,700,900},{0,.159973,.320007,.390015,.559998,.780029,1},w);
    for(auto& p:s.pts){
        p.x=((p.x+amt*p.dx-500)*sx+500+f.cx)*2.048;
        p.y=((p.y+amt*p.dy-380)*sy+380+f.cy)*2.048;
    }
    if(!f.grow&&!f.radius)return s;
    Shape out;int start=0;
    for(int end:s.ends){
        for(int i=start;i<=end;i++){
            auto p=s.pts[i],a=s.pts[i==start?end:i-1],b=s.pts[i==end?start:i+1];
            double u=p.x-a.x,v=p.y-a.y,m=b.x-p.x,n=b.y-p.y;
            double l=hypot(u,v),r=hypot(m,n);
            if(l>1&&r>1){
                u/=l;v/=l;m/=r;n/=r;
                double dot=u*m+v*n;
                if(f.grow&&dot>-.85){
                    double amt=f.grow/max(.72,1+dot);
                    p.x-=(v+n)*amt;p.y+=(u+m)*amt;
                }
                if(f.radius&&p.on&&dot<.93&&dot>-.96){
                    // Round exposed caps much more than inside corners.
                    double d=min({.48*l,.48*r,f.radius*(u*n-v*m<0?1:.15)*sqrt((1-dot)/(1+dot))});
                    if(d>2){
                        out.pts.push_back({p.x-u*d,p.y-v*d});
                        p.on=false;out.pts.push_back(p);
                        out.pts.push_back({p.x+m*d,p.y+n*d});
                        continue;
                    }
                }
            }
            out.pts.push_back(p);
        }
        out.ends.push_back(int(out.pts.size())-1);start=end+1;
    }
    return out;
}
void run(){
    const Reader sans("C:/Windows/Fonts/NotoSansSC-VF.ttf"),rare("C:/Windows/Fonts/NotoSerifSC-VF.ttf");
    set<U> want={0x32f0,0x2934,216,248};
    for(U cp=0x3400;cp<=0x9fff;cp++)if(cp<=0x4dbf||cp>=0x4e00)want.insert(cp);
    for(auto [cp,id]:sans.cm)
        if((cp>=0x20000&&cp<=0x323af)||(cp>=0x3000&&cp<=0x303f)||(cp>=0xff01&&cp<=0xff60))want.insert(cp);
    ifstream tracks("songs.tsv");check(bool(tracks),"Missing catalogue");
    wstring_convert<codecvt_utf8<char32_t>,char32_t> utf8;
    for(string line;getline(tracks,line);){
        for(U cp:utf8.from_bytes(line.substr(0,line.find('\t'))))if(sans.cm.count(cp))want.insert(cp);
    }
    for(auto& f:faces){
        string input="../../Mainithm-Fonts/"+f.file+".ttf";
        Reader original(input);
        vector<double> lens;int i=0;
        for(auto [cp,id]:original.cm)if(cp>=0x4e00&&cp<0xa000&&sans.cm.count(cp)&&i++%7==0)
            lens.push_back(sans.glyph(cp).detail());
        sort(lens.begin(),lens.end());
        Knots knots;
        for(size_t j=0;j<knots.size();j++)knots[j]=lens.at(lround((.1+.2*j)*(lens.size()-1)));
        map<U,sc::Addition> added;
        for(U cp:want)if(!original.cm.count(cp)){
            try {
                bool extra=!sans.cm.count(cp);
                Shape sh=(extra?rare:sans).glyph(cp);
                if(sh.pts.empty()&&cp==0x3000)continue;
                check(!sh.pts.empty(),"Empty glyph");
                added[cp]=encode(style(move(sh),extra,knots,f));
            } catch(...){cerr<<f.slug<<" U+"<<hex<<cp<<dec<<" ";throw;}
        }
        sc::writeFont(input,"fonts/Mainithm-"+f.slug+"-SC.ttf",f.family,added);
        cout<<f.slug<<" original "<<original.cm.size()<<" + "<<added.size()<<" = "<<original.cm.size()+added.size()<<endl;
    }
}
}
int main(){
    try {localtype::run();return 0;}
    catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}

