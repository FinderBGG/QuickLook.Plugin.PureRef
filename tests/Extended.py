"""Build a synthetic 2.1 scene from the documented table schema.
No sample image, text or path is copied to the generated scene.
"""
import io
import sqlite3
import struct
import sys
from pathlib import Path
from PIL import Image, ImageDraw

target = Path(sys.argv[1]).resolve()
db = target.with_suffix('.db')
if target.exists() or target.with_name('linked-image.png').exists(): raise FileExistsError(target)
c = sqlite3.connect(':memory:')
c.executescript('CREATE TABLE images (id INTEGER PRIMARY KEY,source_type INTEGER,origin TEXT,source TEXT,format TEXT,checksum TEXT,data BLOB,width INTEGER,height INTEGER);\nCREATE TABLE metadata (id INTEGER PRIMARY KEY,scene_rect TEXT,application_version TEXT,view_transform TEXT,thumbnail BLOB,horizontal_scroll INTEGER,vertical_scroll INTEGER,last_save_path TEXT,last_load_path TEXT,last_load_checksum TEXT,saved INTEGER);\nCREATE TABLE items (parent INTEGER,id INTEGER PRIMARY KEY,name TEXT,transform BLOB,sort_order BLOB,z REAL,opacity REAL,locked INTEGER,comment INTEGER);\nCREATE TABLE items_images (image INTEGER,playback_speed REAL,id INTEGER PRIMARY KEY,playback_state INTEGER,image_transform BLOB,image_bounds BLOB,playback_frame INTEGER,flags INTEGER);\nCREATE TABLE items_drawings (id INTEGER PRIMARY KEY,strokes BLOB);\nCREATE TABLE items_notes (text_color TEXT,id INTEGER PRIMARY KEY,fixed_size TEXT,background_color TEXT,text TEXT,style INTEGER);\nCREATE TABLE items_groups (id INTEGER PRIMARY KEY,background_color TEXT,lock_mode INTEGER);')

def variant(kind, data):
    return (struct.pack('>IB', kind, 0) + data).decode('latin1')

def matrix(x=0, y=0):
    return variant(80, struct.pack('>9d', 1, 0, 0, 0, 1, 0, x, y, 1))

def color(r, g, b, a=255):
    return variant(67, struct.pack('>B5H', 1, a*257, r*257, g*257, b*257, 0))

def item(id, parent, x, y, z):
    c.execute('INSERT INTO items(id,parent,name,transform,z,opacity,locked) VALUES(?,?,?,?,?,1,0)', (id, parent, 'Fixture '+str(id), matrix(x,y), z))

def clip(w,h):
    data = struct.pack('>I', 13) + b'QPainterPath\0' + struct.pack('>I', 5)
    for kind, x, y in [(0,0,0),(1,w,0),(1,w,h),(1,0,h),(1,0,0)]:
        data += struct.pack('>Idd',kind,x,y)
    return variant(1024,data+struct.pack('>II',0,0))

item(10,-1,0,0,0)
c.execute('INSERT INTO items_groups VALUES(?,?,0)', (10,'#1e556e'))
item(1,10,370,145,1)
html = '''<html><head><meta name="qrichtext" content="1" /></head>
<body style="font-family:'Arial';font-size:32px;color:#ffffff;">
<p><span style="font-weight:700;color:#ffcc33;">RICH TEXT / 富文本</span></p>
<p><span style="font-style:italic;">Italic</span> / <span style="text-decoration:underline;">Underline</span></p>
<p><span style="color:#ff5555;">Red</span> / <span style="background-color:#663399;">Highlight</span></p>
</body></html>'''
c.execute('INSERT INTO items_notes VALUES(?,?,?,?,?,?)',('#ffffff',1,variant(22,struct.pack('>dd',500,-1)),'#23283c',html,0))
im = Image.new('RGB',(360,200),'#ff6644')
draw=ImageDraw.Draw(im)
draw.rectangle((20,20,160,180),fill='#55bbff')
draw.ellipse((180,20,340,180),fill='#ffdd55')
bio=io.BytesIO(); im.save(bio,format='PNG')
item(2,10,120,300,2)
c.execute('INSERT INTO images(id,source_type,data,width,height,format) VALUES(2,1,?,360,200,\'PNG\')',(bio.getvalue(),))
c.execute('INSERT INTO items_images(image,id,image_transform,image_bounds,flags) VALUES(2,2,?,?,1)',(matrix(),clip(360,200)))
linked=target.with_name('linked-image.png')
Image.new('RGB',(120,120),'#33ee66').save(linked)
item(3,10,540,330,3)
c.execute('INSERT INTO images(id,source_type,source,width,height,format) VALUES(3,0,?,120,120,\'PNG\')',(str(linked).replace('\\','/'),))
c.execute('INSERT INTO items_images(image,id,image_transform,image_bounds,flags) VALUES(3,3,?,?,1)',(matrix(),clip(120,120)))
c.execute('INSERT INTO metadata(id,scene_rect,application_version,view_transform,last_save_path,last_load_path,saved) VALUES(0,?,\'2.1.3\',?,?,?,0)',(variant(20,struct.pack('>4d',0,0,800,600)),matrix(),str(target.parent),str(target)))
c.commit();data=c.serialize();c.close()
def qs(s):
    b=s.encode('utf-16be');return struct.pack('>I',len(b))+b
header=qs('2.1')+struct.pack('>IQ',0,len(data))+qs('2.1.3')+qs('0'*32)+struct.pack('>I',0)
target.write_bytes(header+data[len(header):]+data[:len(header)])
print(target)
