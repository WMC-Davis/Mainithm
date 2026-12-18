"""Archive local, prebuilt release files. No builds, remote operations or subprocesses."""
import sys
def local_only(event, args):
    if event.startswith(('socket.', 'subprocess.', 'os.spawn', 'os.system', 'os.startfile', 'ctypes.dlopen')):
        raise RuntimeError('Local archive operations only')
sys.addaudithook(local_only)
import hashlib, zipfile, re, tempfile
from pathlib import Path
root = Path(__file__).resolve().parent.parent
v = (root/'VERSION').read_text(encoding='utf-8-sig').strip()
if not re.fullmatch(r'\d+\.\d+\.\d+', v):
    raise ValueError('Invalid version')
folder = root/'release'/v
def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()
files = [folder/f'Mainithm-{v}.exe',folder/f'Mainithm-Editor-{v}.exe',folder/'README.md']
for p, src in zip(files, ['Mainithm.exe','Mainithm-Editor.exe']):
    if digest(p) != digest(root/'out'/src):
        raise ValueError(f'Build mismatch {src}')
if files[-1].read_text(encoding='utf-8-sig') != (root/'README.md').read_text(encoding='utf-8-sig'):
    raise ValueError('README mismatch')
target = folder/f'Mainithm-{v}-win.zip'
with tempfile.TemporaryDirectory(dir=folder) as temp:
    archive = Path(temp)/target.name
    with zipfile.ZipFile(archive, 'w', zipfile.ZIP_DEFLATED, compresslevel=6) as pack:
        for p in files:
            pack.write(p, p.name)
    with zipfile.ZipFile(archive) as pack:
        if pack.testzip() or pack.namelist()!=[p.name for p in files] or any(pack.read(p.name)!=p.read_bytes() for p in files):
            raise ValueError('Corrupt archive')
    if target.exists() and zipfile.is_zipfile(target) and digest(archive)!=digest(target):
        raise FileExistsError('Release ZIP exists with different contents')
    archive.replace(target)
print('PASS exact binaries and README, CRC', target.stat().st_size, digest(target))
for card,name in (('panel15','Exit'),('panel4','Hint'),('mai1','maimai'),('panel1','CHUNITHM')):
    (folder/f'Mainithm-{name}-{v}.png').write_bytes((root/'out'/f'{card}.png').read_bytes())
(folder/'SHA256SUMS.txt').write_text(''.join(digest(p)+'  '+p.name+'\n' for p in sorted(folder.iterdir())
                                          if p.is_file() and p.name!='SHA256SUMS.txt'),encoding='ascii')

