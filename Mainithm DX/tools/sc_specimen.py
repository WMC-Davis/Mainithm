"""Font rendering test sheet. Render actual TTF curves at two sizes."""
from fit_sc import FACES,IN,CACHE,OUT
from PIL import Image,ImageFont,ImageDraw
from fontTools.ttLib import TTFont
import sys
location=CACHE if 'probe' in sys.argv else OUT
label='C:/Windows/Fonts/msyh.ttc'
canvas=Image.new('RGB',(1540,936),'#f8fafc')
d=ImageDraw.Draw(canvas)
for i,(fn,id,family) in enumerate(FACES):
    y=312*i; x=48
    path=location/('Mainithm-'+id+'-SC.ttf')
    for size,base,txt in [(28,52,family),(84,157,'舞萌联机　中二联机　确认准备'),(54,237,'乐曲邀请　选择难度　准备完成　按键返回　sølips')]:
        ft=ImageFont.truetype(str(path),size)
        d.text((x,y+base),txt,font=ft,fill='#132948' if size>28 else '#11689b',anchor='ls')
    ft=ImageFont.truetype(label,22)
    orig=TTFont(IN/fn).getBestCmap();count=len(TTFont(path).getBestCmap())-len(orig)
    d.text((1490,y+52),f'新增 {count:,} 个字符',fill='#61748e',font=ft,anchor='rs')
    d.line([(x,y+289),(1492,y+289)],fill='#cdd8e6',width=2)
canvas.save(CACHE/'specimen.png')
