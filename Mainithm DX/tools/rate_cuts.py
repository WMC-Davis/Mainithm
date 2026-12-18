"""Infer an alignment path from the frame correlation matrix, keeping uncertain
results visible. Positive lag means the same event occurs later in CHUNITHM.
"""
import numpy as np, json, csv, sys
from pathlib import Path
from cut_features import RATE
def runs(m):
    x=np.flatnonzero(np.diff(np.r_[0,m,0].astype(int)))
    return list(zip(x[::2],x[1::2]))
def estimate(out,r):
    cp=r['id']
    ms=max(t['last'] for t in r['mchart'])
    cs=max(t['last'] for t in r['cchart'])
    mf=min(t['first'] for t in r['mchart']);cf=min(t['first'] for t in r['cchart'])
    o=dict(id=cp,song=r['song'],ms=ms,cs=cs,mf=mf,cf=cf,kind='missing',runs=[])
    if not ('m'in r and 'c'in r):return o
    with np.load(out/'align'/f'{cp}.npz') as raw:
        mat=raw['score'];ix=raw['start'];best=raw['best']; arg=raw['ix']
    tm=(ix+126)/RATE
    dt=arg-ix
    # Lags with sustained local support. Reject chance matches in a single
    # phrase, and repeated motifs when the original offset still explains them.
    counts=np.bincount(dt+len(ix)*104+400,weights=best.clip(.08,.32))
    weights=np.convolve(counts,np.ones(5),'same')
    candidates=[]
    while len(candidates)<24:
        mid=np.argmax(weights)
        if weights[mid]<.315: break
        w=np.arange(max(mid-2,0),min(mid+3,len(counts)))
        lag=int(np.rint(np.average(w,weights=counts[w])))-len(ix)*104-400
        candidates.append(lag)
        weights[max(mid-5,0):mid+6]=0
    if not candidates:
        o['kind']='review'
        return o
    q=np.array(candidates)
    at=ix[None,:,None]+q[:,None,None]+np.arange(-2,3)
    valid=(at>=0)&(at<mat.shape[1])
    subset=mat[np.arange(len(ix))[None,:,None],at.clip(0,mat.shape[1]-1)]*valid/255.
    loc=subset.max(2)
    shifts=q[:,None]+subset.argmax(2)-2
    # Each change in lag costs evidence from several windows. A single
    # low-information break cannot jump to an unrelated chorus.
    value=np.clip(loc-.073,0,.39)*np.clip(loc/(best[None,:]+.001),0,1)
    total=value[:,0]
    prev=[]
    for v in value.T[1:]:
        bestprev=total.argmax()
        switch=total[bestprev]-.42
        prev.append(np.where(total<switch,bestprev,np.arange(len(q))))
        total=np.maximum(total,switch)+v
    idx=[int(total.argmax())]
    for h in prev[::-1]:idx.append(h[idx[-1]])
    idx=np.array(idx[::-1])
    # Characterise each supported region with respect to actual playable
    # chart time. Unmatched windows are not evidence for a different edit.
    slices=[]
    for j in set(idx):
        v=loc[j]
        matched=(v>=.085)&((v>.69*best)|(v>.24))&(tm<=ms+.5)&(tm+q[j]/RATE<=cs+.5)
        for lo,hi in runs(idx==j):
            ok=matched & (np.arange(len(tm))>=lo)&(np.arange(len(tm))<hi)
            pos=np.flatnonzero(ok)
            if len(pos)<2:continue
            d=int(np.median(shifts[j,ok]).round())
            slices.append([round(tm[pos[0]],2),round(tm[pos[-1]],2),round(d/RATE,3),len(pos),round(float(np.median(v[ok])),3),int(j)])
    slices.sort()
    o['runs']=[v[:5] for v in slices]
    o['kind']='review'
    if not slices:return o
    main=max(slices,key=lambda v:v[3])
    j=main[5]
    diff=main[2]
    left=max(0,mf,cf-diff)
    right=min(ms,cs-diff)
    active=(tm>=left-.6)&(tm<=right+.6)
    strong=(loc[j]>=.085)&((loc[j]>.69*best)|(loc[j]>.24))
    support=float(np.sum(strong&active)/max(1,np.sum(active)))
    gaps=runs(~strong&active)
    size=max([0]+[int(b-a) for a,b in gaps])
    tdiff=(r['c']['frames']*1024-r['c']['skip']-r['c']['tail'])/r['c']['rate']-(r['m']['frames']*1024-r['m']['skip']-r['m']['tail'])/r['m']['rate']
    o.update(lag=diff,coverage=round(support,3),gap=round(size*104/RATE,1),end=round(cs-ms-diff,3),duration=round(tdiff,3),
             holes=[[round(tm[a],1),round(tm[b-1],1)] for a,b in gaps if b-a>=3])
    sig=[v for v in slices if v[3]>=3 and v[4]>=.132 and v[1]-v[0]>=4.3]
    changes=[v for v in sig if abs(v[2]-diff)>.12]
    if changes and main in sig and support<.94:
        o['kind']='cut'
    elif support>=.78 and size<=4 and main[3]>=8 and not changes:
        o['kind']='ok'
    return o
if __name__=='__main__':
    out=Path(sys.argv[1]);meta=json.loads((out/'meta.json').read_text(encoding='utf8'))
    result=[estimate(out,r) for r in meta]
    (out/'ratings.json').write_text(json.dumps(result,ensure_ascii=False,default=float),encoding='utf8')
    from collections import Counter
    print(Counter(q['kind'] for q in result))

