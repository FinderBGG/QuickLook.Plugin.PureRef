"""Two additional independent boards and a small final control. No personal inputs."""
from pathlib import Path
from PIL import Image, ImageDraw
import io,random,sqlite3,struct,sys
def q(s):
    raw=s.encode('utf-16be')
    return struct.pack('>I',len(raw))+raw
def matrix(x=0,y=0):
    return struct.pack('>IB9d',80,0,1,0,0,0,1,0,x,y,1)
def path(w,h):
    pts=[(0,0,0),(1,w,0),(1,w,h),(1,0,h),(1,0,0)]
    return struct.pack('>IBI',1024,0,13)+b'QPainterPath\0'+struct.pack('>I',len(pts))+b''.join(struct.pack('>Idd',*p) for p in pts)+bytes(8)
def board(root,name,kind,n,w,h,cols):
    r=random.Random(57931+n)
    c=sqlite3.connect(':memory:')
    c.executescript("""
    CREATE TABLE items(id INTEGER PRIMARY KEY,parent INTEGER,transform BLOB,z REAL,opacity REAL);
    CREATE TABLE images(id INTEGER PRIMARY KEY,source_type INTEGER,width INTEGER,height INTEGER,data BLOB);
    CREATE TABLE items_images(id INTEGER PRIMARY KEY,image INTEGER,image_transform BLOB,image_bounds BLOB);
    CREATE TABLE items_groups(id INTEGER PRIMARY KEY,background_color TEXT);
    CREATE TABLE items_notes(id INTEGER PRIMARY KEY,text TEXT,text_color TEXT,background_color TEXT,fixed_size TEXT);
    CREATE TABLE items_drawings(id INTEGER PRIMARY KEY,strokes BLOB);
    """)
    for i in range(n):
        if kind=='JPEG':
            im=Image.frombytes('L',(w,h),r.randbytes(w*h)).convert('RGB')
        else:
            im=Image.new('RGBA',(w,h),(i*19%256,135,199,250))
            draw=ImageDraw.Draw(im)
            for j in range(240):
                x=r.randrange(w);y=r.randrange(h)
                draw.rectangle((x,y,x+130,y+62),fill=tuple(r.randbytes(4)))
        ImageDraw.Draw(im).text((18,21),'BOARD '+name+' / '+str(i),fill='white')
        buf=io.BytesIO();im.save(buf,kind,quality=88,compress_level=1)
        if not i:
            thumb=io.BytesIO();im.resize((120,80)).save(thumb,'PNG')
        c.execute('INSERT INTO images VALUES(?,?,?,?,?)',(i+1,1,w,h,buf.getvalue()))
        c.execute('INSERT INTO items VALUES(?,?,?,?,?)',(i+1,-1,matrix((i%cols)*(w+38),(i//cols)*(h+30)),i,1))
        c.execute('INSERT INTO items_images VALUES(?,?,?,?)',(i+1,i+1,matrix(),path(w-2,h-2)))
    c.commit();db=c.serialize();c.close()
    t=thumb.getvalue()
    head=q('2.1')+struct.pack('>IQ',0,len(db))+q('2.1.3')+q('0'*32)+struct.pack('>I',len(t))+t
    (root/(name+'.pur')).write_bytes(head+db[len(head):]+db[:len(head)])
if __name__=='__main__':
    root=Path(sys.argv[1]);root.mkdir(parents=True,exist_ok=True)
    board(root,'photos','JPEG',24,1440,1040,6)
    board(root,'alpha','PNG',16,1440,1200,4)
    board(root,'small','PNG',1,256,180,1)
