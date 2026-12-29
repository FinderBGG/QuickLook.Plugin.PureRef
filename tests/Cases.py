"""Small isolated compatibility samples derived from the project's synthetic scenes."""
from pathlib import Path
import io,sqlite3,struct
from PIL import Image
import sys
root=Path(sys.argv[1]).resolve()
out=root/'cases'
out.mkdir(exist_ok=False)
def image(w,h,c='teal'):
 f=io.BytesIO(); Image.new('RGB',(w,h),c).save(f,format='PNG');return f.getvalue()
def matrix(x=0,y=0): return struct.pack('>IB9d',80,0,1,0,0,0,1,0,x,y,1)
def path(w,h):
 points=[(0,0,0),(1,w,0),(1,w,h),(1,0,h),(1,0,0)]
 return struct.pack('>IBI',1024,0,13)+b'QPainterPath\0'+struct.pack('>I',len(points))+b''.join(struct.pack('>Idd',*p) for p in points)+struct.pack('>II',0,0)
def qs(s):
 b=s.encode('utf-16be');return struct.pack('>I',len(b))+b
def wrap(db,thumb=b'',ver='2.1'):
 hd=qs(ver)+struct.pack('>IQ',0,len(db))+qs('2.1.3')+qs('0'*32)+struct.pack('>I',len(thumb))+thumb
 return hd+db[len(hd):]+db[:len(hd)] if db else hd
def dbbase():
 c=sqlite3.connect(':memory:')
 c.executescript('CREATE TABLE images (id INTEGER PRIMARY KEY,source_type INTEGER,origin TEXT,source TEXT,format TEXT,checksum TEXT,data BLOB,width INTEGER,height INTEGER);\nCREATE TABLE metadata (id INTEGER PRIMARY KEY,scene_rect TEXT,application_version TEXT,view_transform TEXT,thumbnail BLOB,horizontal_scroll INTEGER,vertical_scroll INTEGER,last_save_path TEXT,last_load_path TEXT,last_load_checksum TEXT,saved INTEGER);\nCREATE TABLE items (parent INTEGER,id INTEGER PRIMARY KEY,name TEXT,transform BLOB,sort_order BLOB,z REAL,opacity REAL,locked INTEGER,comment INTEGER);\nCREATE TABLE items_images (image INTEGER,playback_speed REAL,id INTEGER PRIMARY KEY,playback_state INTEGER,image_transform BLOB,image_bounds BLOB,playback_frame INTEGER,flags INTEGER);\nCREATE TABLE items_drawings (id INTEGER PRIMARY KEY,strokes BLOB);\nCREATE TABLE items_notes (text_color TEXT,id INTEGER PRIMARY KEY,fixed_size TEXT,background_color TEXT,text TEXT,style INTEGER);\nCREATE TABLE items_groups (id INTEGER PRIMARY KEY,background_color TEXT,lock_mode INTEGER);')
 c.execute("INSERT INTO items(id,parent,transform,z,opacity) VALUES(1,-1,?,0,1)",(matrix(),))
 c.execute("INSERT INTO images(id,source_type,data,width,height,format) VALUES(1,1,?,1600,400,'PNG')",(image(1600,400),))
 c.execute("INSERT INTO items_images(image,id,image_transform,image_bounds,flags) VALUES(1,1,?,?,1)",(matrix(),path(1600,400)))
 c.commit();return c
def save(name,fn=None,thumb=b'',ver='2.1'):
 c=dbbase()
 if fn:fn(c)
 c.commit()
 (out/(name+'.pur')).write_bytes(wrap(c.serialize(),thumb,ver));c.close()
def sql(name,cmd,*args): save(name,lambda c:c.execute(cmd,args))
def note(c,html='<body><p>Labels</p></body>',_id=2):
 if _id==2:c.execute("INSERT INTO items(id,parent,transform,z,opacity) VALUES(2,-1,?,1,1)",(matrix(20,20),))
 c.execute("INSERT INTO items_notes(id,text,text_color) VALUES(?,?,'#ffffff')",(_id,html))
thumb=image(120,30)
save("thumb-good",thumb=thumb)
save("thumb-empty")
save("thumb-bad",thumb=b'no valid thumbnail')
save("thumb-fallback",lambda c:c.execute("drop table items"),thumb=thumb)
(out/'thumb-only.pur').write_bytes(wrap(b'',thumb))
save("full-linked",lambda c:c.execute("update images set source_type=0, data=NULL"),thumb=thumb)
def stripes(c,count=1,rotate=False):
 w,h=3200,1800
 pattern=Image.frombytes('L',(w,h),bytes([0,255])*(w*h//2)).convert('RGB')
 fp=io.BytesIO();pattern.save(fp,format='PNG')
 raw=fp.getvalue()
 c.execute('UPDATE images SET width=?,height=?,data=?',(w,h,raw))
 c.execute('UPDATE items_images SET image_bounds=?',(path(w,h),))
 for k in range(2,count+1):
  x=(k-1)*(w+200)
  if k!=4:c.execute("INSERT INTO images(id,source_type,data,width,height,format) VALUES(?,1,?,?,?,'PNG')",(k,raw,w,h))
  c.execute('INSERT INTO items(id,parent,transform,z,opacity) VALUES(?,-1,?,0,1)',(k,matrix(x,0)))
  c.execute('INSERT INTO items_images(image,id,image_transform,image_bounds,flags) VALUES(?,?,?,?,1)',(k if k!=4 else 1,k,matrix(),path(w,h)))
 if rotate:
  c.execute('UPDATE items SET transform=?,opacity=0.75',(struct.pack('>IB9d',80,0,0,1,0,-1,0,0,1200,-100,1),))
  c.execute('UPDATE items_images SET image_bounds=?',(path(1000,850),))
save('stripes',stripes,thumb=thumb)
save('stripes-four',lambda c:stripes(c,4))
save('stripes-rotated',lambda c:stripes(c,1,True))
save('stripes-replaced',lambda c:stripes(c,1),thumb=thumb)
def portrait(c):
 c.execute("UPDATE images SET data=?,width=300,height=1200",(image(300,1200),))
 c.execute("UPDATE items_images SET image_bounds=?",(path(300,1200),))
save('sample-portrait',portrait)
save('header20-same-schema',ver='2.0')
save('header22-same-schema',ver='2.2')
save('with-note',note)
save('note-spans',lambda c:note(c,"<body><span>alpha</span> <span>beta</span></body>"))
save('note-plain',lambda c:note(c,"5 < 7 and 9 > 8"))
save('note-break',lambda c:note(c,"<body><p>one<br>two</p><style>.demo{color:red}</style><p>end</p></body>"))
save('note-space',lambda c:note(c,"<body><p>apple</p>\n<p>tree</p></body>"))
save('note-shared-id',lambda c:note(c,_id=1))
save('orphan-note',lambda c:c.execute("insert into items_notes(id,text) values(33,'no parent item')"))
def add(c,html,kind):
 note(c,html);c.execute("UPDATE items_notes SET fixed_size=?",(kind,))
save('note-size-unsupported',lambda c:add(c,'good text',100))
save('note-transform-missing',lambda c:(note(c),c.execute('update items set transform=NULL where id=2')))
save('orphan-unsupported',lambda c:c.execute("insert into items(id,parent,transform,z,opacity) values(33,-1,NULL,0,1)"))
for table in ['items_groups','items_notes','items_drawings','items_images']:
 sql('without-'+table,'drop table '+table)
sql('null-clip','update items_images set image_bounds=null')
sql('identity-clip-empty','update items_images set image_bounds=?',path(1,1)[:22]+bytes(12))
sql('null-image-transform','update items_images set image_transform=null')
sql('hidden-opacity','update items set opacity=0')
sql('orphan-parent','update items set parent=77')
sql('cycle-parent','update items set parent=1')
sql('missing-width','update images set width=NULL')
sql('duplicate-binding-copy','insert into items_images(image,id,image_transform,image_bounds,flags) values(1,2,?,?,1)',matrix(),path(1600,400))
save('type-id-in-mapping',lambda c:(note(c),c.execute("update items_images set image='img'")))
save('unavailable-width',lambda c:(note(c),c.execute("update images set width='n/a'")))
save('note-only-no-images', lambda c:(note(c), c.execute('delete from items_images'),c.execute('delete from images')))
save('bad-png-plus-note', lambda c:(note(c), c.execute("update images set data=?",(b'png',))))
def extras(c,n,kind):
 c.executemany('insert into images(id,source_type,data,width,height) values (?,?,?,?,?)',((i+2,kind, image(16,16) if kind else None,16,16) for i in range(n)))
save('extra-199-links',lambda c:extras(c,199,0))
save('extra-199-small',lambda c:extras(c,199,1))
def many(c,n):
 c.executemany('insert into items(id,parent,transform,z,opacity) values (?,-1,?,2,1)',((i,matrix()) for i in range(2,n+1)))
for n in (10000,10001):save('items-'+str(n),lambda c:many(c,n))
def depth(c,n):
 many(c,n);c.execute('UPDATE items SET parent=id+1 WHERE id<?',(n,))
for n in (128,129,130):save('depth-'+str(n),lambda c:depth(c,n))
def alternate(c):
 note(c)
 c.execute("update items_images set image_bounds=?",(path(1600,400)[:4]+b'\1'+path(1600,400)[5:],))
save('clip-null-flag',alternate)
sql('qt-empty-path','update items_images set image_bounds=?',path(1,1)[:22]+bytes(4))
save('qt-empty-plus-note',lambda c:(note(c), c.execute("update items_images set image_bounds=?",(path(1,1)[:22]+bytes(4),))))
save('note-escaped',lambda c:note(c,"<body><p>5 &lt; 7 and 9 &gt; 8</p></body>"))
save('note-xml-break',lambda c:note(c,"<body><p>one<br/>two</p><style>.demo{color:red}</style><p>end</p></body>"))
save('two-uses',lambda c:(c.execute('insert into items(id,parent,transform,z,opacity) values(2,-1,?,2,1)',(matrix(0,420),)),c.execute('insert into items_images(image,id,image_transform,image_bounds,flags) values(1,2,?,?,1)',(matrix(),path(1600,400)))))
def fixed(width):return struct.pack('>IBdd',22,0,width,-1)
def sized(c,width):
 note(c,'<body><p>example example example example</p></body>')
 c.execute('update items_notes set fixed_size=?',(fixed(width),))
for dim in [8,9,120,100000,100001]:
 save('fixed-'+str(dim),lambda c:sized(c,dim))
save('fixed-no-value',lambda c:sized(c,float('nan')))
save('fixed-different-encoding',lambda c:add(c,'normal note','尺寸未定'))
save('whitespace-across-tags',lambda c:note(c,'<body><b>one</b> <i>two</i> and <u>three</u></body>'))
save('note-emphasis',lambda c:note(c,'<body><p><i>hello</i> <u>world</u></p></body>'))
save('note-two-paragraphs',lambda c:note(c,'<body><p>alpha</p><p>beta</p></body>'))
save('note-empty-only',lambda c:(note(c,'<body><p></p></body>'),c.execute('delete from items_images'),c.execute('delete from images')))
save('unrelated-self-cycle',lambda c:c.execute('insert into items(id,parent,transform,z,opacity) values(2,2,?,1,1)',(matrix(),)))
save('unrelated-orphan',lambda c:c.execute('insert into items(id,parent,transform,z,opacity) values(2,99,?,1,1)',(matrix(),)))
save('orphan-group',lambda c:c.execute("insert into items_groups(id,background_color) values(99,'#007744')"))
save('unreferenced-drawing',lambda c:c.execute("insert into items_drawings(id) values(99)"))
save('legacy-note-table',lambda c:c.executescript("drop table items_notes; create table items_notes(id INTEGER, text TEXT,text_color TEXT,background_color TEXT);"))
save('legacy-group-table',lambda c:c.executescript('drop table items_groups;create table items_groups(id INTEGER);'))
save('body-less-than',lambda c:note(c,'<body><p>5 &lt; 7 and 9 &gt; 8&nbsp;!</p></body>'))
save('no-thumbnail-no-items',lambda c:c.executescript("delete from items_images;delete from images;delete from items;"))
save('raw-compressed',lambda c:(note(c),c.execute("update images set data=NULL")))

print('original audit set',len(list(out.glob('*.pur'))))


# Group compositing controls. No external resources or local file paths.
c=dbbase()
c.executescript('delete from items; delete from items_images;delete from images;')
def variant(kind, data):
    return (struct.pack('>IB',kind,0)+data).decode('latin1')
def matrix(x=0,y=0):
    return variant(80,struct.pack('>9d',1,0,0,0,1,0,x,y,1))
def clip(w,h):
    data=struct.pack('>I',13)+b'QPainterPath\0'+struct.pack('>I',5)
    for kind,x,y in [(0,0,0),(1,w,0),(1,w,h),(1,0,h),(1,0,0)]:
        data+=struct.pack('>Idd',kind,x,y)
    return variant(1024,data+struct.pack('>II',0,0))
def item(i,p,x,z,alpha=1):
    c.execute("insert into items(id,parent,name,transform,z,opacity,locked) values(?,?,?,?,?,?,0)",(i,p,'Layer'+str(i),matrix(x,0),z,alpha))
def group(i,z,alpha):
    item(i,-1,0,z,alpha)
    c.execute("insert into items_groups values(?,?,0)",(i,'#00000000'))
def tile(i,p,x,z,color,alpha=1):
    item(i,p,x,z,alpha)
    bio=io.BytesIO();Image.new('RGB',(160,160),color).save(bio,format='PNG')
    c.execute("insert into images(id,source_type,data,width,height,format) values(?,1,?,160,160,'PNG')",(i,bio.getvalue()))
    c.execute("insert into items_images(image,id,image_transform,image_bounds,flags) values(?,?,?,?,1)",(i,i,matrix(),clip(160,160)))
group(10,1,1)
tile(1,10,0,6,'red')
tile(2,-1,80,2,'blue')
group(20,7,0.5)
tile(3,20,320,4,'red')
tile(4,20,400,5,'blue')
tile(5,-1,640,8,'#00ff00',0.5)
c.commit()
(out/'layers.pur').write_bytes(wrap(c.serialize()))
c.execute('update items set opacity=0 where id=10')
c.execute('update items set opacity=0.25 where id=3')
c.commit()
(out/'group-control.pur').write_bytes(wrap(c.serialize()))
c.close()
(out/'corrupt.pur').write_bytes(bytes(3))
(out/'fallback.pur').write_bytes(wrap(b'',thumb))

def pages(size):
 db=dbbase()
 db.execute("pragma page_size="+str(size))
 db.execute("vacuum")
 (out/("page-"+str(size)+".pur")).write_bytes(wrap(db.serialize()))
 db.close()
for size in [512,4096,65536]:pages(size)
def old_header():
 db=dbbase()
 content=bytearray(db.serialize())
 content[28:32]=bytes(4)
 (out/'page-legacy.pur').write_bytes(wrap(content))
 db.close()
old_header()
def curved(bad=False):
 contour=struct.pack('>IBI',1024,0,13)+b'QPainterPath\0'+struct.pack('>I',6)
 for t,x,y in [(0,0,0),(2,200,0),(1 if bad else 3,300,80),(3,380,250),(1,0,250),(1,0,0)]:
  contour+=struct.pack('>Idd',t,x,y)
 return contour+struct.pack('>II',0,1)
for key,bad in [('curve',False),('bad-curve',True)]:
 save(key,lambda conn:(note(conn,'safe'),conn.execute('update items_images set image_bounds=?',(curved(bad),))))
def animate(conn):
 frames=[Image.new('RGB',(160,40),k) for k in ['red','blue']]
 f=io.BytesIO()
 frames[0].save(f,format='GIF',save_all=True,append_images=frames[1:],duration=100)
 conn.execute('update images set data=?',(f.getvalue(),))
save('gif',animate)

# Original rotated parent/clip regression.
target=out/'fixture.pur'
c=sqlite3.connect(':memory:')
c.executescript('''
CREATE TABLE images(id INTEGER PRIMARY KEY, source_type INTEGER, data BLOB, width INTEGER, height INTEGER);
CREATE TABLE items(id INTEGER PRIMARY KEY, parent INTEGER, transform TEXT, z REAL, opacity REAL);
CREATE TABLE items_images(id INTEGER, image INTEGER, image_transform TEXT, image_bounds TEXT);
CREATE TABLE items_notes(id INTEGER, text TEXT, text_color TEXT, background_color TEXT, fixed_size TEXT);
CREATE TABLE items_drawings(id INTEGER);
CREATE TABLE items_groups(id INTEGER, background_color TEXT);
''')

def transform(a=1, b=0, c=0, d=1, x=0, y=0):
    return (struct.pack('>IB9d', 80, 0, a, b, 0, c, d, 0, x, y, 1)).decode('latin1')

def qstring(s):
    data = s.encode('utf-16be')
    return struct.pack('>I', len(data)) + data

im = Image.new('RGB', (40, 20), 'red')
im.paste('blue', (20, 0, 40, 20))
stream = io.BytesIO()
im.save(stream, format='PNG')
c.execute('INSERT INTO images VALUES(1,1,?,40,20)', (stream.getvalue(),))
c.execute('INSERT INTO images VALUES(2,0,NULL,40,20)')
c.execute('INSERT INTO items VALUES(1,10,?,0,1)', (transform(),))
c.execute('INSERT INTO items VALUES(2,-1,?,1,1)', (transform(),))
c.execute('INSERT INTO items VALUES(10,-1,?,0,0.5)', (transform(a=0, b=1, c=-1, d=0, x=150, y=200),))
path = struct.pack('>IBI', 1024, 0, 13) + b'QPainterPath\0' + struct.pack('>I', 5)
for kind, x, y in [(0, 0, 0), (1, 20, 0), (1, 20, 20), (1, 0, 20), (1, 0, 0)]:
    path += struct.pack('>Idd', kind, x, y)
path += struct.pack('>II', 0, 0)
for i in (1, 2):
    c.execute('INSERT INTO items_images VALUES(?,?,?,?)', (i, i, transform(), path.decode('latin1')))
c.execute('INSERT INTO items_groups VALUES(10,NULL)')
c.commit()
data=c.serialize()
c.close()
header = qstring('2.1') + struct.pack('>IQ', 0, len(data)) + qstring('2.1.3') + qstring('0' * 32) + struct.pack('>I', 0)
target.write_bytes(header + data[len(header):] + data[:len(header)])

print('generated',len(list(out.glob('*.pur'))),'scenes')
