from pathlib import Path
import tempfile,zipfile
from unittest.mock import patch
import library_update as u
u.OPTIONS=dict(Cleanup=True,DeleteBad=True)
u.validate_settings=lambda:None

with tempfile.TemporaryDirectory() as td:
 d=Path(td);src=d/'downloads';src.mkdir()
 p=src/'sample.cbz'
 def pack(count):
  with zipfile.ZipFile(p,'w') as z:
   for i in range(count):z.writestr(str(i)+'.jpg',b'xyz')
 pack(1)
 data=p.read_bytes()
 info=b'd6:lengthi%d e12:piece lengthi1024e6:pieces20:'%len(data)
 info=info.replace(b' e',b'e')+u.hashlib.sha1(data).digest()+b'e'
 h=u.sha(info)
 (d/(h+'.torrent')).write_bytes(b'd4:info'+info+b'e')
 (d/'GalleryWatch.sent').write_text('42\n'+h+'\n')
 (d/'GalleryWatch.fallback').write_text('42\n')
 meta={'42':dict(gid='42',title='sample',filecount=2,filesize=6,torrents=[dict(hash=h)])}
 records=[]
 with patch.multiple(u,HERE=d,SRC=src,BT=d,LIB=d/'library',rows=lambda _:records,sources=lambda:({},meta)):
  u.journal(u.repair_path(),{'42':dict(ih=h,src=str(p))})
  records.append(dict(filepath=str(p)))
  try:u.prepare_retry('42')
  except ValueError:pass
  else:raise AssertionError()
  assert p.exists()
  records.clear()
  p.write_bytes(data+b'changed')
  try:u.prepare_retry('42')
  except ValueError:pass
  else:raise AssertionError()
  assert p.exists()
  p.write_bytes(data)
  assert u.prepare_retry('42')==0 and not p.exists()
  assert u.prepare_retry('42')==0
  pack(2)
  assert u.prepare_retry('42')==3 and p.exists()
  assert (d/'GalleryWatch.archive').read_text().strip()=='42'
 print('PASS library protected, changed file protected, invalid BT deleted, missing file, same-name replacement')
