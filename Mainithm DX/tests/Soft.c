/* Headless D3D9 test double for the exact two fixed-function operations
   used by Surface.c. Execute the production upload, quad and state paths. */
#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d9.h>
typedef unsigned int U;
extern void dropSurface(void);
extern void compose(void*,volatile U*,U);
static IDirect3DDevice9Vtbl ops;
static IDirect3DSurface9Vtbl backOps;
static IDirect3DTexture9Vtbl texOps;
static IDirect3DStateBlock9Vtbl stateOps;
static IDirect3DDevice9 device={&ops};
static IDirect3DSurface9 back={&backOps};
static IDirect3DTexture9 texture={&texOps};
static IDirect3DStateBlock9 state={&stateOps};
static U width,height,buffer[1024*1024],*out;
static int blend,stage,restored;
#define METHOD(name,...) static HRESULT WINAPI name(__VA_ARGS__)
#define DEV IDirect3DDevice9 *self
static ULONG WINAPI releaseBack(IDirect3DSurface9 *s){return 1;}
static ULONG WINAPI releaseTex(IDirect3DTexture9 *s){return 1;}
static ULONG WINAPI releaseState(IDirect3DStateBlock9 *s){return 1;}
METHOD(capture,IDirect3DStateBlock9 *s){return 0;}
METHOD(apply,IDirect3DStateBlock9 *s){restored++;blend=0;return 0;}
METHOD(getState,DEV,D3DSTATEBLOCKTYPE type,IDirect3DStateBlock9 **s){*s=&state;return 0;}
METHOD(getBack,DEV,UINT i,UINT j,D3DBACKBUFFER_TYPE type,IDirect3DSurface9 **s){*s=&back;return 0;}
METHOD(getTarget,DEV,DWORD i,IDirect3DSurface9 **s){*s=&back;return 0;}
METHOD(desc,IDirect3DSurface9 *s,D3DSURFACE_DESC *d){d->Width=width;d->Height=height;return 0;}
METHOD(makeTex,DEV,UINT w,UINT h,UINT n,DWORD flags,D3DFORMAT fmt,D3DPOOL pool,IDirect3DTexture9 **t,HANDLE *handle){
    if(w!=1024 || h!=1024 || fmt!=D3DFMT_A8R8G8B8)return E_FAIL;
    *t=&texture;return 0;
}
METHOD(lock,IDirect3DTexture9 *s,UINT i,D3DLOCKED_RECT *r,const RECT *area,DWORD flags){
    r->pBits=buffer;r->Pitch=4096;return 0;
}
METHOD(unlock,IDirect3DTexture9 *s,UINT i){return 0;}
METHOD(view,DEV,const D3DVIEWPORT9 *v){return 0;}
METHOD(ps,DEV,IDirect3DPixelShader9 *p){return 0;}
METHOD(vs,DEV,IDirect3DVertexShader9 *p){return 0;}
METHOD(fvf,DEV,DWORD x){return 0;}
METHOD(freq,DEV,UINT i,UINT f){return 0;}
METHOD(rs,DEV,D3DRENDERSTATETYPE i,DWORD val){if(i==D3DRS_ALPHABLENDENABLE)blend=val;return 0;}
METHOD(ss,DEV,DWORD i,D3DSAMPLERSTATETYPE type,DWORD val){return 0;}
METHOD(ts,DEV,DWORD i,D3DTEXTURESTAGESTATETYPE type,DWORD val){
    if(!i && type==D3DTSS_COLOROP)stage=val;
    return 0;
}
METHOD(setTex,DEV,DWORD i,IDirect3DBaseTexture9 *t){return 0;}
typedef struct {float x,y,z,rhw;U color;float u,v;} Point;
METHOD(draw,DEV,D3DPRIMITIVETYPE type,UINT n,const void *data,UINT stride){
    const Point *p=data;
    if(!blend || n!=2 || type!=D3DPT_TRIANGLESTRIP || stride!=sizeof(Point))return E_FAIL;
    int l=(int)(p[0].x+1),top=(int)(p[0].y+1),r=(int)(p[3].x+1),b=(int)(p[3].y+1);
    if(r<=l || b<=top)return E_FAIL;
    U tw=(U)(p[3].u*1024),ty=(U)(p[0].v*1024),th=(U)(p[3].v*1024)-ty;
    for(int y=top;y<b;y++)for(int x=l;x<r;x++){
        if((U)x>=width || (U)y>=height)continue;
        U src=stage==D3DTOP_MODULATE?buffer[1024*(ty+(y-top)*th/(b-top))+(x-l)*tw/(r-l)]:p[0].color;
        if(stage!=D3DTOP_MODULATE && p[0].color!=p[2].color && b>top){
            int a0=p[0].color>>24,a1=p[2].color>>24;
            src=(src&0xffffff)|((U)(a0+(a1-a0)*(y-top)/(b-top))<<24);
        }
        U *dst=&out[width*y+x],a=src>>24,c=0xff000000;
        for(int k=0;k<24;k+=8)c|=((((src>>k)&255)*a+((*dst>>k)&255)*(255-a))/255)<<k;
        *dst=c;
    }
    return 0;
}
__declspec(dllexport) int software(volatile U *data,U now,U *pixels,U w,U h){
    ops.CreateStateBlock=getState;ops.GetBackBuffer=getBack;ops.GetRenderTarget=getTarget;
    ops.CreateTexture=makeTex;ops.SetViewport=view;ops.SetPixelShader=ps;ops.SetVertexShader=vs;
    ops.SetFVF=fvf;ops.SetStreamSourceFreq=freq;ops.SetRenderState=rs;ops.SetSamplerState=ss;
    ops.SetTextureStageState=ts;ops.SetTexture=setTex;ops.DrawPrimitiveUP=draw;
    texOps.LockRect=lock;texOps.UnlockRect=unlock;texOps.Release=releaseTex;
    backOps.GetDesc=desc;backOps.Release=releaseBack;
    stateOps.Apply=apply;stateOps.Capture=capture;stateOps.Release=releaseState;
    width=w;height=h;out=pixels;restored=0;
    for(U i=0;i<w*h;i++)pixels[i]=0xfffef1bc;
    compose(&device,data,now);
    if(blend || (data[35]==4 && !restored))return -6;
    return 1;
}

