"""1.2.7 viewport and refund regressions. Synthetic media only."""
from pathlib import Path
import sys,io,struct
from PIL import Image
tests=Path(__file__).parent
base=Path(sys.argv[1])
dest=base/'followup'
sys.path.insert(0,str(tests))
import Ordering as o
import Canvas as a
dest.mkdir(exist_ok=False)
def blank():
    c=a.new(base)
    c.execute("UPDATE metadata SET scene_rect=NULL")
    return c
def output(c,k):
    print(k,*c.execute('select count(*),sum(length(data)) from images').fetchone())
    o.output(c,dest/(k+'.pur'))
def png(im,level=6):
    b=io.BytesIO()
    im.save(b,format='PNG',compress_level=level)
    return b.getvalue()
def add(c,i,x,y,w,blob,z=None,scale=1):
    a.item(c,i,x,y)
    transform=o.variant(80,struct.pack('>9d',scale,0,0,0,scale,0,x,y,1))
    c.execute('update items set transform=?,z=? where id=?',(transform,i if z==None else z,i))
    c.execute("INSERT INTO images(id,source_type,width,height,format,data) values(?,1,?,?,'PNG',?)",(i,w,w,blob))
    c.execute('INSERT INTO items_images(id,image,image_transform,image_bounds,flags) values(?,?,?,?,1)',(i,i,o.matrix(),o.clip(empty=26)))
bars=Image.new("RGB",(2048,2048),"white")
for x in range(0,2048,4): bars.paste("black",(x,0,x+2,2048))
main=png(bars)
small=png(Image.new('RGB',(24,24),'#439cd2'))
for k,level,w in [('compact',9,24),('large',0,24),('honest',0,400)]:
    c=blank()
    add(c,1,0,0,2048,main)
    for i in range(2,101):
        px=Image.new('RGB',(400,400),(204,38,i+90))
        add(c,i,2050,20*(i-2),24 if i<=61 else w,small if i<=61 else png(px,level),scale=16/(24 if i<=61 else w))
    output(c,'grid-'+k)
for side in [2047,2048]:
    for order in [0,1]:
        c=blank()
        add(c,1,500000000,500000000,side,png(Image.new('RGBA',(side,side),(218,40,76,254))),10 if order else 1)
        add(c,2,-100000000,-100000000,64,png(Image.new('RGBA',(64,64),(32,44,55,0))),5)
        output(c,'clear-%d-%s'%(side,order))
# Compare a second 100% transparent far element, positions relative to the visible frame unchanged.
for shift in [0,500000000]:
    c=blank()
    add(c,1,shift,shift,24,small)
    add(c,2,shift-500000000,shift-500000000,64,png(Image.new('RGBA',(64,64),(90,96,100,0))))
    output(c,'shift-'+str(shift))
output(blank(),'blank')
for side,minor in [(2046,64),(2047,63),(2047,64),(2048,64)]:
    c=blank()
    add(c,1,500000000,500000000,side,png(Image.new('RGBA',(side,side),(218,40,76,254))),1)
    add(c,2,-100000000,-100000000,minor,png(Image.new('RGBA',(minor,minor),(32,44,55,0))),5)
    output(c,'boundary-%d-%d'%(side,minor))
