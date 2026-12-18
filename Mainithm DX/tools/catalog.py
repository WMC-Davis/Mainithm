"""Reconcile SDEZ + MATE Music.xml against the project's cached song tables.

Usage: python tools/catalog.py MAI_PACKAGE CHU_BIN --audit-dir DIR
--option includes an installed CHU option root; --compare-only reports staged
options without publishing them. The original web table uses row numbers, so
never use its IDs as in-game IDs. All input is local, including the CSV data.
"""
from __future__ import annotations

import argparse
from collections import defaultdict
from concurrent.futures import ThreadPoolExecutor
import csv
from dataclasses import dataclass
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
from clients.generate_maimai_chunithm_shared_csv import normalize_title


def key(value):
    return " ".join(normalize_title(value).split())


# Only two verified spelling differences. Never strip punctuation or replace
# *all* similar glyphs: TACHYON and Tachy∅n, GO and GO!!! are different songs.
ALIASES = {
    key("結んで開いて羅刹と骸"): key("結ンデ開イテ羅刹ト骸"),
    key("トリドリ⇒モリモリ！ Lovely fruits☆"): key("トリドリ⇒モリモリ！Lovely fruits☆"),
}

# Manual exceptions for known non-identical credits (producer, singer, alias,
# franchise, arrangement etc). Still require matching titles; never bind a
# title-only collision such as ALIVE, New World, ZEUS, or カノン.
REVIEWED = {
    (738, 668), (255, 483), (1849, 318), (85, 3051), (827, 2112), (270, 764),
    (82, 6), (101, 658), (259, 2132), (1833, 2741), (311, 2469), (1337, 1099),
    (789, 574), (1499, 2306), (1360, 280), (278, 395), (1987, 3059), (128, 858),
    (1834, 2740), (1117, 1080), (109, 118), (1592, 2433), (414, 394),
    (1787, 2350), (1569, 58),
}


@dataclass(frozen=True)
class Track:
    number: int
    title: str
    artist: str
    enabled: bool
    normal: bool
    cue: int
    pack: Path
    chart: Path | None
    mai: bool

    @property
    def base(self):
        return self.number % 10000


def creator(s):
    return re.sub(r'[\W_]+', '', key(s).split('「')[0].split('[cover')[0].split('(cover')[0])


def same_artist(m, c):
    a, b = creator(m.artist), creator(c.artist)
    return bool(a and b and (a == b or (min(len(a), len(b)) >= 3 and (a in b or b in a)))) or (m.base, c.number) in REVIEWED


def packs(*folders):
    return [pack for root in folders for pack in sorted(root.glob('A*')) if pack.is_dir()]


def read_track(path, mai):
    xml = ET.parse(path).getroot()
    num = int(xml.findtext('name/id'))
    title = " ".join((xml.findtext('name/str') or '').split())
    enabled = xml.findtext('disable' if mai else 'disableFlag', 'false').strip().lower() not in ('true', '1')
    if mai:
        normal = 0 < num < 20000 and xml.findtext('genreName/str') != '宴会場'
        notes, active, cue = 'notesData/Notes', 'isEnable', 'cueName/id'
    else:
        normal = (0 < num < 10000 and xml.findtext('exType', '0') == '0'
                  and xml.findtext('worldsEndTagName/id', '-1') in ('-1', '')
                  and xml.findtext('stageName/str') != "WORLD'S END")
        notes, active, cue = 'fumens/MusicFumenData', 'enable', 'cueFileName/id'
    charts = []
    if enabled and normal:
        for item in xml.findall(notes):
            name = item.findtext('file/path')
            if name and item.findtext(active, 'true').lower() in ('true', '1'):
                charts.append(path.parent / Path(name).name)
    charts.sort(key=lambda f: '_03.' not in f.name)
    chart = next((f for f in charts if f.is_file()), None)
    return Track(num, title, xml.findtext('artistName/str') or '', enabled, normal,
                 int(xml.findtext(cue) or num), path.parents[2], chart, mai)


def scan(roots, mai, pool):
    # Read in parallel, apply overrides in stable pack order. A disable entry
    # must supersede an older enabled entry with the same ID.
    paths = [p for root in roots for p in sorted((root/'music').glob('music*/Music.xml'))]
    return {s.number: s for s in pool.map(lambda p: read_track(p, mai), paths)}


def group(rows):
    groups = defaultdict(list)
    for track in rows.values():
        if track.enabled and track.title and track.normal and track.chart:
            k = key(track.title)
            groups[ALIASES.get(k, k)].append(track)
    return groups


def match(a, b):
    # A single slot may carry STD/DX charts of one song, never two musicians'
    # unrelated songs. Choose by credit first, e.g. FLOWER and Trust.
    pairs = [(m, c) for m in a for c in b if same_artist(m, c)]
    if len({(m.base, c.number) for m, c in pairs}) != 1:
        return None
    ms = sorted({m for m, _ in pairs}, key=lambda x: x.number)
    if len(ms) > 2:
        return None
    return ms, pairs[0][1]


def tsv(pairs):
    seen_m, seen_c, result = set(), set(), []
    for k, (ms, c) in pairs.items():
        ids = [m.number for m in ms]
        if seen_m.intersection(ids) or c.number in seen_c:
            raise ValueError("Ambiguous IDs: "+k)
        seen_m.update(ids)
        seen_c.add(c.number)
        result.append(f"{ms[0].title}\t{','.join(map(str, ids))}\t{c.number}")
    if not result:
        raise ValueError("No playable matches. Verify both Music.xml roots.")
    return '\n'.join(sorted(result, key=key)) + '\n'


def read_csv(name):
    with (ROOT/'clients'/name).open(encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(f))


def csv_file(path, rows):
    with path.open('w', encoding='utf-8-sig', newline='') as f:
        writer = csv.writer(f)
        for row in rows:
            writer.writerow(["'"+s if isinstance(s, str) and s.startswith(('=', '+', '-', '@')) else s for s in row])


def get_bpm(song):
    with song.chart.open('rb') as f:
        match = re.search(rb'BPM_DEF\s+([0-9.]+)\s+([0-9.]+)', f.read(4096))
    return '/'.join(v.decode().rstrip('0').rstrip('.') if b'.' in v else v.decode()
                    for v in dict.fromkeys(match.groups())) if match else ''


def audio_index(mroots, croots):
    mai = {p.name.lower():p for pack in mroots for p in (pack/'SoundData').glob('*')}
    chu = {int(p.name[7:]):p for pack in croots for p in (pack/'cueFile').glob('cueFile*')
           if p.name[7:].isdigit()}
    return mai, chu


def duration(header, f):
    # Some AFS2 archives contain a zero-length placeholder and one actual
    # stream. Only report duration for a single distinct non-empty HCA.
    size, width = header[5], header[6]
    count = int.from_bytes(header[8:12], 'little')
    align = int.from_bytes(header[12:14], 'little')
    if not align or not 0 < count <= 256:
        return None
    f.seek(16+count*width)
    offsets = [int.from_bytes(f.read(size), 'little') for _ in range(count+1)]
    starts = {(n+align-1)//align*align for n, end in zip(offsets, offsets[1:]) if n < end}
    if len(starts) != 1:
        return None
    f.seek(starts.pop())
    h = f.read(24)
    if len(h) != 24 or bytes(i & 127 for i in h[:4]+h[8:12]) != b'HCA\x00fmt\x00':
        return None
    rate = int.from_bytes(h[13:16], 'big')
    frames = int.from_bytes(h[16:20], 'big')
    skip = int.from_bytes(h[20:22], 'big') + int.from_bytes(h[22:24], 'big')
    return (frames*1024 - skip) / rate if rate and frames*1024 > skip else None


def sound(s, index):
    # Compare AFS2's declared end to file length, never decode song audio.
    if s.mai:
        stem = f'music{s.cue:06d}'
        acb, awb = [index[0].get(stem+ext) for ext in ('.acb', '.awb')]
    else:
        folder = index[1].get(s.cue)
        if not folder or not (folder/'CueFile.xml').is_file():
            return f'缺少 cueFile{s.cue:06d}', None
        xml = ET.parse(folder/'CueFile.xml').getroot()
        acb, awb = [folder/Path(xml.findtext(kind+'File/path') or '').name for kind in ('acb','awb')]
    missing = [ext for ext, f in [('ACB', acb), ('AWB', awb)] if not f or not f.is_file()]
    if missing:
        return f"音频 {s.cue} 缺少 {'、'.join(missing)}", None
    with awb.open('rb') as f:
        header = f.read(16)
        if len(header) != 16 or header[:4] != b'AFS2' or header[5] not in (2,4,8):
            return f'音频 {s.cue} 的 AWB 文件头需复核', None
        count = int.from_bytes(header[8:12], 'little')
        f.seek(16 + count*(header[5]+header[6]))
        last = f.read(header[5])
        actual = f.seek(0, 2)
        declared = int.from_bytes(last, 'little')
        if not declared or declared > actual:
            return f'音频 {s.cue} 的 AWB 实际 {actual} 字节，声明 {declared} 字节', None
        return '', duration(header, f)


def report(args, ref, mai, chu, staged, pairs, mr, cr, pool):
    folder = args.audit_dir
    folder.mkdir(exist_ok=True, parents=True)
    old = {}
    if args.previous:
        for line in args.previous.read_text(encoding='utf-8-sig').splitlines():
            title, ids, num = line.split('\t')
            old[key(title)] = (ids, num)
    a, b = group(mai), group(chu)
    other = group({**chu, **staged}) if staged else {}
    variants = defaultdict(list)
    for t in chu.values():
        if t.enabled and not t.normal:
            variants[key(t.title)].append(t)
    # Cross-check both local title snapshots without fetching online data.
    mai_cache = {key(r['曲名']) for r in read_csv('maimai_master_songs.csv') if r['类型'] in ('STD','DX')}
    chu_cache = {key(r['曲名']) for r in read_csv('chunithm_songs.csv') if 'STD ' in r['谱面']}
    cached = mai_cache & chu_cache
    idx = audio_index(mr, cr)
    tracks = list(dict.fromkeys(t for ms, c in pairs.values() for t in ms+[c]))
    def inspect(track):
        return get_bpm(track), *sound(track, idx)
    files = dict(zip(tracks, pool.map(inspect, tracks)))

    def field(rows, fn):
        return ' / '.join(dict.fromkeys(str(fn(row)) for row in rows))
    def ids(rows):
        return field(rows, lambda t: t.number)
    def artists(rows):
        return field(rows, lambda t: t.artist)
    def pack_names(rows):
        return field(rows, lambda t: t.pack.name)

    shared = [['舞萌曲名','舞萌 STD ID','舞萌 DX ID','中二曲名','中二常规 ID',
               '舞萌曲师','中二曲师','舞萌谱面 BPM','中二谱面 BPM','舞萌包','中二包',
               '舞萌引用音频','中二引用音频','对照表收录','原映射对比','中二排除特殊 ID','音频检查',
               '舞萌时长（秒）','中二时长（秒）','时长绝对差（秒）','联机校时建议']]
    audit = [['分类','曲名','舞萌 ID','中二 ID','说明']]
    warnings = special = measured = long_delta = 0
    for k, (ms, c) in sorted(pairs.items()):
        title = ms[0].title
        ext = variants.get(key(c.title), [])
        match_ids = (','.join(str(t.number) for t in ms), str(c.number))
        change = ('保留' if old.get(k) == match_ids else '修改' if k in old else '新增') if old else ''
        issues = list(dict.fromkeys(('舞萌' if t.mai else '中二') + files[t][1] for t in ms+[c] if files[t][1]))
        left, right = files[ms[0]][2], files[c][2]
        delta, note = None, '未测得双方时长'
        if left and right:
            measured += 1
            delta = abs(left-right)
            note = '剪辑可能不同，请实测' if delta > 10 else '需核对起始偏移' if delta > 1 else ''
            if delta > 10:
                long_delta += 1
                audit.append(['时长差超过 10 秒', title, ids(ms), c.number,
                              f'舞萌 {left:.3f} 秒，中二 {right:.3f} 秒，差 {delta:.3f} 秒'])
        shared.append([title, ids(t for t in ms if t.number < 10000), ids(t for t in ms if t.number >= 10000),
                       c.title, c.number, artists(ms), c.artist, field(ms, lambda t: files[t][0]), files[c][0],
                       pack_names(ms), c.pack.name, field(ms, lambda t:t.cue), c.cue,
                       '是' if k in ref else '否', change, ids(ext), '，'.join(issues) or '未见缺失或截断',
                       *(round(sec, 6) if sec is not None else '' for sec in (left, right, delta)), note])
        if issues:
            warnings += 1
            audit.append(['音频待查', title, ids(ms), c.number, '，'.join(issues)])
        if len(a[k]) + len(b[k]) > len(ms) + 1:
            note = f'按曲师匹配，采用 {ids(ms)} → {c.number}。舞萌 {artists(a[k])}。中二 {artists(b[k])}'
            audit.append(['同名消歧', title, ids(a[k]), ids(b[k]), note])
        if key(title) != key(c.title):
            audit.append(['异名同曲', title, ids(ms), c.number, f'中二标题为 {c.title}'])
        if ext:
            special += 1
            audit.append(['仅取常规谱', title, ids(ms), c.number, f'排除特殊谱 ID {ids(ext)}'])

    rejected = a.keys() & b.keys() - pairs.keys()
    for k in sorted(rejected):
        audit.append(['同名未配对', a[k][0].title, ids(a[k]), ids(b[k]),
                      f'舞萌 {artists(a[k])}。中二 {artists(b[k])}。曲师不一致或存在歧义'])
    for k in sorted(ref.keys() - pairs.keys() - rejected):
        missing = '、'.join(n for n, g in [('舞萌',a),('中二',b)] if k not in g)
        audit.append(['对照表有，本机缺少', ref[k]['曲名'], ids(a.get(k,[])), ids(b.get(k,[])),
                      f'{missing}未找到已启用的常规谱面'])
    for k in sorted(a.keys() & variants.keys() - b.keys()):
        audit.append(['仅有特殊谱', a[k][0].title, ids(a[k]), ids(variants[k]), '中二没有对应常规谱面，未加入联机目录'])
    extras = 0
    for k in sorted(a.keys() & other.keys() - pairs.keys()):
        candidate = match(a[k], other[k])
        if candidate:
            ms, c = candidate
            audit.append(['仅在待安装包', ms[0].title, ids(ms), c.number, f'中二 {c.pack.name}，未加入联机目录'])
            extras += 1

    csv_file(folder/'Mainithm-shared-songs.csv', shared)
    csv_file(folder/'Mainithm-catalog-audit.csv', audit)
    notes = [
        '# Mainithm 共有曲复核',
        '',
        f'本机已启用的常规谱面可配对 **{len(pairs)} 组**，对应舞萌 {sum(len(ms) for ms,c in pairs.values())} 个 ID、中二 {len(pairs)} 个 ID。',
        '',
        f'- 项目对照表共有 {len(ref)} 个标题，本机匹配 {len(ref.keys() & pairs.keys())} 个。另有 {len(pairs.keys()-ref.keys())} 组来自两端实际安装的谱面。',
        f'- 使用两端的曲目缓存表离线交叉核验，共有 {len(cached)} 个常规曲名，和项目对照表相差 {len(cached ^ ref.keys())} 个标题。',
        f'- 中二有 {special} 组常规谱与特殊谱同名，联机只指向常规谱。两端同名但无法按曲师唯一确认的 {len(rejected)} 组未收录。',
        f'- 另有 {extras} 组仅在外部更新目录找到，未计入本机映射。',
        f'- 读取两端音频头后可比较时长的有 {measured} 组，其中 {long_delta} 组时长相差超过 10 秒，剪辑可能不同。曲名和曲师相同也不能保证全曲同步。',
        f'- 发现 {warnings} 组本地音频异常。常规谱映射仍保留，实际播放取决于机台上的音频文件。',
    ]
    if old:
        notes.insert(4, f'- 原映射 {len(old)} 组。保留 {sum(r[14]=="保留" for r in shared)} 组，修改 {sum(r[14]=="修改" for r in shared)} 组，新增 {len(pairs.keys()-old.keys())} 组，移除 {len(old.keys()-pairs.keys())} 组。')
    if 'sølips' in pairs:
        ms, c = pairs['sølips']
        left, right = files[ms[0]][2], files[c][2]
        timing = f'音频头显示两端时长分别为 {left:.6f} 秒与 {right:.6f} 秒。' if left and right else ''
        notes.extend(['', '## sølips', '',
                      f'舞萌 {ids(ms)} → 中二 {c.number}，曲师 {c.artist}。中二同名特殊谱 {ids(variants["sølips"])} 不参与配对。旧工具遇到同名的两个中二 ID 就丢弃整组，现在先排除特殊谱，再匹配常规谱。{timing}'])
    notes.extend(['', '## 复核范围', '',
                  '使用项目的 maimai_chunithm_shared_songs.csv 和原更新工具的曲名规范化规则。原表的两个序号不能作为机台 ID。以 Music.xml 的实际 ID、启用状态、常规谱面文件、曲名和曲师为准。保留舞萌标准谱与 DX 谱的关系。曲名差异只采用已核对的别名。',
                  '',
                  'Mainithm-shared-songs.csv 列出全部映射。Mainithm-catalog-audit.csv 列出特殊谱、同名歧义、更新包及文件异常。两表的 ID 均为游戏内 ID。BPM 取谱面头 BPM_DEF 前两项，以斜线分隔不同的值。变速及倍速记法可能不同。',
                  '',
                  '音频检查按 XML 引用查找 ACB、AWB，核对 AFS2 文件末尾是否超出实际大小。时长按 HCA 帧数、采样率与填充量计算，时长差仅作筛查。没有解码、试听或验证两端时间偏移。未检查特定账号的解锁状态，也没有修改游戏数据。'])
    (folder/'Mainithm-catalog.md').write_text('\n'.join(notes)+'\n', encoding='utf-8')
    print(f'Audio warnings: {warnings}. Special variants: {special}. External only: {extras}.')


def run(args):
    mr = packs(args.mai/'Sinmai_Data/StreamingAssets', args.mai/'option')
    cr = packs(args.chu.parent/'data', args.chu/'option', *args.option)
    for item in getattr(args, "add_pack", []):
        if not item.is_dir() or not re.fullmatch(r'A[0-9]{3}', item.name):
            raise ValueError("Pass a single CHUNITHM pack directory such as A112")
        cr.append(item)
    ref = {key(s['曲名']):s for s in read_csv('maimai_chunithm_shared_songs.csv')}
    with ThreadPoolExecutor(max_workers=4) as pool:
        mai, chu = scan(mr, True, pool), scan(cr, False, pool)
        staged = scan(packs(*args.compare_only), False, pool)
        a, b = group(mai), group(chu)
        pairs = {}
        for k in a.keys() & b.keys():
            pair = match(a[k], b[k])
            if pair:
                pairs[k] = pair
        data = tsv(pairs)
        print(f"Shared: {len(pairs)}. Reference: {len(ref)}. Base XML: {len(mai)} / {len(chu)}", flush=True)
        if args.audit_dir:
            report(args, ref, mai, chu, staged, pairs, mr, cr, pool)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    temp = args.output.with_suffix('.tsv.tmp')
    temp.write_text(data, encoding='utf-8', newline='\n')
    temp.replace(args.output)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("mai", type=Path, help="maimai Package")
    p.add_argument("chu", type=Path, help="CHUNITHM bin")
    p.add_argument("--add-pack", type=Path, action="append", default=[], help="Explicit supplemental CHU Axxx folder")
    p.add_argument("--option", type=Path, action="append", default=[])
    p.add_argument("--compare-only", type=Path, action="append", default=[])
    p.add_argument("--output", type=Path, default=Path(__file__).resolve().parents[1] / 'songs.tsv')
    p.add_argument("--audit-dir", type=Path)
    p.add_argument("--previous", type=Path)
    run(p.parse_args())


if __name__ == "__main__":
    main()

