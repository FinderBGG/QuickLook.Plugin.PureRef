"""Create an anchored, self-contained text and stroke comparison board from the standard generated cases."""
import io,sys,sqlite3,struct
from pathlib import Path
from PIL import Image
cases,output = map(Path,sys.argv[1:3])
import Canvas as a
import Ordering as o
c=a.new(cases,(0,0,1280,960))
for j,(x,y) in enumerate(((0,0),(1270,0),(0,950),(1270,950)),901):
    a.item(c,j,x,y)
    raw=io.BytesIO()
    Image.new('RGB',(10,10),'#10ffff').save(raw,format='PNG')
    c.execute("insert into images(id,source_type,data,width,height,format) values(?,1,?,10,10,'PNG')",(j,raw.getvalue()))
    c.execute('insert into items_images(image,id,image_transform,image_bounds,flags) values(?,?,?,?,1)',(j,j,o.matrix(),o.clip(10)))
def note(i,x,y,content,w=250,h=80,bg='#215070',style=0,align='left'):
    a.item(c,i,x,y)
    html='''<html><head><meta name="qrichtext" content="1" /><style type="text/css">p, li { white-space: pre-wrap; }</style></head><body style=" font-family:'Open Sans'; font-size:22px; font-weight:400; font-style:normal;">
<p align="'''+align+'''" style=" margin-top:0px; margin-bottom:0px; margin-left:0px; margin-right:0px; -qt-block-indent:0; text-indent:0px;">'''+content+'''</p></body></html>'''
    if content=='***':html=''
    c.execute('INSERT INTO items_notes(id,text,text_color,background_color,style,fixed_size) values(?,?,?,?,?,?)',(i,html,'#FFFFFF',bg,style,o.variant(22,struct.pack('>dd',w,h))))
for i,(t,w) in enumerate([('ABCDEF',100),('12345678901234',120),('REF_2026_0143_final',180),('red blue green',100)]):
    note(i+1,160+320*i,100,t,w)
for i,t in enumerate(['<b>red</b> <b>blue</b>', '<b>red</b><span> </span><b>blue</b>', '<b>red</b><span style="font-weight:700;">   </span><b>blue</b>', '<b>redblue</b>']):
    note(11+i,160+320*i,270,t,bg='#22542A')
for i,t in enumerate(['<b>red &copy; blue</b>','<b>red &#169; blue</b>','<span style="color:#E58140;">A &copy; B</span>','<span style="color:#E58140;">A &#169; B</span>']):
    note(21+i,160+320*i,390,t,bg='#45335E')
for i,t in enumerate(['***','','<br/>','x']):
    note(i+31,160+320*i,510,t,80,40,bg='#71372A')
for i,(offset,style) in enumerate([(0,2),(.01,2),(0,0),(24,2)]):
    a.item(c,i+41,100+320*i,610)
    a.bind(c,i+41,a.ink([a.stroke('FFFF9933',8,[(0,0,0),(1,120,0),(1,120,120),(1,offset,0)],style)]))
for i,(t,w,align) in enumerate([('加长的中文编号',100,'center'),('ABCDEF',100,'right'),('ABCDEF',100,'center'),('REF_2026_0143_final',180,'center')]):
    note(i+51,160+320*i,850,t,w,bg='#2D607E',align=align)
if output.stem=='groups':
    for t in ['items_drawings','items_notes','items']:
        c.execute('DELETE FROM '+t+' WHERE id<901')
    def tile(i,x,y,p=-1,color='#EF7540',z=1):
        a.item(c,i,x,y,p)
        c.execute('update items set z=? where id=?',(z,i))
        raw=io.BytesIO()
        Image.new('RGB',(100,100),color).save(raw,format='PNG')
        c.execute("insert into images(id,source_type,data,width,height,format) values(?,1,?,100,100,'PNG')",(i,raw.getvalue()))
        c.execute("insert into items_images(image,id,image_transform,image_bounds,flags) values(?,?,?,?,1)",(i,i,o.matrix(),o.clip(100)))
    for i,bg in enumerate([None,'','#00000000','#FF50A0DE']):
        for r,opacity in enumerate([.25,0.0,1.0]):
            j=1+2*i+10*r
            a.item(c,j,110+320*i,35+165*r,opacity=opacity)
            c.execute('insert into items_groups(id,background_color,lock_mode) values(?,?,0)',(j,bg))
            tile(j+1,0,0,j)
    for i,z in enumerate([-2,0,1,2]):
        tile(40+i*2,95+320*i,540,-1,'#EF7540',1)
        tile(41+i*2,40,35,40+i*2,'#239DCC',z)
    for i,t in enumerate(['first<br/>second','first<br/>','<br/>second','first<br/><br/>second']):
        note(60+i,160+i*320,800,t,200,50)
o.output(c,output)
