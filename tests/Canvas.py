"""Synthetic PureRef 2.1 shapes. Use Ordering.py for the Qt container."""
import struct,sys
from pathlib import Path
import Ordering as o
def rectangle(x,y,w,h):
 return o.variant(20,struct.pack('>4d',x,y,w,h))
def stroke(color,width,points,style=0,point=None,legacy=False):
 data=bytearray() if legacy else bytearray([100])
 a,r,g,b=bytes.fromhex(color)
 data+=struct.pack('>B5Hd',1,a*257,r*257,g*257,b*257,0,width)
 data+=o.u(len(points))
 for pt in points:data+=struct.pack('>Idd',*pt)
 if points:data+=bytes(8)
 data+=struct.pack('>dd',*(point or points[0][1:]))
 if not legacy:data+=o.u(style)
 return bytes(data)
def ink(parts):
 typeName=b'QList<GraphicsDrawItem::Stroke>\0'
 return o.variant(1024,o.u(len(typeName))+typeName+o.u(len(parts))+b''.join(parts))
def lines():
 return [
  stroke('FFFF723D',10,[(0,20,25),(1,290,25)]),
  stroke('FF3ECFC8',10,[(0,20,85),(1,290,85)],1),
  stroke('FFFFD064',10,[(0,20,145),(1,290,145)],2),
  stroke('FFC293FF',8,[(0,20,225),(2,80,310),(3,175,150),(3,255,225)],2),
  stroke('FF68DAA0',24,[],point=(310,225)),
  stroke('8861B8FF',15,[(0,20,300),(1,290,300)],legacy=True)]
def bind(c,i,strokes):
 c.execute('INSERT INTO items_drawings(id,strokes) VALUES(?,?)',(i,strokes))
def item(c,i,x,y,parent=-1,opacity=1):
 c.execute("INSERT INTO items(id,parent,name,transform,z,sort_order,opacity,locked) VALUES(?,?,'Sample',?,?,?,?,0)",(i,parent,o.matrix(x,y),i,o.order(i),opacity))
def new(folder,rect=None):
 c=o.db(folder/'empty21.pur')
 for t in ('items_images','items','images'):c.execute('DELETE FROM '+t)
 if rect is not None:c.execute("UPDATE metadata SET scene_rect=?",(rectangle(*rect),))
 return c
def make(folder):
 for label,rect in [('padded',(-60,-35,680,230)),('padded-blob',(-60,-35,680,230)),('partial',(0,0,350,230)),
   ('no-area',(0,0,0,0)),('negative',(22,0,-1,80)),('infinite',(0,0,float('inf'),88)),
   ('offscreen',(4000,0,600,500)),('bad-rect',(0,0,10,10)),('huge',(-2e8,0,5e8,6e8))]:
  c=o.db(folder/'empty21.pur')
  val=rectangle(*rect)
  if label=='bad-rect':val=val[:18]
  if label=='padded-blob':val=val.encode('latin1')
  c.execute("UPDATE metadata SET scene_rect=?",(val,))
  o.output(c,folder/(label+'.pur'))
 for label,spec in [('ink',lines()),('ink-blob',lines()),('ink-legacy',[lines()[-1]]),('dot',[lines()[4]])]:
  c=new(folder,(0,0,400,380))
  item(c,1,30,30)
  data=ink(spec);bind(c,1,data.encode('latin1') if label=='ink-blob' else data)
  o.output(c,folder/(label+'.pur'))
 c=new(folder,(0,0,600,480));item(c,1,50,40)
 c.execute("insert into items_groups(id,background_color,lock_mode) values(1,'#802C4362',0)")
 item(c,2,45,50,1,.5);bind(c,2,ink(lines()))
 o.output(c,folder/'ink-group.pur')
 for i,value in enumerate((ink(lines())[:-2],ink([]),ink([lines()[0]])+'!',ink([stroke('FF888800',-1,[(0,0,0)])]),
    ink([stroke('FF777700',1,[(0,0,0),(2,1,2)])]),ink([lines()[0]])[:41]+('\xff'*4),ink([stroke('FF880022',2,[(0,float('nan'),23)])]))):
  c=o.db(folder/'empty21.pur');item(c,51,0,0);bind(c,51,value)
  o.output(c,folder/('ink-invalid-'+str(i)+'.pur'))
 c=new(folder,(0,0,640,360))
 for i,x,y,txt,fg,bg,style,w,h,align in [
  (1,120,70,'图像',None,'',0,-1,-1,'left'),(2,290,70,'图像',None,'#DD6047',1,-1,-1,'left'),
  (3,490,70,'图像',None,'#00000000',0,-1,-1,'left'),
  (4,145,225,'图像','#ffbbbb','#81234567',0,210,164,'right'),
  (5,400,225,'','#FFFFFF','#407060',0,150,82,'center')]:
  item(c,i,x,y)
  html='<html><body style="font-family:Open Sans;font-size:22px;">\n<p align="'+align+'">'+txt+'</p></body></html>'
  c.execute('insert into items_notes(id,text,text_color,background_color,style,fixed_size) values(?,?,?,?,?,?)',
    (i,html,fg,bg,style,o.variant(22,struct.pack('>dd',w,h))))
 o.output(c,folder/'note-geometry.pur')
if __name__=='__main__':make(Path(sys.argv[1]))
