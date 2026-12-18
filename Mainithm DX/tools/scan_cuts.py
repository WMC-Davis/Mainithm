"""Read local chart timing and compressed-frame statistics for Mainithm.
No playback, PCM output, keys, or changes to cabinet data.
"""
import sys,csv,json,struct,re,os
import numpy as np
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
from xml.etree import ElementTree as ET
from catalog import audio_index,packs,read_track

def frames(path):
    # Single-stream AFS2, matching the catalog check. Keep only non-playable
    # statistics near the frame header and a distribution statistic per frame.
    raw=path.read_bytes()
    assert raw[:4]==b'AFS2'
    w,n,align=raw[5],int.from_bytes(raw[8:12],'little'),int.from_bytes(raw[12:14],'little')
    off=16+n*raw[6]
    offsets=[int.from_bytes(raw[i:i+w],'little') for i in range(off,off+w*(n+1),w)]
    assert offsets[-1]<=len(raw)
    starts={(s+align-1)//align*align for s,e in zip(offsets,offsets[1:]) if s<e}
    assert len(starts)==1
    start=starts.pop()
    h=raw[start:start+40]
    assert bytes(b&127 for b in h[:4])==b'HCA\0'
    size=int.from_bytes(h[6:8],'big')
    rate=int.from_bytes(h[13:16],'big')
    count,skip,pad=struct.unpack_from('>IHH',h,16)
    width=int.from_bytes(h[28:30],'big')
    assert width>=64 and rate>10000 and start+size+width*count<=offsets[-1]
    z=np.frombuffer(raw,np.uint8,count*width,offset=start+size).reshape(count,width)
    assert np.all(z[:,:2]==255)
    # Symbols per position, repetition, and occupancy. Categorical measures
    # only. No assumption of a shared symbol mapping across the two games.
    short=z[:,2:10].copy()
    cropped=z[:,2:112]
    repeat=(cropped[:,1:]==cropped[:,:-1]).sum(axis=1)
    zero=(z[:,2:-2]==0).sum(axis=1)
    return dict(rate=rate,width=width,skip=skip,tail=pad,frames=count),np.column_stack((short,repeat.clip(0,255),zero.clip(0,255))).astype(np.uint8)

def timeline(song):
    path=song.chart
    if not path:return None
    res=384
    changes=[]; events=[]
    for s in path.read_text(encoding='utf8',errors='ignore').splitlines():
        z=s.split()
        if len(z)<2: continue
        op=z[0]
        if op=='RESOLUTION':res=int(z[1])
        if len(z)<4 or not z[1].isdigit() or not z[2].isdigit(): continue
        tick=int(z[1])*res+int(z[2])
        if op=='BPM':changes.append((tick,float(z[3]))); continue
        if op.startswith(('T_','T_REC','MET','BPM','CLK','TIL','SFL','SFD','HS_','SPEED','WAVE','FES','LNM','REF','MIR','ATT','CHR','CYC')):continue
        if not song.mai and not op.startswith(('TAP','HLD','XTP','EXT','CTP','FLK','FLC','SLC','SLD','AIR','AHO','AHD','AXT','ATR','SLB','SLN')):continue
        if song.mai and op in ('REC','T_NUM','T_JUDGE','T_SCR','CLK'):continue
        end=tick
        if song.mai:
            if 'HLD' in op and len(z)>4:end+=int(z[4])
            elif len(z)>=6 and re.match(r'^([NBE]?[MS]|[BCX]?[NXB]S)',op) and z[4].isdigit() and z[5].isdigit(): end+=int(z[4])+int(z[5])
        elif len(z)>5 and op.startswith(('HLD','SLD','AHD','AHO','AIR','SLC','ATR')) and z[5].isdigit():
            end+=int(z[5])
        events.append((tick,end))
    if not changes or not events:return None
    ticks,bpm=map(np.array,zip(*sorted(changes)))
    coeff=240/res/bpm
    base=np.r_[0.,(np.diff(ticks)*coeff[:-1]).cumsum()]
    def sec(d):
        x=np.searchsorted(ticks,d,side='right')-1
        return base[x]+(d-ticks[x])*coeff[x]
    a,b=map(np.array,zip(*events))
    return dict(chart=path.name,first=round(float(sec(a.min())),3),last=round(float(sec(b.max())),3),
                times=np.unique(sec(a)).round(3).tolist())

def run(mai,chu,option,out):
    mr=packs(mai/'Sinmai_Data/StreamingAssets',mai/'option')
    cr=packs(chu.parent/'data',chu/'option')+[option/'A102',option/'A112']
    m,c=audio_index(mr,cr)
    rows=list(csv.DictReader((out/'Mainithm-shared-songs.csv').open(encoding='utf-8-sig')))
    dest=out/'stats'
    dest.mkdir(exist_ok=True)
    def inspect(row):
        title=row['舞萌曲名'];cid=int(row['中二常规 ID'])
        data={}; meta={'id':cid,'song':title}
        for game,pool in [('舞萌',mr),('中二',cr)]:
            tag='m' if game=='舞萌' else 'c'
            ids=([int(row[k]) for k in ('舞萌 STD ID','舞萌 DX ID') if row[k]] if tag=='m' else [cid])
            seq=[]
            for num in ids:
                pack=next((p for p in pool[::-1] if p.name in row[game+'包'].split(' / ') and (p/'music'/('music'+str(num).zfill(6 if tag=='m' else 4))/'Music.xml').exists()),None)
                if not pack:continue
                tr=read_track(pack/'music'/('music'+str(num).zfill(6 if tag=='m' else 4))/'Music.xml',tag=='m')
                tm=timeline(tr)
                if tm:seq.append(tm)
            meta[tag+'chart']=seq
            cue=int(row[game+'引用音频'].split(' / ')[0])
            try:
                if tag=='m':f=m['music%06d.awb'%cue]
                else:
                    src=c[cue]
                    f=src/Path(ET.parse(src/'CueFile.xml').findtext('awbFile/path')).name
                meta[tag],data[tag]=frames(f)
            except (AssertionError,KeyError,OSError,ValueError) as exc:
                meta[tag+'fail']=str(exc) or 'invalid AWB'
        np.savez(dest/f'{cid}.npz',**data)
        return meta
    with ThreadPoolExecutor(max_workers=4) as workers:
        results=[]
        for rec in workers.map(inspect,rows):
            results.append(rec)
            if len(results)%100==0:print('Scanned',len(results),flush=True)
    (out/'meta.json').write_text(json.dumps(results,ensure_ascii=False),encoding='utf8')
    from collections import Counter
    print(Counter(tuple((r.get(t,{}).get('width'),r.get(t,{}).get('rate')) for t in ('m','c')) for r in results))
    print('missing charts',[(r['id'],r['song']) for r in results if not r['mchart'] or not r['cchart']][:15])
if __name__=='__main__':run(*map(Path,sys.argv[1:5]))

