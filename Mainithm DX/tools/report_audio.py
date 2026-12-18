"""Build an offline, dependency-free browser for the audio survey and check the shipping manifest."""
from pathlib import Path
from collections import Counter
import json, sys, csv
def write(src, dst):
    data=json.loads((src/'audio-report.json').read_text('utf8'))
    version=Path("VERSION").read_text("utf-8-sig").strip()
    lookup={int(r[1]):r for r in csv.reader(Path('audio.tsv').read_text('utf8').splitlines(),delimiter='\t')}
    assert len(lookup)==len(data)==len(set(x['chu'] for x in data))
    for x in data:
        assert lookup[x['chu']]==[x['mai'],str(x['chu']),x['state'],str(x['shift'])]
        assert not x['shift'] or (x['state'] in ('ok','tail') and abs(x['shift'])<=2000)
    counts=Counter(x['state'] for x in data)
    assert counts==Counter(ok=502,tail=37,cut=148,review=7,missing=8,range=15)
    assert sum(len(r['mai'].split(',')) for r in data)==772
    for file,states in [('Mainithm-incompatible.csv',['cut']),('Mainithm-audio-audit.csv',counts)]:
        with (src/file).open(encoding='utf-8-sig') as f:
            rows=list(csv.reader(f))[1:]
        assert [int(r[3]) for r in rows]==[x['chu'] for x in data if x['state'] in states]
        (dst/file).write_bytes((src/file).read_bytes())
    template=Path(__file__).with_name("audio.html").read_text('utf-8-sig')
    html=template.replace('%%VERSION%%',version).replace('%%DATA%%',json.dumps(data,ensure_ascii=False,separators=(',',':'),allow_nan=False).replace('<',r'\u003c'))
    target=dst/('Mainithm-audio-'+version+'.html')
    target.write_text(html,'utf8')
    print(target,counts)
if __name__=='__main__': write(Path(sys.argv[1]),Path(sys.argv[2]))

