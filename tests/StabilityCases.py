"""Additional boards for the 1.2.7 regression suite. No user artwork."""
from pathlib import Path
import sys,struct,io
from PIL import Image
import Canvas as a
import Ordering as o
root=Path(sys.argv[1])
dest=root/'checks'
def store(c,name):o.output(c,dest/(name+'.pur'))
def picture(c,i,x,layer,side,alpha=255,parent=-1,clip=None):
    a.item(c,i,x,x,parent)
    im=Image.new('RGBA',(side,side),(235,82,110,alpha))
    b=io.BytesIO();im.save(b,format='PNG')
    c.execute("INSERT INTO images(id,source_type,width,height,format,data) values(?,1,?,?,'PNG',?)",(i,side,side,b.getvalue()))
    c.execute('INSERT INTO items_images(id,image,image_transform,image_bounds,flags) values(?,?,?,?,1)',(i,i,o.matrix(layer,layer),clip or o.clip(empty=26)))
def cut(d):
    pts=[(0,d+5,d+8),(1,d+63,d+8),(1,d+63,d+52),(1,d+5,d+52),(1,d+5,d+8)]
    return o.variant(1024,o.u(13)+b'QPainterPath\0'+o.u(5)+b''.join(struct.pack('>Idd',*p) for p in pts)+bytes(8))
for t in (0,500000000,-500000000):
    for major in (1,2):
        for mode in ('layer','crop','group','parent'):
            c=a.new(root,(-12,-12,170,160))
            group=mode in ('group','parent')
            if group:
                a.item(c,3,0,0)
                shift=t if mode=='parent' else 0
                # A right-angle group with a translated child, with or without clipping.
                c.execute('UPDATE items SET transform=? WHERE id=3',(o.variant(80,struct.pack('>9d',0,1,0,-1,0,0,100-shift,shift,1)),))
                c.execute("INSERT INTO items_groups(id,background_color,lock_mode) VALUES(3,'#90554466',0)")
            offset=16 if mode=='parent' else 16-t
            picture(c,major,-t if mode=='parent' else t,offset,64,parent=3 if group else -1,clip=cut(offset) if mode in ('crop','group') else None)
            picture(c,3-major,0,0,12)
            c.execute('UPDATE items SET z=9 WHERE id=?',(major,))
            store(c,'frame-%s-%d-%d'%(mode,t,major))
for alpha in (0,1):
    c=a.new(root,(-4,-4,20,20))
    picture(c,1,500000000,0,64,alpha)
    picture(c,2,0,0,12)
    store(c,'alpha-far-'+str(alpha))
for variant in (0,1,2):
    c=o.db(dest/('metasize%d.pur'%variant))
    if variant==0:
        (dest/'unique.txt').write_text(str(c.execute('SELECT sum(length(data)) FROM images').fetchone()[0]),encoding='ascii')
    c.execute('UPDATE items SET z=-id')
    store(c,'reverse-'+str(variant))
# 6/7 bands switch paths, as do 63/64 runs with few highlights.
for n in (6,7,63,64):
    c=a.new(root,(0,0,480,220))
    a.item(c,1,8,8)
    spans=[]
    for i in range(n):
        bg='background-color:#f7bd27;' if n<10 or i<5 else ''
        spans.append('<span style="%s color:%s; font-size:17px;">%s</span>'%(bg,['#990033','#0066bb'][i%2],['英Ab ', 'أب ', 'wx '][i%3]))
    body='<html><body><p style="text-align:center">'+''.join(spans)+'</p></body></html>'
    c.execute('INSERT INTO items_notes(id,text,text_color,background_color,style,fixed_size) VALUES(?,?,?,?,?,?)',(1,body,'#222222','#a6bcde',0,o.variant(22,struct.pack('>dd',460,190))))
    store(c,'threshold-'+str(n))
