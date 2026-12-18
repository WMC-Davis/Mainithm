/* Hidden, windowed test device. Read pixels from the real back buffer,
   without launching the game or relying on an overlay screenshot. */
#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d9.h>
typedef unsigned int U;
extern void dropSurface(void);
extern void compose(void*,volatile U*,U);
static IDirect3DDevice9 *dev;
__declspec(dllexport) HRESULT setup(IDirect3D9 *api, HWND window,U width,U height){
    if(!api) return E_FAIL;
    if(!IDirect3D9_GetAdapterCount(api)){IDirect3D9_Release(api);return -99;}
    D3DPRESENT_PARAMETERS pp={0};
    pp.BackBufferWidth=width;pp.BackBufferHeight=height;
    pp.BackBufferFormat=D3DFMT_X8R8G8B8;
    pp.BackBufferCount=1;
    pp.SwapEffect=D3DSWAPEFFECT_DISCARD;
    pp.hDeviceWindow=window;pp.Windowed=1;
    pp.Flags=D3DPRESENTFLAG_LOCKABLE_BACKBUFFER;
    pp.PresentationInterval=D3DPRESENT_INTERVAL_IMMEDIATE;
    HRESULT hr=E_FAIL;
    for(UINT i=0;i<IDirect3D9_GetAdapterCount(api) && FAILED(hr);i++){
        for(UINT j=0;j<4 && FAILED(hr);j++){
            D3DPRESENT_PARAMETERS cfg=pp;
            if(j>=2){cfg.BackBufferFormat=D3DFMT_UNKNOWN;cfg.Flags=0;}
            hr=IDirect3D9_CreateDevice(api,i,D3DDEVTYPE_HAL,window,
                (j%2?D3DCREATE_HARDWARE_VERTEXPROCESSING:D3DCREATE_SOFTWARE_VERTEXPROCESSING)|D3DCREATE_FPU_PRESERVE,&cfg,&dev);
        }
    }
    IDirect3D9_Release(api);
    return hr;
}
__declspec(dllexport) int sample(volatile U *data,U now,U *dest,U width,U height){
    IDirect3DSurface9 *back=0;
    DWORD value=0;
    int result=0;
    if(!dev) return -1;
    IDirect3DDevice9_SetRenderState(dev,D3DRS_ALPHABLENDENABLE,0);
    IDirect3DDevice9_Clear(dev,0,0,D3DCLEAR_TARGET,0xfffef1bc,1,0);
    if(FAILED(IDirect3DDevice9_BeginScene(dev)))return -2;
    compose(dev,data,now);
    if(FAILED(IDirect3DDevice9_EndScene(dev)))return -3;
    IDirect3DDevice9_GetRenderState(dev,D3DRS_ALPHABLENDENABLE,&value);
    if(value) return -4;
    if(FAILED(IDirect3DDevice9_GetBackBuffer(dev,0,0,D3DBACKBUFFER_TYPE_MONO,&back)))return -5;
    IDirect3DSurface9 *copy=0;
    if(SUCCEEDED(IDirect3DDevice9_CreateOffscreenPlainSurface(dev,width,height,D3DFMT_X8R8G8B8,D3DPOOL_SYSTEMMEM,&copy,0))){
        if(SUCCEEDED(IDirect3DDevice9_GetRenderTargetData(dev,back,copy))){
            IDirect3DSurface9_Release(back);back=copy;
        }else IDirect3DSurface9_Release(copy);
    }
    D3DLOCKED_RECT lock;
    D3DSURFACE_DESC desc;
    if(SUCCEEDED(IDirect3DSurface9_GetDesc(back,&desc)) && desc.Width==width && desc.Height==height &&
       SUCCEEDED(IDirect3DSurface9_LockRect(back,&lock,0,D3DLOCK_READONLY))){
        for(U i=0;i<height;i++){
            U *row=(U*)((char*)lock.pBits+lock.Pitch*i);
            for(U j=0;j<width;j++) dest[width*i+j]=row[j]|0xff000000;
        }
        IDirect3DSurface9_UnlockRect(back);
        result=1;
    }
    IDirect3DSurface9_Release(back);
    return result;
}
__declspec(dllexport) void releaseDevice(void){
    dropSurface();
    if(dev) IDirect3DDevice9_Release(dev);
    dev=0;
}

