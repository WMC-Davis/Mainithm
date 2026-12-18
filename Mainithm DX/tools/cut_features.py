"""Compressed-domain temporal alignment. Relate categorical frame descriptors
on one group of songs, evaluate on a disjoint group. No codec or keys needed.
"""
import numpy as np,json
from pathlib import Path
RATE=48000/1024
def read(out,cid):
    with np.load(out/'stats'/f'{cid}.npz') as data:
        return data['m'],data['c']
def pool(out,meta,fold):
    seq=[[],[]]
    for r in meta:
        if r['id']%2==fold or 'm' not in r or 'c' not in r:continue
        if r['m']['width']!=1024 or r['c']['width']!=512: continue
        if abs(r['m']['frames']-r['c']['frames'])>4: continue
        x,y=read(out,r['id'])
        stop=min(len(x),len(y))-145
        for u,v in zip(seq,[x,y]):u.append(v[142:stop,:7])
    return tuple(np.concatenate(u,axis=0).astype(np.int32) for u in seq)
def fit(out,meta,fold):
    x,y=pool(out,meta,fold)
    result=[]
    # Canonical correlations of one-hot symbol columns, shrink rare bins.
    for i in (0,2,3,4,5,6):
        z=np.bincount(x[:,i]*256+y[:,i],minlength=65536).reshape((256,256)).astype(float)
        l=z.sum(1)[:,None];r=z.sum(0)[None,:]
        q=l*r/z.sum()
        a=np.sqrt(l+180);b=np.sqrt(r+180)
        u,s,v=np.linalg.svd((z-q)/(a*b),full_matrices=False)
        k=min(6,int((s>0.11).sum()))
        if k:
            wt=np.sqrt(s[:k]*z.sum())
            result.append((i,((u[:,:k]/a)*wt).clip(-2.3,2.3),((v[:k].T/b.T)*wt).clip(-2.3,2.3)))
        if fold==0:print(i,s[:7].round(3))
    return result
def center(x,window=19):
    sm=np.pad(x,((window+1,window),(0,0)),mode='edge').cumsum(axis=0)
    return x-(sm[window*2+1:]-sm[:-window*2-1])/(window*2+1)
def project(out,r,models):
    mats=models[r['id']%2]
    x,y=read(out,r['id'])
    a=np.hstack([m[x[:,i]] for i,m,n in mats])
    b=np.hstack([n[y[:,i]] for i,m,n in mats])
    if r['m']['width']!=1024 or r['c']['width']!=512:
        for d in [a,b]:d[:, :mats[0][1].shape[1]]=0
    if r['m']['rate']!=48000:
        a=a[np.minimum(len(a)-1,np.rint(np.arange(len(a)*48000/r['m']['rate'])*r['m']['rate']/48000).astype(int))]
    return center(a),center(b)
def calc(a,b,width=320,step=145):
    # Each row measures all possible CHU positions for a window in maimai.
    count=len(a); n=1<<(len(b)+width-1).bit_length()
    xix=np.arange(0,count-width+1,step)
    x=a[xix[:,None]+np.arange(width)]
    A=np.fft.rfft(x,n=n,axis=1)
    B=np.fft.rfft(b,n=n,axis=0)
    cors=np.fft.irfft(np.einsum('ijk,jk->ij',A.conj(),B),n=n,axis=1)[:,:len(b)-width+1]
    sb=np.r_[0,np.cumsum((b*b).sum(axis=1))]
    val=cors/np.sqrt(np.maximum(1,(x*x).sum(axis=(1,2))[:,None]*(sb[width:]-sb[:-width])))
    return xix,val
def demo(out,meta,models,cid):
    rec=next(r for r in meta if r['id']==cid)
    a,b=project(out,rec,models)
    ix,v=calc(a,b,295,224)
    delta=v.argmax(axis=1)-ix;best=v.max(axis=1)
    print(cid,rec['song'],v.shape,[(round(i/RATE+3),round(d/RATE,2),round(float(s),2)) for i,d,s in zip(ix,delta,best)])
if __name__=='__main__':
    import sys
    out=Path('out/catalog10');meta=json.loads((out/'meta.json').read_text(encoding='utf8'))
    models=[fit(out,meta,k) for k in range(2)]
    for cid in map(int,sys.argv[1:]):demo(out,meta,models,cid)

