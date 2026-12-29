"""Additional input and actual round-trip probes for PureRef 2.1.6. Requires Extended.py."""
import sqlite3,struct,sys,io
from pathlib import Path
from PIL import Image
def u(n):return struct.pack('>I',n)
def variant(k,d):return (u(k)+bytes(1)+d).decode('latin1')
def matrix(x=0,y=0):return variant(80,struct.pack('>9d',1,0,0,0,1,0,x,y,1))
def rect(w,h):return variant(20,struct.pack('>4d',0,0,w,h))
def order(i):return variant(1024,u(12)+b'BigRational\0'+u(1)+u(0)+u(1)+u(i)+u(1)+u(0)+u(1)+u(1))
def clip(side=160,empty=0):
 head=u(13)+b'QPainterPath\0'
 if empty:return variant(1024,head+bytes(empty-22))
 return variant(1024,head+u(5)+b''.join(struct.pack('>Idd',*p) for p in [(0,0,0),(1,side,0),(1,side,side),(1,0,side),(1,0,0)])+bytes(8))
def qs(t):
 s=t.encode('utf-16be');return u(len(s))+s
def db(path):
 b=path.read_bytes();p=int.from_bytes(b[:4],'big')+8
 end=int.from_bytes(b[p:p+8],'big');c=sqlite3.connect(':memory:')
 c.deserialize(b[end:]+b[len(b)-end:end]);return c
def output(c,file,ver='2.1'):
 c.commit();c.execute('vacuum');data=c.serialize();c.close()
 header=qs(ver)+struct.pack('>IQ',0,len(data))+qs('2.1.3')+qs('0'*32)+bytes(4)
 with file.open('xb') as f:f.write(header+data[len(header):]+data[:len(header)])
def make(folder):
 def setup(w,h):
  c=db(folder/'extended.pur')
  for t in ['items_notes','items_groups','items_images','items','images','metadata']:c.execute('DELETE FROM '+t)
  c.execute("INSERT INTO metadata(id,scene_rect,application_version,view_transform,saved) VALUES(0,?,'2.1.3',?,0)",(rect(w,h),matrix()))
  return c
 def tile(c,i,x,y,z,rgb,k=None,empty=0,parent=-1):
  img=Image.new('RGB',(160,160),rgb);b=io.BytesIO();img.save(b,format='PNG')
  c.execute("insert into images(id,source_type,data,width,height,format) values(?,1,?,160,160,'PNG')",(i,b.getvalue()))
  c.execute("insert into items(id,parent,name,transform,z,sort_order,opacity,locked) values(?,?,'Test',?,?,?,1,0)",(i,parent,matrix(x,y),z,None if not k else order(k)))
  c.execute("insert into items_images(image,id,image_transform,image_bounds,flags) values(?,?,?,?,1)",(i,i,matrix(),clip(empty=empty)))
 red='#ff0000';green='#00ff00';blue='#0000ff'
 for ver in ['2.0','2.1']:
  c=setup(560,160)
  for i,(color,empty) in enumerate([(red,26),(green,34),(blue,0)],1):tile(c,i,(i-1)*200,0,i,color,i,empty)
  output(c,folder/('empty'+ver.replace('.','')+'.pur'),ver)
 for group in (False,True):
  c=setup(960,160)
  if group:
   c.execute("insert into items(id,parent,name,transform,z,opacity,locked) values(99,-1,'G',?,0,1,0)",(matrix(),))
   c.execute("insert into items_groups values(99,'#00000000',0)")
  for index,(rank1,rank2,z1,z2) in enumerate([(None,None,1,1),(3,4,1,1),(6,5,1,1),(7,8,2,1),(10,9,1,2)]):
   for j in (1,0):
    tile(c,index*2+j+1,index*200,0,[z1,z2][j],[red,blue][j],[rank1,rank2][j],parent=99 if group else -1)
  output(c,folder/('ties-group.pur' if group else 'ties.pur'))
 c=setup(1000,600)
 c.execute("insert into items(id,parent,name,transform,z,opacity,locked) values(1,-1,'A',?,0,1,0)",(matrix(),))
 t="<html><body><p><span style='font-family:FontFallbackProbeMissing;font-size:18pt'>Paint 色彩 測試 こんにちは 한글 123.45</span> Mixed &#160; text</p><p>عربي עברית &amp; éß</p></body></html>"
 c.execute("insert into items_notes(text_color,id,fixed_size,background_color,text,style) values('#ffffff',1,?,'#123455',?,0)",(variant(22,struct.pack('>dd',320,-1)),t))
 output(c,folder/'cultures.pur')
if __name__=='__main__':make(Path(sys.argv[1]))
