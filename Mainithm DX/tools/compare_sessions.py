"""Read one or two Mainithm cabinet exports locally. No extraction or network."""
import argparse
import json
from collections import Counter
from pathlib import Path
from statistics import median
from zipfile import ZipFile


def read_export(path):
    with ZipFile(path) as z:
        if len(z.infolist()) != 3 or set(z.namelist()) != {"summary.txt","context.json","events.jsonl"}:
            raise ValueError("不是 Mainithm 实机诊断包")
        if sum(entry.file_size for entry in z.infolist()) > 8 * 1024 * 1024:
            raise ValueError("诊断数据过大")
        meta = json.loads(z.read("context.json"))
        rows = [json.loads(line) for line in z.read("events.jsonl").splitlines() if line]
    if meta["schema"] != 1 or meta["game"] not in ("mai","chu") or len(rows) != meta["count"] or len(rows)>4096:
        raise ValueError("版本或记录数量不符")
    return meta, rows


def show(meta, rows):
    print(meta["game"], meta["version"], meta["utc"], len(rows),"条记录")
    samples = [x["data"] for x in rows if x["kind"] == "clock"]
    if samples:
        for key in ("fps","updates","gameRatio","unityRatio","unscaledRatio","timeScale","frameP95Us","frameMaxUs"):
            values = [x[key] for x in samples]
            print(" ",key,"中位数",median(values),"范围",min(values),max(values))
    for x in rows:
        d=x["data"]
        if x["kind"] in ("phone","plugin_phone","failed","game","mark","http_error","pair"):
            print(" ",round((x["us"]-meta["nowUs"])/1000000,3),"s",x["kind"],json.dumps(d))
    print(" ",dict(Counter(x["kind"] for x in rows)))


def align(mai, chu):
    # The network plan stores both targets in their respective QPC domains.
    # Matching those as well as the session tag excludes unrelated play sessions.
    def available(rows):
        return [x["data"] for x in rows if x["kind"]=="gate" and x["data"]["result"]==0]
    gates = [available(mai),available(chu)]
    for src, host_mai in [(mai,True),(chu,False)]:
        for row in src:
            plan = row["data"]
            if row["kind"]!="plan" or plan["sim"] or plan["hostMai"] != host_mai:
                continue
            targets = [plan["hostTargetUs"],plan["guestTargetUs"]]
            if not host_mai:
                targets.reverse()
            matching=[]
            for stream,target in zip(gates,targets):
                valid = [g for g in stream if g["tag"]==plan["tag"] and g["targetUs"] is not None
                         and abs(g["targetUs"]-target)<=2 and g["actualUs"] is not None]
                if valid:
                    matching.append(valid[-1])
            if len(matching)!=2:
                continue
            a,b=matching
            adjust = plan["peerMinusHostUs"]*(1 if host_mai else -1)
            release = a["actualUs"]-b["actualUs"]+adjust
            audio = None if a["audioUs"] is None or b["audioUs"] is None else a["audioUs"]-b["audioUs"]+adjust
            yield dict(tag=plan["tag"],trimMs=plan["trimMs"],rttUs=plan["rttUs"],
                       releaseUs=release,releaseErrorUs=release-(plan["trimMs"]-100)*1000,audioEventUs=audio)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("zip",type=Path,nargs="+")
    files=parser.parse_args().zip
    if len(files)>2:
        parser.error("一次提供一个或两个诊断包")
    cabinets={}
    for path in files:
        info,events=read_export(path)
        if info["game"] in cabinets:
            parser.error("双机比较需要一份舞萌和一份中二诊断包")
        show(info,events)
        cabinets[info["game"]]=events
    if len(cabinets)==2:
        pairs=list(align(cabinets["mai"],cabinets["chu"]))
        if not pairs:
            print("未找到同一局的完整放行记录，请核对两端的导出时间与插件版本。")
        else:
            print("舞萌减中二，正值表示舞萌更迟。音频事件发生在不同的游戏回调，扬声器出声须另测。")
            for pair in pairs:
                print(json.dumps(pair))
