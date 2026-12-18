"""Create a local-only WinForms source kit using the release's plugin binaries.

Run after build.ps1: python -I -S tools/StudioBundle.py
No project trees, personal settings, logs, account data, or credentials are copied.
"""
import sys

def local_only(event,args):
    if event.startswith(('socket.', 'subprocess.', 'os.spawn', 'os.system', 'os.startfile', 'ctypes.dlopen')):
        raise RuntimeError('Local archive operations only')
sys.addaudithook(local_only)

import hashlib
from pathlib import Path
import re
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZipFile, ZIP_DEFLATED

ROOT=Path(__file__).resolve().parents[1]
MSB='{http://schemas.microsoft.com/developer/msbuild/2003}'
VERSION=(ROOT/'VERSION').read_text('utf-8-sig').strip()

def check(ok,message):
    if not ok:
        raise ValueError(message)

def read(name):
    file=(ROOT/name).resolve(strict=True)
    check(file.is_relative_to(ROOT) and file.is_file(), 'Not a local project file: '+name)
    return file.read_bytes()

def inputs():
    check(re.fullmatch(r'\d+\.\d+\.\d+',VERSION), 'Invalid VERSION')
    project=ET.fromstring(read('Mainithm.csproj'))
    items=[item for item in project.findall(MSB+'ItemGroup/*')
           if item.tag in {MSB+'Compile', MSB+'None', MSB+'EmbeddedResource'}]
    includes={item.get('Include').replace('\\','/'):item for item in items}
    check(len(includes)==len(items), 'Duplicate source or resource in Mainithm.csproj')
    expected={
        'out/BuildVersion.cs','out/Mainithm.Mai.dll','out/Mainithm.Chu.dll',
        'launcher/Mainithm.ico','launcher/app.manifest','web/index.html','web/admin.html','shared/Bridge.cs',
        'fonts/Mainithm-ChuKaku-SC.ttf','fonts/Mainithm-MaiMaru-SC.ttf','fonts/Mainithm-MaiNewRodin-SC.ttf',
        'fonts/OFL-NotoSansSC.txt','fonts/OFL-Round.txt','fonts/Mainithm-Round.ttf','fonts/Mainithm-Round.woff2',
        'fonts/Mainithm-Round-Bold.ttf','fonts/Mainithm-Round-Bold.woff2','fonts/README-SC.txt','STUDIO.md','README.md','VERSION','aliases.builtin.tsv','songs.tsv','audio.tsv'
    }
    expected.update('launcher/'+f+'.cs' for f in (
        'CabinetArt','Catalog','CatalogScan','Dashboard.Designer','Dashboard.Features','Dashboard.Controls','Dashboard.Local','AdminSettings','Dashboard.Admin','PeerService','PhoneAdmin','Dashboard.Layout','Dashboard.Theme','Dashboard.Scroll','Dashboard.Motion','Dashboard.Frames','Dashboard.Grid','Dashboard.Home','Diagnostics','Dashboard.Diagnostics',
        'Jacket','Link','MaiAtlas','Main','Package','PeerIndex','PhoneHost','PhoneQr','PhoneQueue','Wire'))
    expected.update('skins/'+f+'.cs' for f in ('UiFamily','GameFonts','LegacyLabels','SkinBook','SkinPaint','Templates'))
    check(set(includes)==expected, 'Check project file allow-list: '+str(expected.symmetric_difference(includes)))
    source_set={p.relative_to(ROOT).as_posix() for folder in ['skins','launcher'] for p in (ROOT/folder).glob('*.cs')}
    check(source_set=={f for f in expected if f.endswith('.cs') and f.startswith(('skins/','launcher/'))},
          'Source set changed. Review and update project and allow-list before packaging.')
    check(includes['launcher/Main.cs'].findtext(MSB+'SubType')=='Form', 'Main form missing')
    check(includes['launcher/Dashboard.Designer.cs'].findtext(MSB+'DependentUpon')=='Main.cs','Missing Designer relation')
    # MSBuild can interpret Mai and Chu as cultures, silently moving
    # the cabinet DLLs into satellite resources.
    for name in ['out/Mainithm.Mai.dll','out/Mainithm.Chu.dll']:
        check(includes[name].findtext(MSB+'WithCulture')=='false','Plugin must be embedded directly: '+name)
    resources={n.findtext(MSB+'LogicalName'):path for path,n in includes.items() if n.tag==MSB+'EmbeddedResource'}
    check(resources.get('Mainithm.Phone.html')=='web/index.html' and resources.get('Mainithm.Admin.html')=='web/admin.html' and
          resources.get('Mainithm.Aliases.tsv')=='aliases.builtin.tsv' and
          all(resources.get('Mainithm.Mainithm-Round'+weight+'.ttf')=='fonts/Mainithm-Round'+weight+'.ttf' and
              resources.get('Mainithm.Round'+weight+'.woff2')=='fonts/Mainithm-Round'+weight+'.woff2'
              for weight in ('','-Bold')) and len(resources)==16,
          'Unexpected embedded resource names')
    contents={name:read(name) for name in expected|{'Mainithm.sln','Mainithm.csproj'}}
    check(('Number="'+VERSION+'"').encode() in contents['out/BuildVersion.cs'], 'Rebuild VERSION and plugins before packaging')
    check(b'partial class MainWindow : Form' in contents['launcher/Main.cs'], 'Check Main.cs')
    check(b'void InitializeComponent()' in contents['launcher/Dashboard.Designer.cs'], 'Check designer layout')
    check(b'Mainithm.csproj' in contents['Mainithm.sln'], 'Check solution')
    exe=read('out/Mainithm.exe')
    for key,path in resources.items():
        check(contents[path] and contents[path] in exe, 'Rebuild launcher first. Resource changed: '+path)
    # Keep data byte-identical. UTF-8 BOM on C# files helps the legacy designer
    # preserve Chinese labels even on a Windows installation with a non-UTF8 locale.
    for name in list(contents):
        if name.endswith('.cs'):
            contents[name]=contents[name].decode('utf-8-sig').encode('utf-8-sig')
    return contents

def bundle():
    content=inputs()
    folder=ROOT/'release'/VERSION
    folder.mkdir(parents=True,exist_ok=True)
    prefix='Mainithm-Studio-'+VERSION
    target=folder/(prefix+'.zip')
    with tempfile.TemporaryDirectory(dir=folder) as temp:
        tmp=Path(temp)/target.name
        with ZipFile(tmp,'w',ZIP_DEFLATED,compresslevel=6) as archive:
            for name in sorted(content):
                archive.writestr(prefix+'/'+name,content[name])
        with ZipFile(tmp) as check_zip:
            check(check_zip.testzip() is None and len(check_zip.namelist())==len(content), 'Archive validation failed')
            for name,data in content.items():
                check(check_zip.read(prefix+'/'+name)==data, 'Archive mismatch: '+name)
        tmp.replace(target)
    print('PASS WinForms project and designer, exact embedded resources, ZIP verification')
    print(target.name, len(content), 'files',target.stat().st_size,'bytes',hashlib.sha256(target.read_bytes()).hexdigest())

if __name__=='__main__':bundle()

