"""Fit Chinese glyph metrics to the measured cabinet fonts. Run with python fit_sc.py from the tools directory or mods."""
import json, os, random, sys
from pathlib import Path
from fontTools.ttLib import TTFont
import numpy as np
from PIL import ImageFont

BASE = Path(__file__).resolve().parents[1]
IN = BASE.parents[1]/'Mainithm-Fonts'
OUT = BASE/'fonts'
CACHE = BASE/'out'/'sc'
NOTO = Path(os.environ.get('MAINITHM_SC_BASE',r'C:\Windows\Fonts\NotoSansSC-VF.ttf'))
FACES = [
    ('maimai-MaruDB.ttf','MaiMaru','Mainithm Mai Maru DB SC'),
    ('maimai-NewRodinEB.ttf','MaiNewRodin','Mainithm Mai NewRodin EB SC'),
    ('CHUNITHM-KakuDB.ttf','ChuKaku','Mainithm Chu Kaku DB SC'),
]
def measure(path,sample,w=None):
    size=112
    font=ImageFont.truetype(str(path),size)
    if w is not None: font.set_variation_by_axes([int(w)])
    rows=[]
    for c in sample:
        mask,(left,top)=font.getmask2(c,mode="L",anchor="ls")
        a=np.frombuffer(bytes(mask),dtype=np.uint8).reshape(mask.size[::-1])
        b=a>=128
        y,x=b.nonzero()
        # width, height, centre, normalised ink, vertical and horizontal contour counts
        w,h=(x.max()-x.min()+1)/size,(y.max()-y.min()+1)/size
        rows.append((w,h, (left+(x.max()+x.min()+1)/2)/size,-(top+(y.max()+y.min()+1)/2)/size,
                    a.sum()/(255*size**2*h*w), np.count_nonzero(np.diff(b,axis=0))/size,
                    np.count_nonzero(np.diff(b,axis=1))/size))
    return np.asarray(rows)
def train():
    covered=set.intersection(*[set(TTFont(p).getBestCmap()) for p in [NOTO]+[IN/f[0] for f in FACES]])
    sample=sorted(random.Random(630).sample([chr(x) for x in sorted(covered) if 0x4e00<=x<0x9fa6],768))
    CACHE.mkdir(parents=True,exist_ok=True)
    weights=np.arange(300,901,50)
    source=np.array([measure(NOTO,sample,w) for w in weights])
    profiles={}
    for fn,id,name in FACES:
        target=measure(IN/fn,sample)
        # Complexity groups derived from contour crossings at medium weight
        complexity=source[4,:,5:].sum(axis=1)
        bands=np.quantile(complexity,[0,.2,.4,.6,.8,1])
        res=[]
        for lo,hi in zip(bands,bands[1:]):
            mask=(complexity>=lo)&(complexity<=hi)
            inkoffset=np.median(source[:,mask,4]-target[mask,4],axis=1)
            weight=float(np.interp(0,inkoffset,weights))
            i=np.argmin(abs(weights-weight))
            v=source[i,mask,:]
            ref=target[mask,:]
            scalex,scaley=np.median(ref[:,:2]/v[:,:2],axis=0)
            cx,cy=np.median(ref[:,2:4]-v[:,2:4],axis=0)
            res.append([float(z) for z in (np.median(complexity[mask]),weight,scalex,scaley,cx,cy,np.median(ref[:,4]))])
        profiles[id]=res
        print(name,flush=True);print(np.round(res,4),flush=True)
    (CACHE/'profiles.json').write_text(json.dumps(profiles,indent=1))
if __name__=='__main__':train()
