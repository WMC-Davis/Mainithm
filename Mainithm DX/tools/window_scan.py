"""Scan a full library for changes in alignment, independent of file duration."""
from cut_features import *
import time,sys
from concurrent.futures import ThreadPoolExecutor
def scan(out,r,models,folder):
    dest=folder/(str(r['id'])+'.npz')
    if 'm' not in r or 'c' not in r or dest.is_file():return
    a,b=project(out,r,models)
    # Compress to leading coefficients for peak search.
    keep=[];i=0
    for j,m,n in models[r['id']%2]:
        if j in (0,2,3,4):keep.extend(range(i,i+min(len(m.T),4 if j<3 else 3)))
        i+=len(m.T)
    width=252;step=104
    a,b=(np.ascontiguousarray(x[:,keep],np.float32) for x in (a,b))
    # FFT per time window, batched; save regional peaks to allow retuning.
    N=1<<(len(b)+width-1).bit_length()
    xix=np.arange(0,len(a)-width+1,step)
    B=np.fft.rfft(b.T,n=N).conj()
    sb=np.r_[0.,np.cumsum((b*b).sum(axis=1),dtype=float)]
    bb=sb[width:]-sb[:-width]
    vs=[]
    for h in range(0,len(xix),12):
        x=a[xix[h:h+12,None]+np.arange(width)]
        A=np.fft.rfft(x.transpose(0,2,1),n=N)
        cors=np.fft.irfft(np.einsum('ik,jik->jk',B,A).conj(),n=N)[:,:len(bb)]
        vs.append(cors/np.sqrt(np.maximum(1,(x*x).sum(axis=(1,2))[:,None]*bb)))
    val=np.vstack(vs)
    dim=len(b)-width+1
    assert val.shape==(len(xix),dim)
    # Store all per-window correlations in 8-bit quantised form with a
    # rectangular lag axis. Only positive-correlation evidence is used.
    np.savez(dest,start=xix,score=np.round(val.clip(0,1)*255).astype(np.uint8),
             best=val.max(1),ix=val.argmax(1),top=val[np.arange(len(val))[:,None],np.argpartition(-val,min(16,dim-1),axis=1)[:,:16]])
if __name__=='__main__':
    out=Path(sys.argv[1]);meta=json.loads((out/'meta.json').read_text(encoding='utf8'))
    models=[fit(out,meta,k) for k in range(2)]
    folder=out/'align';folder.mkdir(exist_ok=True)
    start=time.perf_counter()
    from collections import Counter
    with ThreadPoolExecutor(max_workers=4) as pool:
        for i,_ in enumerate(pool.map(lambda r:scan(out,r,models,folder),sorted(meta,key=lambda r:r['id'] not in (464,258,3067,3081,3083,3080,869,2399,2477)))):
            if i%50==9:print(i+1,round(time.perf_counter()-start,1),flush=True)

