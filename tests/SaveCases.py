"""Create independent functional fixtures from the v1.2.4 regression suite."""
from pathlib import Path
import sys,struct,io,shutil
from PIL import Image
tests,base,dest=map(Path,sys.argv[1:4])
sys.path.insert(0,str(tests))
import Ordering as o
import Canvas as a
dest.mkdir(exist_ok=False,parents=True)
for name in ('empty21','thumb-good','pair4k','mixed-scale','translate-500000000','translate-0','fallback'):
    shutil.copyfile(base/(name+'.pur'),dest/(name+'.pur'))
def put(c,n):
    o.output(c,dest/(n+'.pur'))
def blank(rect=None):
    c=a.new(base)
    c.execute('UPDATE metadata SET scene_rect=?',(a.rectangle(*rect) if rect else None,))
    return c
def png(size,strip=False):
    img=Image.new('RGB',size,'#6699cc')
    if strip:
        for x in range(0,size[0],4):
            img.paste('black',(x,0,x+2,size[1]))
            img.paste('white',(x+2,0,x+4,size[1]))
    b=io.BytesIO()
    img.save(b,format='PNG')
    return b.getvalue()
def pic(c,i,x,y,w,h,data,scale=1):
    a.item(c,i,x,y)
    if scale!=1:
        m=o.variant(80,struct.pack('>9d',scale,0,0,0,scale,0,x,y,1))
        c.execute('update items set transform=? where id=?',(m,i))
    c.execute('INSERT INTO images(id,source_type,width,height,format,data) values(?,1,?,?,?,?)',(i,w,h,'PNG',data))
    c.execute('INSERT INTO items_images(id,image,image_transform,image_bounds,flags) values(?,?,?,?,1)',(i,i,o.matrix(),o.clip(empty=26)))
def txt(c,i,x,y,html):
    a.item(c,i,x,y)
    sz=o.variant(22,struct.pack('>dd',320,0))
    c.execute('INSERT INTO items_notes(id,text,text_color,background_color,style,fixed_size) values(?,?,?,?,?,?)',(i,html,'#ffffff','#228842',0,sz))
bars=png((2048,2048),True)
# A full-size foreground image plus 63 scaled-down thumbnails, all with truthful sizes.
c=blank((0,0,2080,2048))
pic(c,1,0,0,2048,2048,bars)
mini=png((1024,1024))
for k in range(2,65):pic(c,k,2050,32*(k-2),1024,1024,mini,1/40)
put(c,'stripes')
for mismatch in (0,1,2):
    c=blank()
    pic(c,1,0,0,2048,2048,bars)
    pic(c,2,2050,0,24 if mismatch else 2048,24 if mismatch else 2048,bars,2048/24 if mismatch else 1)
    dot=png((24,24))
    for i in range(3,101):pic(c,i,(i-3)*25,2050,24,24,dot)
    if mismatch==2:
        c.execute('update images set width=24,height=24 where id=1')
        c.execute('update items set transform=? where id=1',(o.variant(80,struct.pack('>9d',2048/24,0,0,0,2048/24,0,0,0,1)),))
    put(c,'metasize'+str(mismatch))
for n,shift,x in [('tiny',0,0),('far',0,500000000),('neg',-600000000,600000000),('off',500000000,0)]:
    c=blank()
    a.item(c,1,shift,shift)
    a.bind(c,1,a.ink([a.stroke('00ffeedd',12,[(0,0,0),(1,200,200)])]))
    pic(c,2,x,x,12,12,png((12,12)))
    put(c,'clear-'+n)
for order,x in [('lead',500000000),('last',500000000),('small',40),('near',10000000)]:
    c=blank((-4,-4,20,20))
    pic(c,1,x,x,64,64,png((64,64)))
    c.execute('UPDATE items_images SET image_transform=?,image_bounds=? WHERE id=1',(o.matrix(100,100),o.clip(15)))
    pic(c,2,0,0,12,12,png((12,12)))
    if order=='last':c.execute('update items set z=4 where id=1')
    put(c,'crop-'+order)
for n in [32,128,256,512]:
    c=blank()
    txt(c,1,0,0,'<p>'+''.join('<span style="color:#%06x; background-color:#ffee00;">Reference %03d </span>'%(20000+i,i) for i in range(n))+'</p>')
    put(c,'highlight-'+str(n))
    c=blank()
    txt(c,1,0,0,'<p>'+''.join('<span style="color:#%06x;">Reference %03d </span>'%(20000+i,i) for i in range(n))+'</p>')
    put(c,'color-'+str(n))


# The faster renderer completes 256 spans before the old test delay.
# Use multiple independent notes so a real composition still owns the queue.
c=blank()
for k in range(13):
    txt(c,k+1,k*340,0,'<p>'+''.join('<span style="color:#%06x; background-color:#ffee00;">Reference %03d </span>'%(20000+i,i) for i in range(512))+'</p>')
put(c,'highlight-queue')
for sign in [-1,1]:
    c=o.db(dest/'crop-lead.pur')
    c.execute('UPDATE items SET transform=? WHERE id=1',(o.matrix(sign*500000000,sign*500000000),))
    put(c,'crop-sign'+str(sign))
for count in [12,96,256]:
    c=blank()
    txt(c,1,0,0,'<p>'+''.join(('<span style="color:#%06x; background-color:%s;">Item %03d </span>'%(20000+i,['#ffee00','#FFDDEE','#7ECBE2'][i%3],i))for i in range(count))+'</p>')
    put(c,'alternating-'+str(count))
thumb=png((1024,1024))
(dest/'large-thumb.pur').write_bytes(o.qs('2.1')+struct.pack('>IQ',0,0)+o.qs('2.1.3')+o.qs('0'*32)+struct.pack('>I',len(thumb))+thumb)
