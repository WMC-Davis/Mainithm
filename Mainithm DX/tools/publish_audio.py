"""Publish the offline audio compatibility manifest and explain each decision.
The release-specific reassessments are tied to BOTH game IDs. Rerun on new
data and inspect identified outliers before publishing a different version.
"""
import json,csv,sys,collections
from pathlib import Path
from catalog import csv_file
from cut_features import RATE

# Strong alternative anchors confirmed in a second window or after checking
# start/end timing. Only these measured editions receive a manual judgement.
RECHECK={
    322:('ok','相似乐句反复出现，接近零偏移的路径仍能覆盖主体'),
    12:('ok','较长时间窗复核，主体保持约一帧的固定差'),
    177:('cut','末段从约 +2.92 秒跳至 +14.63 秒，舞萌仍有按键'),
    190:('cut','开头两端已有按键，之后相差约 5.4 秒'),
    2758:('cut','开头共同游玩后偏移变为约 +5.55 秒'),
    660:('cut','约 124 秒后变为 +6.61 秒，仍在演奏'),
    285:('cut','长窗复核，前后匹配段分别约 +12.7 和 +1.4 秒'),
    874:('cut','收尾仍有按键，偏移从约 +1.47 变为 +13.25 秒'),
    649:('cut','较长窗口复核，后半段从接近零转为约 +52.85 秒'),
    314:('cut','末段多个连续窗口的相对位置由约 +29.38 变为 +45.70 秒'),
    2584:('review','约 80 秒后相似度下降，结尾可能改剪，建议核对最后十秒'),
    287:('review','主体时间稳定，尾声的对应位置不确定'),
    631:('review','开头短段疑似改剪，随后约 +9.60 秒，超出校时范围'),
    258:('tail','主体可对齐，中二多出尾段。首键和音频锚点共同支持约 −1.117 秒'),
    464:('cut','约 17 秒和 77 秒附近两次跳变，固定开局补偿无法对齐后续段落'),
    3067:('cut','A102 可单机选曲。首尾偏移从约 −0.98 变为 −16.58 秒，拼机会错开'),
}
LABEL={'ok':'可拼机','tail':'可拼机，尾段不同','cut':'音源不同，无法拼机','review':'待复核','missing':'本地文件异常','range':'超出校时范围'}
def choose(r):
    state=r['kind'];note=''
    if r['id'] in RECHECK:
        state,note=RECHECK[r['id']]
    lag=r.get('lag')
    shift=0
    if state in ('ok','tail'):
        if abs(lag)>2:state='range'
        elif abs(r['end'])>8 or abs(r['duration']-lag)>9:state='tail'
        if state!='range' and abs(lag)>.04 and r['coverage']>=.90:
            # A common first chart event can refine a shift by less than one
            # analysis frame. Never substitute an unrelated first note.
            anchor=r['cf']-r['mf']
            shift=round(1000*(anchor if abs(anchor-lag)<.017 else lag))
            if abs(shift)>2000:state='range';shift=0
    if not note:
        note={
            'ok':'共同游玩时段内未检出持续跳变',
            'cut':'多段支持不同的时间偏移，单次校时无法持续对齐',
            'tail':('中二' if r.get('end',0)>0 else '舞萌')+'谱面收尾较晚，共同段可按同一偏移对齐',
            'range':'主体存在固定偏移，超过 ±2000 ms。仅保留招募，当前不建议拼机',
            'review':'未形成足够稳定的对应关系，请复核两端开头、主体与尾声',
            'missing':'本机无法核对完整音频，请检查测试机的 ACB 和 AWB 文件'
        }[state]
    return state,shift,note

def publish(out):
    data=json.loads((out/'ratings.json').read_text(encoding='utf8'))
    source=list(csv.DictReader((out/'Mainithm-shared-songs.csv').open(encoding='utf-8-sig')))
    assert len(data)==len(source)==717
    verdict={}; rows=[]; report=[]
    for rec,r in zip(source,data):
        cid=r['id']
        assert int(rec['中二常规 ID'])==cid and rec['舞萌曲名']==r['song']
        state,shift,note=choose(r)
        ids=','.join(rec[k] for k in ('舞萌 STD ID','舞萌 DX ID') if rec[k])
        verdict[cid]=f"{ids}\t{cid}\t{state}\t{shift}"
        segments=' / '.join(f"{x:.1f}–{y:.1f} 秒  {d:+.3f} 秒" for x,y,d,n,s in r['runs'])
        lag=r.get('lag','') if state not in ('cut','review','missing') else ''
        row=[LABEL[state],r['song'].lstrip("'"),ids.replace(',',' / '),cid,rec['中二包'],rec['舞萌时长（秒）'],rec['中二时长（秒）'],rec['时长绝对差（秒）'],r['ms'],r['cs'],lag,shift or '',note,segments,rec['音频检查']]
        rows.append(row)
        report.append(dict(name=row[1],mai=ids,chu=cid,pack=row[4],state=state,shift=shift,lag=lag,why=note,
                           a=row[5],b=row[6],diff=row[7],endM=r['ms'],endC=r['cs'],pieces=r['runs'],file=row[-1]))
    names=['拼机评估','曲名','舞萌 ID','中二 ID','中二包','舞萌音频秒','中二音频秒','时长绝对差秒','舞萌参考谱末键秒','中二参考谱末键秒','主体偏移秒（中二减舞萌）','舞萌建议校时毫秒','判断依据','匹配窗口（舞萌时间 → 中二相对秒数）','文件状态']
    csv_file(out/'Mainithm-audio-audit.csv',[names]+rows)
    csv_file(out/'Mainithm-incompatible.csv',[names]+[row for row in rows if row[0]==LABEL['cut']])
    (out/'audio-report.json').write_text(json.dumps(report,ensure_ascii=False),encoding='utf8')
    lines=(out/'base.tsv').read_text(encoding='utf8').splitlines()
    result=[verdict[int(row.split('\t')[2])] for row in lines]
    for s,v in zip(lines,result):assert s.split('\t')[1:]==v.split('\t')[:2]
    (out/'audio.tsv').write_text('\n'.join(result)+'\n',encoding='utf8',newline='\n')
    print(collections.Counter(v['state'] for v in report))
    print('over 10',collections.Counter(v['state'] for v in report if v['diff'] and float(v['diff'])>10))
    print('shifts',sum(v['shift']!=0 for v in report))
    print([row for row in result if int(row.split('\t')[1]) in [464,258,3081,3083,3080,3067,2399,2477]])
if __name__=='__main__':publish(Path(sys.argv[1]))

