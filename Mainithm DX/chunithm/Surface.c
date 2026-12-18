/* Final-frame composition inside MATE's D3D9 scene. No separate HWND.
   All resource ownership stays on the game's rendering thread. */
#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d9.h>
typedef unsigned int U;
typedef struct { float x,y,z,rhw; U color; float u,v; } Vertex;
enum { MODE=32, POS, FRAME, STATUS, SEQ, WIDTH, HEIGHT, PAINT, SONG_ID, DRAW_ID, DRAW_TIME, SLIDE_FROM, SLIDE_TO, SLIDE_AT, NATIVE_BAR, ART_X, ART_Y, ART_SCALE, PIXELS=64 };
static IDirect3DTexture9 *tex;
static IDirect3DDevice9 *owner;
static U serial,entered,prior;
static LARGE_INTEGER startCounter,frequency;
static U startTick;
void motionStart(U tick){
    if(!frequency.QuadPart) QueryPerformanceFrequency(&frequency);
    if(QueryPerformanceCounter(&startCounter)) startTick=tick;
}
/* Six frames on MATE's 60 Hz selection timeline. Sample at render rate,
   even on 120 Hz cabs. The launcher never interpolates the positions. */
static float phase(U tick,U now){
    LARGE_INTEGER current;
    float k=(now-tick)*.01f;
    if(tick==startTick && frequency.QuadPart>0 && QueryPerformanceCounter(&current))
        k=(float)(current.QuadPart-startCounter.QuadPart)*10.f/(float)frequency.QuadPart;
    if(k<0.f) return 0.f;
    if(k>1.f) return 1.f;
    return k;
}
static float offset(int slot){
    if(slot==4) return 0;
    return slot<4 ? -428.f-(3-slot)*310.f:428.f+(slot-5)*310.f;
}
static int place(volatile U *b,U t,float *x,float *y,float *scale){
    int from=b[POS],to=from;
    U tick=b[SLIDE_AT];
    float k=0;
    if(tick && t-tick<380){
        from=b[SLIDE_FROM];to=b[SLIDE_TO];k=phase(tick,t);
    }
    if(from<0 || from>6 || to<0 || to>6 || from-to>1 || to-from>1) return 0;
    float f=k*k*(3.f-2.f*k);
    float center=(from==4?1.f-f:0.f)+(to==4?f:0.f);
    float dx=offset(to)-offset(from);
    /* Shift track tangents are expressed per keyframe. */
    float motion=dx>0.f ? 6.f*k*(1.f-k)*(7.569f*(1.f-k)-1.288f*k)
                        : dx<0.f ? -2.694f*k*(1.f-k)*(1.f-2.f*k):0.f;
    *x=960.f+offset(from)+dx*f+motion;
    *y=667.8f-26.8f*center;
    *scale=.709f+.293f*center;
    return 1;
}
void dropSurface(void){
    if(tex) IDirect3DTexture9_Release(tex);
    tex=0;owner=0;serial=0;prior=0;
}
static int upload(IDirect3DDevice9 *d,volatile U *b,U seq,U w,U h){
    if(owner!=d) dropSurface();
    if(tex && serial==seq) return 1;
    if(!tex){
        if(FAILED(IDirect3DDevice9_CreateTexture(d,1024,1024,1,0,D3DFMT_A8R8G8B8,
                     D3DPOOL_MANAGED,&tex,0))) return 0;
        owner=d;
    }
    D3DLOCKED_RECT lock;
    RECT rect={0,0,(LONG)w,(LONG)h};
    if(FAILED(IDirect3DTexture9_LockRect(tex,0,&lock,&rect,0))) return 0;
    for(U y=0;y<h;y++){
        U *dst=(U*)((char*)lock.pBits+y*lock.Pitch);
        volatile U *src=b+PIXELS+y*w;
        for(U x=0;x<w;x++) dst[x]=src[x];
    }
    if(FAILED(IDirect3DTexture9_UnlockRect(tex,0)) || b[SEQ]!=seq) {serial=0;return 0;}
    serial=seq;
    return 1;
}
static HRESULT quad(IDirect3DDevice9 *d,float x,float y,float w,float h,U c,float u,float v,float top){
    x-=.5f;y-=.5f;
    Vertex q[4]={{x,y,0,1,c,0,top},{x+w,y,0,1,c,u,top},{x,y+h,0,1,c,0,v},{x+w,y+h,0,1,c,u,v}};
    return IDirect3DDevice9_DrawPrimitiveUP(d,D3DPT_TRIANGLESTRIP,2,q,sizeof(Vertex));
}
#define RS(a,b) IDirect3DDevice9_SetRenderState(d,D3DRS_##a,b)
#define TS(a,b) IDirect3DDevice9_SetTextureStageState(d,0,D3DTSS_##a,b)
#define SS(a,b) IDirect3DDevice9_SetSamplerState(d,0,D3DSAMP_##a,b)
static int paint(IDirect3DDevice9 *d,volatile U *b,U t,U mode,U w,U h){
    IDirect3DStateBlock9 *state=0;
    IDirect3DSurface9 *back=0,*target=0,*depth=0;
    D3DSURFACE_DESC info;
    int changed=0,ok=0;
    if(FAILED(IDirect3DDevice9_CreateStateBlock(d,D3DSBT_ALL,&state))) return 0;
    if(FAILED(IDirect3DStateBlock9_Capture(state)) ||
       FAILED(IDirect3DDevice9_GetBackBuffer(d,0,0,D3DBACKBUFFER_TYPE_MONO,&back)) ||
       FAILED(IDirect3DSurface9_GetDesc(back,&info)) ||
       FAILED(IDirect3DDevice9_GetRenderTarget(d,0,&target))) goto done;
    if(target!=back){
        IDirect3DDevice9_GetDepthStencilSurface(d,&depth);
        IDirect3DDevice9_SetDepthStencilSurface(d,0);
        changed=1;
        if(FAILED(IDirect3DDevice9_SetRenderTarget(d,0,back))) goto done;
    }
    D3DVIEWPORT9 vp={0,0,info.Width,info.Height,0,1};
    IDirect3DDevice9_SetViewport(d,&vp);
    IDirect3DDevice9_SetPixelShader(d,0);
    IDirect3DDevice9_SetVertexShader(d,0);
    IDirect3DDevice9_SetFVF(d,D3DFVF_XYZRHW|D3DFVF_DIFFUSE|D3DFVF_TEX1);
    IDirect3DDevice9_SetStreamSourceFreq(d,0,1);
    RS(ZENABLE,0);RS(ZWRITEENABLE,0);RS(ALPHATESTENABLE,0);RS(CULLMODE,D3DCULL_NONE);
    RS(SHADEMODE,D3DSHADE_GOURAUD);RS(LIGHTING,0);RS(SCISSORTESTENABLE,0);RS(FOGENABLE,0);RS(STENCILENABLE,0);
    RS(CLIPPLANEENABLE,0);RS(FILLMODE,D3DFILL_SOLID);RS(COLORWRITEENABLE,15);
    RS(ALPHABLENDENABLE,1);RS(SEPARATEALPHABLENDENABLE,0);RS(SRGBWRITEENABLE,0);
    RS(BLENDOP,D3DBLENDOP_ADD);RS(SRCBLEND,D3DBLEND_SRCALPHA);RS(DESTBLEND,D3DBLEND_INVSRCALPHA);
    SS(SRGBTEXTURE,0);SS(MINFILTER,D3DTEXF_LINEAR);SS(MAGFILTER,D3DTEXF_LINEAR);
    SS(MIPFILTER,D3DTEXF_NONE);SS(ADDRESSU,D3DTADDRESS_CLAMP);SS(ADDRESSV,D3DTADDRESS_CLAMP);
    IDirect3DDevice9_SetTextureStageState(d,1,D3DTSS_COLOROP,D3DTOP_DISABLE);
    IDirect3DDevice9_SetTextureStageState(d,1,D3DTSS_ALPHAOP,D3DTOP_DISABLE);
    TS(TEXCOORDINDEX,0);TS(TEXTURETRANSFORMFLAGS,D3DTTFF_DISABLE);
    TS(COLORARG1,D3DTA_DIFFUSE);TS(ALPHAARG1,D3DTA_DIFFUSE);
    TS(COLORARG2,D3DTA_TEXTURE);TS(ALPHAARG2,D3DTA_TEXTURE);TS(RESULTARG,D3DTA_CURRENT);
    float sx=info.Width/1920.f,sy=info.Height/1080.f;
    float x=960,y=564,scale=1;
    int modal=mode==5 || mode==8;
    if(modal){
        TS(COLOROP,D3DTOP_SELECTARG1);TS(ALPHAOP,D3DTOP_SELECTARG1);
        int native=b[NATIVE_BAR]!=0;
        quad(d,0,0,info.Width,native?992.f*sy:info.Height,0xa4121932,0,0,0);
        if(native){
            quad(d,0,992.f*sy,320.f*sx,88.f*sy,0xa4121932,0,0,0);
            quad(d,1600.f*sx,992.f*sy,320.f*sx,88.f*sy,0xa4121932,0,0,0);
            // Feather the dimmer into the native controls. They already
            // have transparent top edges; keep labels and hit zones intact.
            float x0=320.f*sx-.5f,x1=1600.f*sx-.5f,t=992.f*sy-.5f,bt=1028.f*sy-.5f;
            Vertex edge[4]={{x0,t,0,1,0xa4121932,0,0},{x1,t,0,1,0xa4121932,0,0},
                            {x0,bt,0,1,0x00121932,0,0},{x1,bt,0,1,0x00121932,0,0}};
            IDirect3DDevice9_DrawPrimitiveUP(d,D3DPT_TRIANGLESTRIP,2,edge,sizeof(Vertex));
        }
        y=509;
    } else if(mode==4){y=270;}
    else if(mode==13 || mode==16 || mode==17){y=100;}
    else if(mode>=9 && mode<=12){x=1510;y=520;}
    else if(!place(b,t,&x,&y,&scale)) goto done;
    /* Artwork follows the native item's animated anchor. Input regions
       and the modal footer stay fixed to the physical controls. */
    if(b[ART_SCALE]>=25 && b[ART_SCALE]<=200){
        x+=(int)b[ART_X]*scale;
        y+=(int)b[ART_Y]*scale;
        scale*=b[ART_SCALE]*.01f;
    }
    if(prior!=mode){prior=mode;entered=t;}
    U elapsed=t-entered;
    if(elapsed<130) {
        float k=(130-elapsed)/130.f;
        if(mode==13 || mode==16 || mode==17) y-=12*k*k;
        else if(modal || mode==4) y+=16*k*k;
        else if(mode>=9 && mode<=12) x+=30*k*k;
    }
    TS(COLOROP,D3DTOP_MODULATE);TS(ALPHAOP,D3DTOP_MODULATE);
    IDirect3DDevice9_SetTexture(d,0,(IDirect3DBaseTexture9*)tex);
    U mainH=modal && h==640 ? 560:h;
    ok=SUCCEEDED(quad(d,(x-w*.5f*scale)*sx,(y-mainH*.5f*scale)*sy,w*scale*sx,mainH*scale*sy,
                      0xffffffff,w/1024.f,mainH/1024.f,0));
    if(ok && mainH<h && !b[NATIVE_BAR])
        ok=SUCCEEDED(quad(d,320.f*sx,992.f*sy,1280.f*sx,88.f*sy,
                          0xffffffff,w/1024.f,h/1024.f,mainH/1024.f));
done:
    if(changed){
        IDirect3DDevice9_SetRenderTarget(d,0,target);
        IDirect3DDevice9_SetDepthStencilSurface(d,depth);
    }
    IDirect3DStateBlock9_Apply(state);
    if(depth) IDirect3DSurface9_Release(depth);
    if(back) IDirect3DSurface9_Release(back);
    if(target) IDirect3DSurface9_Release(target);
    IDirect3DStateBlock9_Release(state);
    return ok;
}
void compose(void *device,volatile U *b,U t){
    if(!device || !b) return;
    b[FRAME]=t;
    U mode=b[MODE],seq=b[SEQ],w=b[WIDTH],h=b[HEIGHT];
    int phone=(mode==16 || mode==17);
    int stale=phone ? (!b[51] || t-b[51]>1500 || !b[52] || b[52]==b[55] ||
                       (b[1] && t-b[0]<1500 && (b[22] || b[2]))) :
                      (!mode || (mode>13 && mode!=15) || !b[1] || t-b[0]>1500 || t-b[31]>1500);
    if(stale || t-b[28]>380){
        prior=0;b[STATUS]=0;return;
    }
    if(!seq || (seq&1) || mode!=b[PAINT] || b[SONG_ID]!=b[DRAW_ID] ||
       !w || !h || w>1024 || h>640 || seq!=b[SEQ]){ b[STATUS]=1;return; }
    if(!upload(device,b,seq,w,h)){ b[STATUS]=2;return; }
    if(!paint(device,b,t,mode,w,h)){ b[STATUS]=3;return; }
    b[STATUS]=4;b[DRAW_TIME]=t;
}

