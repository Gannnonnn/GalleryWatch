import library_update as u
u.OPTIONS=dict(Cleanup=True,DeleteBad=True)
u.validate_settings=lambda:None
from pathlib import Path
import tempfile,zipfile,sqlite3,json,hashlib,shutil
with tempfile.TemporaryDirectory() as td:
 d=Path(td);b=d/'emm';b.mkdir();u.BT=d;(b/'cover').mkdir()
 common='hash TEXT UNIQUE,url TEXT,title TEXT,title_jpn TEXT,filecount INTEGER,filesize INTEGER,posted INTEGER,category TEXT,tags TEXT,status TEXT,updatedAt TEXT,mark INTEGER,rating REAL'
 with u.closing(sqlite3.connect(b/'database.sqlite')) as db:
  db.execute('CREATE TABLE Mangas (id INTEGER PRIMARY KEY,filepath TEXT,exist INTEGER,readCount INTEGER,pageCount INTEGER,coverHash TEXT,coverPath TEXT,bundleSize INTEGER,mtime TEXT,'+common+')')
  db.execute("INSERT INTO Mangas(id,hash,url,exist,readCount,mark,rating,status) VALUES(1,'old','https://e-hentai.org/g/123/abc/',1,7,1,4.5,'tagged')")
  db.commit()
 with u.closing(sqlite3.connect(b/'metadata.sqlite')) as db:
  db.execute('CREATE TABLE Metadata (createdAt TEXT,'+common+')')
  db.execute("INSERT INTO Metadata(hash,url) VALUES('old','https://e-hentai.org/g/123/abc/')")
  db.commit()
 old=d/'original.cbz';new=d/'unrelated.cbz'
 for path,n in ((old,9),(new,10)):
  with zipfile.ZipFile(path,'w') as z:
   for i in range(n):z.writestr(str(i)+'.jpg',bytes([i,n]))
 r=next(r for r in u.rows(b) if u.gid(r))
 n,h,c=u.fingerprint(old);nn,nh,nc=u.fingerprint(new)
 with u.closing(sqlite3.connect(b/'database.sqlite')) as db:
  db.execute('update Mangas set hash=?,filepath=?,pageCount=?,coverHash=? where id=?',(h,str(old),n,c,r['id']));db.commit()
 with u.closing(sqlite3.connect(b/'metadata.sqlite')) as db:
  db.execute('update Metadata set hash=? where hash=?',(h,r['hash']));db.commit()
 (b/'collectionList.json').write_text(json.dumps([{'id':'group','list':[h]}]))
 data=new.read_bytes();pieces=b''.join(hashlib.sha1(data[i:i+128]).digest() for i in range(0,len(data),128))
 info=b'd6:lengthi%d e12:piece lengthi128e6:pieces%d:'%(len(data),len(pieces));info=info.replace(b' e',b'e')+pieces+b'e'
 ih=u.sha(info);(d/(ih+'.torrent')).write_bytes(b'd4:info'+info+b'e')
 x=dict(src=str(new),dest=str(old),gid='999999999',oldgid=u.gid(r),ih=ih,id=r['id'],oldhash=h,oldpages=n,oldcover=c,pages=nn,newhash=nh,cover=nc,cover_changed=True)
 a=dict(token='1234567890',title='Updated',title_jpn='',filecount=nn,filesize=len(data),posted=1,tags=['artist:test'],category='Manga')
 from unittest.mock import patch
 lib=d/'lib';lib.mkdir();actual=lib/old.name
 with patch.multiple(u,APP=b,BACK=d,SRC=d,LIB=lib):
  shutil.copy2(old,actual)
  with u.closing(sqlite3.connect(b/'database.sqlite')) as db:
   db.execute('update Mangas set filepath=?,coverHash=?,pageCount=1,bundleSize=2 where id=?',(str(actual),'custom',r['id']));db.commit()
  with u.closing(sqlite3.connect(b/'metadata.sqlite')) as db:
   db.execute('INSERT INTO Metadata(hash,url,createdAt,updatedAt) VALUES(?,?,?,?)',(nh,'https://exhentai.org/g/'+x['oldgid']+'/abc/','2026-01-01','2026-01-01'));db.commit()
  job=dict(x,dest=str(actual),merge_gid=x['oldgid'],keep_cover=True,cover_changed=False)
  try:u.merge_target(job,a,{nh:'unrelated'})
  except ValueError:pass
  else:raise AssertionError()
  initial=u.snapshot(b)
  with patch.object(u,'update_db',side_effect=RuntimeError('failure before commit')):
   try:u.finish_import([(job,a)],d/'fail',lambda:None)
   except RuntimeError:pass
   else:raise AssertionError()
  assert u.snapshot(b)==initial and actual.read_bytes()==old.read_bytes() and new.exists()
  assert [p.name for p in (d/'fail').iterdir()]==['plan.json']
  print('PASS preparation failure leaves live files untouched')
  real_save=u.save
  def interrupt(path,data):
   if path==b/'database.sqlite':raise PermissionError('locked')
   real_save(path,data)
  folder=d/'commit'
  with patch.object(u,'save',interrupt):
   try:u.finish_import([(job,a)],folder,lambda:None)
   except RuntimeError:pass
   else:raise AssertionError()
  assert not list(folder.glob('*.old')) and actual.read_bytes()==data and new.exists()
  assert u.snapshot(folder)==initial and u.load(folder/'plan.json')['state']=='applying'
  u.publish(folder,b,lambda:None);u.finish_cleanup(folder)
  assert not new.exists() and [p.name for p in folder.iterdir()]==['plan.json']
  after=next(y for y in u.rows(b) if y['id']==r['id'])
  assert after['hash']==nh and u.gid(after)==x['gid'] and after['readCount']==r['readCount'] and after['mark']==r['mark']
  assert after['coverHash']=='custom' and after['pageCount']==nn and after['bundleSize']==len(data)
  assert u.metadata_map(b)[nh]==x['gid'] and u.load(b/'collectionList.json')[0]['list']==[nh]
  print('PASS interrupted DB publish, resume, metadata merge, cover, cleanup')
  new.write_bytes(data)
  arc=dict(job,archive=True,ih='',digest=u.file_digest(new),sync=True,oldgid=job['gid'],gid='999999998',oldhash=nh,merge_gid=None)
  am=dict(a,gid=arc['gid'],title='Un-related',filesize=u.archive_shape(new)[1])
  assert u.match_archive(am,u.inventory(d)[0])==new
  for invalid in (dict(am,filesize=1),dict(am,title='wrong'),dict(am,filecount=2)):
   try:u.match_archive(invalid,u.inventory(d)[0])
   except ValueError:pass
   else:raise AssertionError()
  stamp=actual.stat().st_mtime_ns
  u.finish_import([(arc,am)],d/'sync',lambda:None)
  assert actual.stat().st_mtime_ns==stamp and not new.exists()
  assert [f.name for f in (d/'sync').iterdir()]==['plan.json']
  assert u.metadata_map(b)[nh]==arc['gid']
  print('PASS Archive DB-only update, cleanup and no retained backups')

with tempfile.TemporaryDirectory() as td:
 d=Path(td);p=d/'book.zip'
 with zipfile.ZipFile(p,'w') as z:z.writestr('a.jpg',b'example')
 data=p.read_bytes();info={b'piece length':1024,b'pieces':hashlib.sha1(data).digest(),b'length':len(data)}
 (d/'other.bc!').write_bytes(data);(d/'folder').mkdir()
 f,o,t=u.inventory(d);assert not f and len(o)==2 and t==1
 try:u.match_cbz(info,f,o)
 except ValueError as e:assert 'book.zip' in str(e)
 else:raise AssertionError
 q=d/'renamed.CBZ';shutil.copyfile(p,q)
 assert u.match_cbz(info,*u.inventory(d)[:2])==q
 q.write_bytes(data+b'changed')
 try:u.match_cbz(info,*u.inventory(d)[:2])
 except ValueError:pass
 else:raise AssertionError
 print('PASS CBZ-only, temp excluded, renamed ZIP, changed bytes')

with tempfile.TemporaryDirectory() as td:
 from unittest.mock import patch
 root=Path(td);stage=root/'cache';stage.mkdir()
 plan=stage/'plan.json';j={}
 for name in ('comic.cbz','database.sqlite'):
  target=root/name;source=stage/name
  target.write_bytes(b'old content' * 80);source.write_bytes(b'new content' * 50)
  def stop(inp,out,*args):
   out.write(inp.read(17))
   raise PermissionError('interrupted')
  with patch.object(shutil,'copyfileobj',stop):
   try:u.write_target(source,target,plan,j)
   except PermissionError:pass
   else:raise AssertionError()
  j=u.load(plan);assert j['writing'][0]==str(target)
  u.write_target(source,target,plan,j)
  assert target.read_bytes()==source.read_bytes() and 'writing' not in u.load(plan)
  assert not list(root.glob('*.tmp'))
 print('PASS cross-volume interrupted CBZ and database writes')
