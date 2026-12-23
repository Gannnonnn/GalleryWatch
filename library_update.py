import os,sys,json,hashlib,sqlite3,re,zipfile,collections,shutil,datetime,tempfile,subprocess,ctypes,functools,threading,queue
from pathlib import Path
from contextlib import closing
HERE=Path(__file__).resolve().parent
DATA=HERE/'data'
import time
def read_options():
 settings=HERE/'GalleryWatch.settings.json'
 if not settings.is_file():return {}
 return json.loads(settings.read_text(encoding='utf-8-sig'))
OPTIONS=read_options()
APP=Path(OPTIONS.get('Emm') or Path(os.environ['APPDATA'])/'exhentai-manga-manager')
BT=Path(OPTIONS.get('Torrents') or Path(os.environ['APPDATA'])/'BitComet'/'archive')
SRC=Path(OPTIONS.get('Downloads') or HERE/'unconfigured-downloads')
LIB=Path(OPTIONS.get('Library') or HERE/'unconfigured-library')
LOGDIR=HERE/'logs'
def validate_settings():
 for p in (SRC,LIB,APP):
  if not p.is_absolute() or not p.is_dir() or p.parent==p:raise ValueError('请先配置有效的下载、漫画库和 EMM 目录。')
 paths=[p.resolve() for p in (SRC,LIB,APP,BACK)]
 if any(a.is_relative_to(b) for i,a in enumerate(paths) for k,b in enumerate(paths) if i!=k):raise ValueError('目录不能重叠或互相包含。')
 if BACK.resolve()!=BACK or LOGDIR.resolve()!=LOGDIR:raise ValueError('缓存及日志目录不能指向程序外部。')
_run=threading.local()
def report(stage,done=0,total=0,detail=''):
 sink=getattr(_run,'sink',None)
 if sink:
  try:sink(stage,done,total,detail)
  except Exception:pass
def pulse(detail):
 if getattr(_run,'sink',None) and time.monotonic()-getattr(_run,'last',0)>=.5:
  _run.last=time.monotonic();_run.events.put(('pulse',detail))
def eventlog(events,action,fn):
 started=time.monotonic();target=LOGDIR/(datetime.datetime.now().strftime('%Y%m%d-%H%M%S-%f')+'.log')
 def sink(stage,done,total,detail):
  line=datetime.datetime.now().strftime('%H:%M:%S')+'  '+stage+(f'  {done}/{total}' if total else '')+'  '+str(detail).replace('\n',' ').replace('\r',' ')
  events.put(('line',(stage,done,total,detail,line)))
  if not getattr(_run,'failed',False):
   try:
    target.parent.mkdir(exist_ok=True)
    with target.open('a',encoding='utf-8') as f:f.write(line+'\n')
   except OSError:
    _run.failed=True;events.put(('warn','无法写入本地日志，仍可在窗口查看进度'))
 _run.sink=sink;_run.events=events;_run.failed=False
 try:
  report('开始',detail=action)
  result=fn()
  summary='，'.join(f'{k} {v} 条' for k,v in collections.Counter(x['status'] for x in result[0]).items()) if isinstance(result,tuple) else result
  report('完成',detail=f'{action}  耗时 {time.monotonic()-started:.1f} 秒  {summary}')
  events.put(('done',result))
 except Exception as exc:
  report('中止',detail=f'{action}  {exc}');events.put(('err',str(exc)))
 finally:_run.sink=None
def label(x):
 return 'GID '+x['gid']+'  '+Path(x.get('src',x.get('title',''))).name
def load(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def sha(b):return hashlib.sha1(b).hexdigest()
def ro(path):return sqlite3.connect(path.resolve().as_uri()+'?mode=ro',uri=True)
def require(ok,msg):
 if not ok:raise ValueError(msg)
def decode(b):
 i=0;infohash=None
 def val(depth=0):
  nonlocal i,infohash
  require(depth<64,'种子嵌套异常')
  c=b[i];i+=1
  if c==105:
   end=b.index(b'e',i);x=int(b[i:end]);i=end+1;return x
  if c in (100,108):
   x={} if c==100 else []
   while b[i]!=101:
    if c==108:x.append(val(depth+1))
    else:
     k=val(depth+1);start=i;require(k not in x,'重复键');x[k]=val(depth+1)
     if depth==0 and k==b'info':infohash=sha(b[start:i])
   i+=1;return x
  end=b.index(b':',i-1);n=int(b[i-1:end]);require(n>=0,'长度异常');i=end+1+n;return b[end+1:i]
 obj=val();require(i==len(b),'种子长度异常');return infohash,obj[b'info']
def verify(path,info):
 size=info[b'piece length'];pieces=info[b'pieces'];require(0<size<=64*1024*1024,'分块异常')
 if len(pieces)!=20*((path.stat().st_size+size-1)//size):return False
 with path.open('rb') as f:
  for i in range(0,len(pieces),20):
   pulse(f"BT 分块 {i//20+1}/{len(pieces)//20}")
   if hashlib.sha1(f.read(size)).digest()!=pieces[i:i+20]:return False
  return not f.read(1)
def images(z):
 names=[n for n in z.namelist() if '__MACOSX' not in n and Path(n).suffix.lower() in {'.jpg','.jpeg','.png','.gif','.webp','.avif'}]
 require(names and len(set(names))==len(names),'图片目录异常')
 cmp=ctypes.windll.shlwapi.StrCmpLogicalW
 return sorted(names,key=functools.cmp_to_key(lambda a,b:cmp(a,b)))
def validate_zip(z):
 for number,entry in enumerate(z.infolist(),1):
  try:
   pulse(f'CRC 检查 {number}/{len(z.filelist)}')
   with z.open(entry) as f:
    while f.read(1024*1024):pass
  except Exception as exc:
   reason='CRC 校验失败' if 'Bad CRC-32' in str(exc) else 'ZIP 读取失败'
   raise ValueError(f'{reason} · 第 {number} 项 {entry.filename} · {type(exc).__name__}: {exc}') from exc
def fingerprint(p):
 with zipfile.ZipFile(p) as z:
  ns=images(z);cover=z.read(ns[0]);return len(ns),sha(z.read(ns[7] if len(ns)>8 else ns[0])),sha(cover)
def rows(base):
 with closing(ro(base/'database.sqlite')) as db:
  db.row_factory=sqlite3.Row
  return [dict(r) for r in db.execute('select * from Mangas')]
def gid(r):
 a=re.search(r'/g/(\d+)/',r['url'] or '');return a[1] if a else ''
def identical(a,b):
 if a.stat().st_size!=b.stat().st_size:return False
 with a.open('rb') as x,b.open('rb') as y:
  while True:
   block=x.read(2097152)
   if block!=y.read(2097152):return False
   if not block:return True
READY=('可更新','仅同步数据库')
TEMP_EXT={'.bc!','.part','.tmp','.crdownload','.download','.aria2','.partial'}
def cbz_source(p):
 return p.suffix.casefold()=='.cbz' and not p.is_symlink() and p.is_file()
def inventory(root):
 found=collections.defaultdict(list);other=[];pending=0
 for p in sorted(root.iterdir(),key=lambda p:p.name.casefold()):
  if p.is_symlink() or p.is_junction() or p.name.casefold() in {'.sync','desktop.ini','thumbs.db'}:continue
  if p.suffix.casefold() in TEMP_EXT:pending+=1;continue
  if cbz_source(p):found[p.stat().st_size].append(p)
  elif p.is_dir() or p.is_file():other.append(p)
 return found,other,pending
def torrent_name(info):
 return info.get(b'name.utf-8',info.get(b'name',b'')).decode('utf8','replace')
def multi_verify(p,info):
 files=info[b'files'];piece=info[b'piece length'];expected=info[b'pieces']
 require(0<piece<=64*1024*1024,'分块异常')
 with zipfile.ZipFile(p) as z:
  ns=images(z)
  if len(ns)!=len(files):return False
  names=[f.get(b'path.utf-8',f[b'path'])[-1].decode('utf8','replace') for f in files]
  by_name={Path(n).name:n for n in ns}
  if len(by_name)==len(ns) and set(names)==set(by_name):ordered=[by_name[n] for n in names]
  else:ordered=ns
  digest=hashlib.sha1();used=offset=0
  for k,(entry,n) in enumerate(zip(files,ordered)):
   if z.getinfo(n).file_size!=entry[b'length']:return False
   pulse(f'多文件 BT 分块 {k+1}/{len(files)}')
   with z.open(n) as stream:
    while chunk:=stream.read(min(1048576,piece-used)):
     digest.update(chunk);used+=len(chunk)
     if used==piece:
      if digest.digest()!=expected[offset:offset+20]:return False
      offset+=20;used=0;digest=hashlib.sha1()
  return expected[offset:]==(digest.digest() if used else b'')
def match_cbz(info,found,other):
 files=info.get(b'files',[info]);name=torrent_name(info)
 if len(files)>1:
  candidates=[p for group in found.values() for p in group if p.stem.casefold()==name.casefold() and cbz_source(p)]
  if not candidates:
   folder=next((p for p in other if p.is_dir() and p.name.casefold()==name.casefold()),None)
   if folder and any(f.suffix.casefold()=='.bc!' for f in folder.rglob('*')):raise ValueError('BT 下载未完成 · '+name)
   raise ValueError('请整理为同名 CBZ · '+name+'.cbz')
  require(len(candidates)==1 and multi_verify(candidates[0],info),'多文件分块不符 · 请检查图片数量、顺序和原始文件。')
  return candidates[0]
 if b'path' in files[0]:name=files[0][b'path'][-1].decode('utf8','replace')
 size=files[0][b'length']
 matches=[q for q in found.get(size,[]) if cbz_source(q) and verify(q,info)]
 if not matches:
  if name and Path(name).name==name and (SRC/(name+'.bc!')).is_file():raise ValueError('BT 下载未完成 · '+name+'.bc!')
  hints=[p.name for p in other if p.is_file() and p.stat().st_size==size and verify(p,info)]
  if hints:raise ValueError('请整理为 CBZ · BT 分块通过，请将下列文件整理为 CBZ。\n'+'\n'.join(hints))
  raise ValueError('未匹配原始 CBZ · 请检查是否下载完成、已改为 .cbz 并放在下载目录顶层。若重新压缩或更改了内部文件，原种子分块校验将无法匹配。')
 require(len(matches)==1,'多个相同 CBZ · 请只保留一个候选文件。')
 return matches[0]
def resolve_target(x,by_gid,by_job,meta):
 g=x['gid'];existing=by_gid.get(g,[]);tasks=by_job.get(g,[])
 if existing:
  r=existing[0];dest=Path(r['filepath'])
  x.update(title=r['title'] or dest.name,dest=str(dest),pages=r['pageCount'],id=r['id'])
  if len(existing)>1:
   x.update(status='库内同 GID 多条',detail='同一新版已有多条记录，请核对。\n'+'\n'.join(t['filepath'] for t in existing))
  elif not r['exist'] or not dest.is_file():
   x.update(status='库内文件缺失',detail='EMM 已有新版 GID，但文件缺失或记录已失效。请检查路径。')
  else:
   x.update(status='新版已入库',detail='EMM 已登记该新版 GID，文件存在。已跳过重复入库，未重新校验压缩包。')
  return None
 if not tasks:
  x.update(title=meta.get(g,{}).get('title') or '历史提交记录',status='无对应更新任务',detail='未在库内或待更新清单找到该版本，请重新检查更新。')
  return None
 if len(tasks)>1:
  x.update(title=tasks[0]['title'],status='多个旧版对应同一新版',detail='请核对旧版本。\n'+'\n'.join(str(t['old_gid'])+'  '+t['title'] for t in tasks))
  return None
 j=tasks[0];x.update(title=j['title'],oldgid=str(j['old_gid']))
 return j
def archive_title(s):
 import unicodedata
 return ''.join(c for c in unicodedata.normalize('NFKC',s or '').casefold() if c.isalnum())
def archive_shape(p):
 with zipfile.ZipFile(p) as z:
  names=images(z)
  return len(names),sum(z.getinfo(n).file_size for n in names)
def match_archive(a,found):
 titles={archive_title(a.get(k)) for k in ('title','title_jpn')}-{''}
 shape=int(a['filecount']),int(a['filesize'])
 matches=[]
 for paths in found.values():
  for p in paths:
   if not cbz_source(p) or not (archive_title(p.stem) in titles or archive_title(re.sub(r'\s*\(\d+\)$','',p.stem)) in titles):continue
   try:
    if archive_shape(p)==shape:matches.append(p)
   except (zipfile.BadZipFile,ValueError):continue
 if len(matches)>1:
  valid=[]
  for p in matches:
   try:
    with zipfile.ZipFile(p) as z:validate_zip(z)
    valid.append(p)
   except (ValueError,zipfile.BadZipFile):continue
  matches=valid
 require(matches,'未匹配 Archive CBZ · 请核对文件名、图片页数及解压后图片总大小。')
 require(len(matches)==1,'多个 Archive CBZ · 请仅保留一个匹配包。')
 return matches[0]
def file_digest(p):
 with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def remember_archive(g):
 path=HERE/'GalleryWatch.archive'
 if not path.exists() or g not in path.read_text(encoding='utf-8-sig').splitlines():
  with path.open('a',encoding='utf8') as f:f.write(g+'\n')
def repair_path():
 return HERE/'GalleryWatch.repairs.json'
def prepare_retry(g):
 require(g.isdigit() and g in (HERE/'GalleryWatch.fallback').read_text().splitlines(),'不在补下名单')
 repairs=load(repair_path())
 item=repairs[g];h=item['ih']
 require(re.fullmatch('[0-9a-fA-F]{40}',h),'种子标识无效')
 sent=(HERE/'GalleryWatch.sent').read_text(encoding='utf-8-sig').splitlines()
 require((g,h) in zip(sent[::2],sent[1::2]),'BT 任务已变更')
 meta=sources()[1][g]
 require(str(meta['gid'])==g and any(t['hash']==h for t in meta['torrents']),'版本信息已变化')
 p=Path(item['src'])
 require(p.parent==SRC and p.suffix.lower()=='.cbz' and p.resolve().parent==SRC.resolve() and not p.resolve().is_relative_to(LIB.resolve()),'路径不安全')
 found=inventory(SRC)[0]
 try:
  other=match_archive(meta,found)
  with zipfile.ZipFile(other) as z:validate_zip(z)
 except (ValueError,zipfile.BadZipFile):pass
 else:
  remember_archive(g)
  return 3
 if not OPTIONS.get('DeleteBad',False) or not p.exists():return 0
 require(cbz_source(p) and p.stat().st_nlink==1,'非独立下载文件')
 stat=p.stat()
 ih,info=decode((BT/(h+'.torrent')).read_bytes())
 require(ih==h and (multi_verify(p,info) if len(info.get(b'files',[]))>1 else verify(p,info)),'文件不再对应原种子')
 require(not any(Path(r['filepath']).resolve()==p.resolve() for r in rows(APP) if r['filepath'] and Path(r['filepath']).name.casefold()==p.name.casefold()),'EMM 正在使用此文件')
 try:
  count,size=archive_shape(p)
  if count==int(meta['filecount']) and (not int(meta.get('filesize') or 0) or size==int(meta['filesize'])):
   with zipfile.ZipFile(p) as z:validate_zip(z)
   return 4
 except (ValueError,zipfile.BadZipFile,EOFError):pass
 now=p.stat()
 require((stat.st_ino,stat.st_size,stat.st_mtime_ns)==(now.st_ino,now.st_size,now.st_mtime_ns) and cbz_source(p),'文件已变化')
 p.unlink()
 return 0
def pending_gids():
 raw=subprocess.check_output([str(HERE/'GalleryWatch-1.9.1.exe'),'--pending-gids'],creationflags=subprocess.CREATE_NO_WINDOW,timeout=30)
 ids=json.loads(raw)
 require(isinstance(ids,list) and all(isinstance(g,str) and g.isdigit() for g in ids),'主窗口更新清单异常')
 return list(dict.fromkeys(ids))
def scan(progress=print,selected=None):
 targets=pending_gids()
 if selected is not None:
  require(selected and set(selected)<=set(targets),'EMM 已发生变化，请重新核验。')
  targets=[g for g in targets if g in selected]
 ledger=HERE/'GalleryWatch.sent'
 sent=ledger.read_text(encoding='utf-8-sig').splitlines() if ledger.exists() else []
 require(len(sent)%2==0,'提交记录不完整')
 archive=HERE/'GalleryWatch.archive'
 completed=set(archive.read_text(encoding='utf-8-sig').splitlines()) if archive.exists() else set()
 hashes=collections.defaultdict(set)
 for g,h in zip(sent[::2],sent[1::2]):hashes[g].add(h)
 jobs,meta=sources()
 records=rows(APP);known_meta=metadata_map(APP)
 by_gid=collections.defaultdict(list);by_job=collections.defaultdict(list)
 for r in records:by_gid[gid(r)].append(r)
 for j in jobs.values():by_job[str(j['new_gid'])].append(j)
 found,other,pending=inventory(SRC)
 repairs=load(repair_path()) if repair_path().exists() else {}
 out=[];queue_items=[]
 for g in targets:
  h=next(iter(hashes[g]),'')
  x={'gid':g,'ih':h,'status':'待核实','title':g};out.append(x)
  try:
   j=resolve_target(x,by_gid,by_job,meta)
   if j is not None:
    if g in completed:
     x['archive']=True
    elif not hashes[g]:
     if (HERE/('GalleryWatch.sent.'+g+'.pending')).exists():x.update(status='BT 提交结果不明',detail='请在 BitComet 中确认任务状态，已跳过自动补下。')
     else:x.update(status='无 BT 提交记录',detail='可能尚未提交、通过 Archive 下载或手动获取。无法用 BT 分块确认文件，已跳过。请先核对下载来源。')
     j=None
    else:
     require(len(hashes[g])==1,'同一新版有多个种子记录')
     require(re.fullmatch('[0-9A-Fa-f]{40}',h),'提交记录格式异常')
  except Exception as e:
   x['detail']=str(e);x['status']=str(e).split(' · ')[0] if isinstance(e,ValueError) else type(e).__name__
   j=None
  if x['status']!='新版已入库':queue_items.append((x,j))
 total=len(queue_items)
 report('核验下载',0,total,'待处理 %d 条，其中无 BT 提交记录 %d 条'%(total,sum(not hashes[x['gid']] for x,j in queue_items)) if total else '没有待处理任务')
 for idx,(x,j) in enumerate(queue_items):
  g,h=x['gid'],x['ih']
  try:
   if j is None:
    report('核验下载',idx+1,total,label(x)+'  '+x['status'])
    progress(f'{idx+1} / {total}')
    continue
   report('核验下载',idx,total,'正在匹配 GID '+g)
   old=[r for r in records if r['exist'] and gid(r)==x['oldgid'] and str(r['id'])==j['row_id']]
   require(len(old)==1,'旧条目已变更');r=old[0];p=Path(r['filepath']);require(r['status']=='tagged','原条目标注状态异常');x.update(dest=str(p),id=r['id'],oldhash=r['hash'],oldpages=r['pageCount'],oldcover=r['coverHash'])
   require(p.resolve().is_relative_to(LIB.resolve()) and p.is_file() and not p.is_symlink(),'旧文件路径异常')
   retry=repairs.get(g,{}).get('ih')==h
   if not x.get('archive'):
    try:
     ih,info=decode((BT/(h+'.torrent')).read_bytes());require(ih==h,'种子哈希不符')
     q=match_cbz(info,found,other)
     x['multi']=len(info.get(b'files',[]))>1
    except (FileNotFoundError,ValueError) as error:
     if not retry and not (isinstance(error,FileNotFoundError) or str(error).startswith(('未匹配原始 CBZ','请整理为 CBZ','请整理为同名 CBZ'))):raise
     if g not in meta:raise
     try:q=match_archive(meta[g],found)
     except ValueError as reason:
      if retry:
       x.update(fallback=True,status='等待 Archive',detail='旧包已移除，等待原图 CBZ。确认未付款后再补下。')
       report('核验下载',idx+1,total,label(x)+'  '+x['detail']);progress(f'{idx+1} / {total}')
       continue
      if str(reason).startswith('多个'):raise
      raise error
     x['archive']=True
   if x.get('archive'):
    require(g in meta,'缺新版元数据')
    q=match_archive(meta[g],found)
    x.update(digest=file_digest(q),detail='Archive · 标题、页数、解压图片字节数唯一匹配。')
   x.update(src=str(q))
   report('核验下载',idx,total,label(x))
   require(g in meta,'缺新版元数据');a=meta[g]
   require(str(a['gid'])==g and a['token']==j['new_token'] and str(a.get('first_gid') or g)==str(j['first_gid']) and str(a.get('current_gid') or g)==g and str(a.get('expunged')).lower() in ('false','0','none'),'版本链不符')
   if not x.get('archive'):require(any(t['hash']==h for t in a['torrents']),'种子与版本不符')
   x['online']=int(a['filecount']);expected_bytes=int(a.get('filesize') or 0)
   try:
    n,nh,ch=fingerprint(q);x.update(pages=n,newhash=nh,cover=ch,changed=nh!=r['hash'],cover_changed=ch!=r['coverHash'])
    require(x['online']==n,'新版页数不符：包内 %d / 线上 %d'%(n,x['online']))
    with zipfile.ZipFile(q) as z:
     actual_bytes=sum(z.getinfo(k).file_size for k in images(z))
     require(not expected_bytes or expected_bytes==actual_bytes,'图片总大小不符：包内 %d / 线上 %d'%(actual_bytes,expected_bytes))
     validate_zip(z)
   except (ValueError,zipfile.BadZipFile,EOFError,RuntimeError,NotImplementedError) as exc:
    if x.get('archive'):raise
    repairs[g]=dict(ih=h,src=str(q))
    x.update(fallback=True,status='待补下 Archive',detail='待补下 Archive · '+str(exc)+'。点击上方“补下 Archive”。')
    report('核验下载',idx+1,total,label(x)+'  '+x['detail']);progress(f'{idx+1} / {total}')
    continue
   if x.get('archive') and g not in completed:remember_archive(g)
   repairs.pop(g,None)
   require(not any(y['hash']==nh and y['id']!=r['id'] for y in records),'与其他条目标识冲突')
   x['merge_gid']=merge_target(x,a,known_meta)
   x['sync']=identical(p,q)
   actual=fingerprint(p)
   if actual[1]!=r['hash']:
    with zipfile.ZipFile(p) as z:
     ns=images(z)
     require(x['merge_gid']==x['oldgid'] and actual[1]==nh and actual[0]==r['pageCount'] and actual[2]==r['coverHash'] and p.stat().st_size==r['bundleSize'] and len(ns)>8 and Path(ns[0]).stem.lower()=='cover' and sha(z.read(ns[6]))==r['hash'],'旧档差异：书籍哈希')
    x['diskhash']=actual[1]
   x.update(oldpages=actual[0],oldcover=actual[2],oldsize=p.stat().st_size)
   if OPTIONS.get('PreserveCover',True) and actual[2]!=r['coverHash'] and r['coverHash'] and Path(r['coverPath'] or '').is_file():
    x.update(keep_cover=True,cover_changed=False)
   x['status']='仅同步数据库' if x['sync'] else '可更新'
   if not x.get('archive') and (x.get('multi') or x.get('keep_cover')):x['detail']=x['status']
   if x.get('keep_cover'):x['detail']=x.get('detail','')+' 保留自选封面。'
   if x.get('diskhash'):x['detail']='旧包含独立封面，第 7 张与 EMM 书籍标识一致。'
   if x.get('merge_gid'):x['detail']=x.get('detail','')+' 同一版本链，合并历史元数据 GID '+x['merge_gid']
   if x.get('multi'):x['detail']=x.get('detail','')+' 多文件分块校验通过。'
   if x.get('archive'):x['detail']+=' CRC 通过 · '+x['status']
  except Exception as e:
   x['detail']=str(e);x['status']=str(e).split(' · ')[0] if isinstance(e,ValueError) else type(e).__name__
  report('核验下载',idx+1,total,label(x)+'  '+x.get('detail',x['status']))
  progress(f'{idx+1} / {total}')
 if selected is None:
  journal(repair_path(),repairs)
  save(HERE/'GalleryWatch.fallback', ''.join(x['gid']+'\n' for x in out if x.get('fallback')).encode())
 return out,other,pending
def save(p,b):
 if p.is_relative_to(BACK) or p.parent==HERE:
  root=p.parent
 else:
  root=BACK
  root.mkdir(parents=True,exist_ok=True)
 if cross_volume(root,p):
  # Existing database files use the journalled path in publish().
  with p.open('xb') as f:f.write(b);f.flush();os.fsync(f.fileno())
  return
 with tempfile.NamedTemporaryFile(dir=root,suffix='.tmp',delete=False) as f:
  tmp=Path(f.name)
 try:
  with tmp.open('wb') as f:f.write(b);f.flush();os.fsync(f.fileno())
  os.replace(tmp,p)
 finally:tmp.unlink(missing_ok=True)
def journal(path,j):
 save(path,json.dumps(j,ensure_ascii=False,indent=2).encode())
def closed():
 import csv
 ps=subprocess.check_output(['tasklist.exe','/FO','CSV','/NH'],creationflags=subprocess.CREATE_NO_WINDOW).decode('mbcs','replace')
 require(not any('exhentai-manga-manager' in r[0].lower() for r in csv.reader(ps.splitlines()) if r),'请先完全退出 EMM，包括系统托盘')
def backup(base,folder):
 folder.mkdir(parents=True,exist_ok=False)
 for n in ['database.sqlite','metadata.sqlite']:
  with closing(ro(base/n)) as a,closing(sqlite3.connect(folder/n)) as b:a.backup(b)
 shutil.copy2(base/'collectionList.json',folder/'collectionList.json')
def snapshot(base):
 return {n:sha((base/n).read_bytes()) for n in ['database.sqlite','metadata.sqlite','collectionList.json']}
def same_database(base,folder):
 if (base/'collectionList.json').read_bytes()!=(folder/'collectionList.json').read_bytes():return False
 for name,table in [('database.sqlite','Mangas'),('metadata.sqlite','Metadata')]:
  with closing(ro(folder/name)) as db:
   db.execute('ATTACH DATABASE ? AS live',((base/name).as_uri()+'?mode=ro',))
   for a,b in [('main','live'),('live','main')]:
    if db.execute(f'SELECT * FROM {a}.{table} EXCEPT SELECT * FROM {b}.{table} LIMIT 1').fetchone():return False
 return True
def old_fingerprint(x):
 return x['oldpages'],x.get('diskhash',x['oldhash']),x['oldcover']
def merge_target(x,a,meta):
 h=x['newhash']
 if x['oldhash']==h or h not in meta:return None
 owner=meta[h]
 allowed={x['gid'],x['oldgid'],str(a.get('first_gid') or '')}
 require(owner and owner in allowed,'元数据冲突 · 书籍标识关联其他来源 GID '+(owner or '未知'))
 return owner
def metadata_map(base):
 with closing(ro(base/'metadata.sqlite')) as db:
  db.row_factory=sqlite3.Row
  return {r['hash']:gid(r) for r in db.execute('select hash,url from Metadata')}
def replace_retry(src,dest):
 import time
 for delay in (0,.25,.75,1.5,3):
  if delay:
   report('文件占用重试',detail=f'{Path(dest).name}  等待 {delay} 秒');time.sleep(delay)
  try:os.replace(src,dest);return
  except PermissionError:
   if delay==3:raise
def download_path(src):
 return src.parent==SRC and src.suffix.casefold()=='.cbz' and not src.is_symlink() and src.resolve().parent==SRC.resolve() and not src.resolve().is_relative_to(LIB.resolve())
def file_stamp(p):
 st=p.stat()
 return st.st_ino,st.st_size,st.st_mtime_ns,st.st_nlink
def cleanup_downloads(plans):
 records=rows(APP)
 by_id={r['id']:r for r in records}
 protected={Path(r['filepath']) for r in records if r['filepath']}
 removed=skipped=amount=0
 work=[]
 for plan in plans:
  if plan.resolve().parent.parent!=BACK.resolve() or plan.name!='plan.json' or plan.is_symlink():continue
  batch=load(plan)
  if batch['state']!='done' or Path(batch['base']).resolve()!=APP.resolve():continue
  for x in batch['items']:
   if not x.get('cleaned') and Path(x['src']).is_file():work.append((plan,batch,x))
 for idx,(plan,batch,x) in enumerate(work):
  src=Path(x['src']);dest=Path(x['dest'])
  report('清理下载副本',idx,len(work),label(x))
  try:
   require(download_path(src) and cbz_source(src) and src not in protected,'非独立下载副本')
   require(dest.is_file() and not dest.is_symlink() and dest.resolve().is_relative_to(LIB.resolve()) and not dest.samefile(src),'库内文件路径异常')
   r=by_id.get(x['id'])
   require(r and r['exist'] and gid(r)==x['gid'] and r['hash']==x['newhash'] and Path(r['filepath'])==dest,'当前 EMM 条目不匹配')
   before=file_stamp(src);target=file_stamp(dest)
   require(before[3]==1 and before[1]==target[1] and before[1]>0,'大小不同或存在硬链接')
   require(fingerprint(dest)==(x['pages'],x['newhash'],x['cover']),'库内文件已变化')
   digest=file_digest(dest)
   require(digest==x.get('installed_digest',x.get('digest',digest)) and digest==file_digest(src),'文件内容不同')
   require(load(plan)['state']=='done','批次状态已变化')
   x.update(installed_digest=digest,cleanup_planned=True)
   journal(plan,batch)
   require(file_stamp(src)==before and file_stamp(dest)==target and download_path(src),'核验期间文件发生变化')
   src.unlink()
   removed+=1;amount+=before[1];x['cleaned']=True
   try:journal(plan,batch)
   except OSError as e:report('清理记录保存失败',detail=str(e))
   report('清理下载副本',idx+1,len(work),'已删除 '+src.name)
  except Exception as e:
   skipped+=1;report('跳过清理',idx+1,len(work),src.name+'  '+str(e))
 return f'已清理 {removed} 个下载副本，共 {amount/1048576:.1f} MiB，跳过 {skipped} 个。'
def restore_download(item,dest):
 src=Path(item['src'])
 if not item.get('cleanup_planned'):return
 if src.exists():
  require(download_path(src) and file_digest(src)==item['installed_digest'],'下载路径已被其他文件占用，请先移开该文件再还原')
  return
 require(download_path(src),'恢复下载路径异常')
 with dest.open('rb') as inp,src.open('xb') as out:
  shutil.copyfileobj(inp,out)
 require(file_digest(src)==item['installed_digest'],'恢复下载副本校验失败')
def discard_copies(folder,allow_preparing=False):
 plan=folder/'plan.json'
 require(folder.resolve().parent==BACK.resolve() and not folder.is_symlink() and not folder.is_junction() and not plan.is_symlink(),'批次路径异常')
 j=load(plan)
 require(Path(j['base']).resolve()==APP.resolve(),'批次数据库不符')
 require(j['state'] in ('done','restored') or (allow_preparing and j['state']=='preparing' and not list(folder.glob('*.old'))),'批次未完成，保留恢复文件')
 names=['database.sqlite','metadata.sqlite','collectionList.json']
 for i in range(len(j['items'])):names.extend([str(i)+'.old',str(i)+'.part'])
 require(all(not (folder/n).is_symlink() for n in names),'批次内有链接')
 j['no_restore']=True;journal(plan,j)
 for n in names:(folder/n).unlink(missing_ok=True)
 if j.get('forward'):
  stage=folder/'next'
  if stage.exists():
   require(not stage.is_symlink() and not stage.is_junction(),'临时数据库路径异常')
   for n in ('database.sqlite','metadata.sqlite','collectionList.json'):(stage/n).unlink(missing_ok=True)
   stage.rmdir()
 j['copies_removed']=True;journal(plan,j)
def finish_import(pairs,folder,check=closed):
 require(not folder.exists(),'批次目录已存在')
 try:
  apply(pairs,APP,folder,check)
 except Exception:
  if (folder/'plan.json').exists() and load(folder/'plan.json')['state'] in ('restored','preparing'):
   try:discard_copies(folder,True)
   except Exception as e:report('临时文件清理失败',detail=str(e))
  raise
 return finish_cleanup(folder)
def finish_cleanup(folder):
 try:summary=cleanup_downloads([folder/'plan.json']) if OPTIONS.get('Cleanup',False) else '已保留下载副本。'
 except Exception as e:summary='下载副本清理未完成，可稍后重试。'+str(e)
 try:
  report('清理临时文件',detail='移除临时数据库及合集副本')
  discard_copies(folder)
 except Exception as e:summary+=' 临时文件清理失败：'+str(e)
 return summary
def rollback(folder,automatic=False):
 j=load(folder/'plan.json');base=Path(j['base'])
 require(not j.get('no_restore') and j['state'] in ('applying','done','restoring'),'该批次无法还原')
 if base.resolve()==APP.resolve():
  require(folder.resolve().parent==BACK.resolve(),'备份目录异常')
  for i,x in enumerate(j['items']):
   require(x['backup']==str(i)+'.old' and x['temp']==str(i)+'.part' and Path(x['dest']).resolve().is_relative_to(LIB.resolve()),'还原路径异常')
 for n in ['database.sqlite','metadata.sqlite']:
  require(not any((base/(n+ext)).exists() for ext in ['-wal','-shm','-journal']),'数据库正在使用或存在日志')
 same=same_database(base,folder)
 if not same and not automatic:
  require(snapshot(base)==j.get('after',j.get('recovery_snapshot')),'数据库与预期不一致，已停止以保护后续编辑')
 if not automatic:
  for item in j['items']:
   if item.get('sync') and item.get('cleanup_planned') and not Path(item['src']).exists():
    dest=Path(item['dest'])
    require(dest.is_file() and file_digest(dest)==item['installed_digest'],'仅同步条目的文件已变化，停止还原')
    restore_download(item,dest)
 if j['state']!='restoring':
  j.update(state='restoring',restored_files=[],recovery_snapshot=snapshot(base));journal(folder/'plan.json',j)
 errors=[]
 todo=[x for x in reversed(j['items']) if not x.get('sync') and x['backup'] not in j['restored_files']]
 report('还原检查',detail=folder.name)
 for idx,item in enumerate(todo):
  report('还原文件',idx,len(todo),label(item))
  dest=Path(item['dest']);old=folder/item['backup']
  if item.get('sync') or item['backup'] in j['restored_files']:continue
  try:
   if old.exists():
    tmp=folder/(old.name+'.restore')
    if dest.exists() and not automatic and not identical(old,dest):
     if item.get('installed_digest'):
      require(file_digest(dest)==item['installed_digest'],'目标文件已变化，停止覆盖')
      restore_download(item,dest)
     else:require(Path(item['src']).is_file() and identical(dest,Path(item['src'])),'目标已变化或下载源已移走，停止覆盖')
    require(fingerprint(old)==old_fingerprint(item),'备份标识异常')
    shutil.copy2(old,tmp);require(identical(old,tmp),'还原副本不一致')
    replace_retry(tmp,dest)
   else:
    require(dest.is_file() and fingerprint(dest)==old_fingerprint(item),'原文件不匹配且无备份')
   j['restored_files'].append(item['backup']);journal(folder/'plan.json',j)
  except Exception as e:
   report('还原失败',idx,len(todo),label(item)+'  '+str(e))
   errors.append(f"{item['backup']} / GID {item['gid']} / {dest.name}: {e}")
 report('还原文件',len(todo)-len(errors),len(todo),f'失败 {len(errors)} 项')
 if errors:
  j['errors']=errors;journal(folder/'plan.json',j)
  raise RuntimeError('仍有 %d 项未恢复，保留原备份。关闭占用文件的程序后重试还原。\n'%len(errors)+'\n'.join(errors[:3]))
 report('还原数据库',detail='数据库与备份一致，无需写入' if same else '正在恢复数据库与合集')
 if not same:
  for n in ['database.sqlite','metadata.sqlite','collectionList.json']:
   save(base/n,(folder/n).read_bytes())
 require(same_database(base,folder),'还原后数据复核未通过')
 j.update(state='restored',errors=[]);journal(folder/'plan.json',j)
def update_db(base,pairs):
 col=base/'collectionList.json';groups=load(col);changes={};stamp=datetime.datetime.now(datetime.timezone.utc).strftime('%Y-%m-%d %H:%M:%S.000 +00:00')
 with closing(sqlite3.connect(base/'database.sqlite',timeout=3)) as db:
  db.row_factory=sqlite3.Row;db.execute('ATTACH DATABASE ? AS md',(str(base/'metadata.sqlite'),));db.execute('BEGIN IMMEDIATE')
  for idx,(x,a) in enumerate(pairs):
   report('数据库写入',idx,len(pairs),label(x))
   r=db.execute('select * from Mangas where id=?',(x['id'],)).fetchone()
   require(r and r['hash']==x['oldhash'] and r['filepath']==x['dest'] and gid(r)==x['oldgid'],'旧记录已变更')
   h=x['newhash'];require(not db.execute('select 1 from Mangas where id!=? and (hash=? or url like ?)',(x['id'],h,'%/g/'+x['gid']+'/%')).fetchone(),'新版已存在或 hash 冲突')
   existing=db.execute('select url from md.Metadata where hash=?',(h,)).fetchone()
   owner=merge_target(x,a,{h:gid(existing)} if existing else {})
   require(owner==x.get('merge_gid'),'目标元数据已变化，请重新核验')
   if owner:
    require(not any(h in group['list'] for group in groups),'目标标识已在合集中，请复核')
    report('合并历史元数据',idx,len(pairs),'GID '+owner+' → '+x['gid'])
    db.execute('DELETE FROM md.Metadata WHERE hash=?',(h,))
   p=Path(x.get('staged_path',x['dest']));st=p.stat();url='https://exhentai.org/g/'+x['gid']+'/'+a['token']+'/'
   tags=collections.defaultdict(list)
   for t in a['tags']:
    key,sep,value=t.partition(':');tags[key if sep else 'other'].append(value if sep else key)
   values=dict(hash=h,url=url,title=a['title'],title_jpn=a['title_jpn'] or '',filecount=int(a['filecount']),filesize=int(a['filesize']),posted=int(a['posted']),category=a['category'],tags=json.dumps(tags,ensure_ascii=False),status='tagged',updatedAt=stamp,mark=r['mark'],rating=r['rating'])
   fields=dict(values,pageCount=x['pages'],coverHash=r['coverHash'] if x.get('keep_cover') else x['cover'],coverPath=x.get('newcover',r['coverPath']),bundleSize=st.st_size,mtime=datetime.datetime.fromtimestamp(st.st_mtime,datetime.timezone.utc).isoformat(timespec='milliseconds').replace('+00:00','Z'))
   db.execute('UPDATE Mangas SET '+','.join(k+'=?' for k in fields)+' where id=?',(*fields.values(),x['id']))
   if not db.execute('UPDATE md.Metadata SET '+','.join(k+'=?' for k in values)+' where hash=?',(*values.values(),r['hash'])).rowcount:
    values['createdAt']=stamp
    db.execute('INSERT INTO md.Metadata ('+','.join(values)+') VALUES ('+','.join('?' for k in values)+')',tuple(values.values()))
   if h!=r['hash']:changes[r['hash']]=h
  report('数据库写入',len(pairs),len(pairs),'条目已处理，等待事务提交')
  report('合集与完整性检查',detail=f'迁移 {len(changes)} 个书籍标识')
  for g in groups:
   before=g['list'];after=[changes.get(h,h) for h in before]
   require(len(set(before))==len(set(after)),'合集引用冲突');g['list']=after
  for schema in ['main','md']:require(db.execute('pragma '+schema+'.quick_check').fetchone()[0]=='ok','数据库完整性异常')
  if changes:save(col,json.dumps(groups,ensure_ascii=False,indent=2).encode('utf8'))
  db.commit();report('数据库已提交',detail=f'{len(pairs)} 条')
def cross_volume(src,dest):
 return src.stat().st_dev!=dest.parent.stat().st_dev
def write_target(src,dest,plan,j):
 # Keep the verified source until commit. Reject replacement files on resume.
 st=dest.stat()
 require(st.st_nlink==1 and not dest.is_symlink() and st.st_ino,'目标必须是独立文件')
 mark=[str(dest),st.st_dev,st.st_ino]
 require(j.get('writing',mark)==mark,'中断后目标文件已被替换')
 with src.open('rb') as inp,dest.open('r+b') as out:
  live=os.fstat(out.fileno())
  require((live.st_dev,live.st_ino,live.st_nlink)==(st.st_dev,st.st_ino,1),'目标已变更')
  j['writing']=mark;journal(plan,j)
  shutil.copyfileobj(inp,out,1024*1024)
  out.truncate();out.flush();os.fsync(out.fileno())
 shutil.copystat(src,dest)
 require(file_digest(src)==file_digest(dest),'跨盘写入复核失败')
 del j['writing'];journal(plan,j)
def publish(folder,base,check):
 plan=folder/'plan.json';j=load(plan);stage=folder/'next'
 require(j.get('forward') and j['state']=='applying' and Path(j['base']).resolve()==base.resolve(),'不是可继续的批次')
 require(folder.resolve().parent==BACK.resolve() and not stage.is_symlink() and not stage.is_junction(),'临时目录异常')
 def verify_db():
  check()
  for name in ('database.sqlite','metadata.sqlite'):
   require(not any((base/(name+ext)).exists() for ext in ('-journal','-wal','-shm')),'请退出 EMM 并检查数据库日志')
  require(snapshot(stage)==j['target'],'临时数据库不完整')
  for name,h in snapshot(base).items():
   require(j.get('writing',[None])[0]==str(base/name) or h in (j['before'][name],j['target'][name]),'EMM 数据在中断后已变更，未继续覆盖')
 verify_db()
 for idx,x in enumerate(j['items']):
  dest=Path(x['dest']);tmp=folder/(str(idx)+'.part')
  require(dest.resolve().is_relative_to(LIB.resolve()) and not dest.is_symlink() and dest.is_file(),'入库路径异常')
  report('提交文件',idx,len(j['items']),label(x))
  if not tmp.exists() or x.get('sync'):
   require(file_digest(dest)==x['installed_digest'],'新版缺失或已变化，请保留临时目录')
   continue
  require(not tmp.is_symlink() and file_digest(tmp)==x['installed_digest'],'待写入文件已变化')
  if cross_volume(tmp,dest):
   if j.get('writing',[None])[0]!=str(dest):
    if file_digest(dest)==x['installed_digest']:continue
    require(list(file_stamp(dest))==x['before_stamp'] and fingerprint(dest)==old_fingerprint(x),'原漫画在核验后已变化')
   write_target(tmp,dest,plan,j)
   continue
  require(list(file_stamp(dest))==x['before_stamp'] and fingerprint(dest)==old_fingerprint(x),'原漫画在核验后已变化')
  replace_retry(tmp,dest)
 verify_db()
 for name in ('metadata.sqlite','database.sqlite','collectionList.json'):
  if j.get('writing',[None])[0]==str(base/name) or sha((base/name).read_bytes())!=j['target'][name]:
   report('提交数据库',detail=name)
   if cross_volume(stage,base/name):write_target(stage/name,base/name,plan,j)
   else:save(base/name,(stage/name).read_bytes())
 require(snapshot(base)==j['target'],'数据库写入复核失败')
 j.update(state='done',no_restore=True);journal(plan,j)
def apply(pairs,base,folder,check=closed):
 report('预检查',detail=f'选中 {len(pairs)} 条，检查 EMM 和标识冲突')
 check();require(pairs and len({x['id'] for x,a in pairs})==len(pairs) and len({x['newhash'] for x,a in pairs})==len(pairs),'重复条目')
 for n in ['database.sqlite','metadata.sqlite']:
  require((base/n).is_file() and not any((base/(n+e)).exists() for e in ['-wal','-shm','-journal']),'请完全退出 EMM 并检查数据库日志')
 for x,a in pairs:require(cbz_source(Path(x["src"])),"下载源必须是 .cbz 文件，请整理后重新核验")
 known_meta=metadata_map(base)
 for x,a in pairs:
  require(merge_target(x,a,known_meta)==x.get('merge_gid'),'目标元数据已变化，请重新核验')
 report('暂存数据库与合集',detail=str(folder))
 before=snapshot(base);folder.mkdir(parents=True,exist_ok=False)
 j={'state':'preparing','forward':True,'before':before,'base':str(base),'items':[]};plan=folder/'plan.json';journal(plan,j)
 try:
  stage=folder/'next'
  backup(base,stage)
  for name in before:shutil.copy2(base/name,folder/name)
  require(snapshot(folder)==before,'EMM 数据已变化')
  for i,(x,a) in enumerate(pairs):
   dest=Path(x['dest']);src=Path(x['src']);tmp=folder/(str(i)+'.part')
   require((x.get('sync') or not dest.samefile(src)) and dest.is_file() and not dest.is_symlink(),'路径异常')
   x.update(before_stamp=list(file_stamp(dest)),temp=tmp.name);j['items'].append(x)
   report('准备文件',i,len(pairs),('仅同步数据库  ' if x.get('sync') else '复制到暂存目录  ')+label(x))
   if x.get("sync"):tmp=dest
   else:shutil.copy2(src,tmp)
   if x.get('archive'):
    report('准备文件',i,len(pairs),'复核 Archive 文件  '+label(x))
    require(str(a['gid'])==x['gid'] and archive_shape(tmp)==(int(a['filecount']),int(a['filesize'])) and file_digest(tmp)==x['digest'],'Archive 已变化，请重新核验')
   else:
    report('准备文件',i,len(pairs),'复核 BT 分块  '+label(x))
    ih,info=decode((BT/(x['ih']+'.torrent')).read_bytes())
    require(ih==x['ih'] and (multi_verify(tmp,info) if len(info.get(b'files',[]))>1 else verify(tmp,info)),'分块复核失败')
   require(fingerprint(tmp)==(x['pages'],x['newhash'],x['cover']),'新版已变化')
   if not x.get('sync'):require(dest.stat().st_size==x.get('oldsize',dest.stat().st_size) and fingerprint(dest)==old_fingerprint(x),'旧文件已变化')
   report('准备文件',i,len(pairs),'CRC 检查  '+label(x))
   with zipfile.ZipFile(tmp) as z:
    try:validate_zip(z)
    except ValueError as e:raise ValueError(f"GID {x['gid']} · {src.name}\n{e}") from e
    if x['cover_changed']:
     first=images(z)[0];cover=base/'cover'/('gw-'+x['cover']+Path(first).suffix.lower())
     if not cover.exists():save(cover,z.read(first))
     require(sha(cover.read_bytes())==x['cover'],'新封面冲突');x['newcover']=str(cover)
   x['installed_digest']=x['digest'] if x.get('archive') else file_digest(tmp)
   report('准备文件',i+1,len(pairs),'已通过  '+label(x))
  check();require(snapshot(base)==before,'EMM 数据在准备期间变更')
  staged=[(dict(x,staged_path=x['dest'] if x.get('sync') else str(folder/x['temp'])),a) for x,a in pairs]
  update_db(stage,staged)
  j.update(state='applying',target=snapshot(stage));journal(plan,j)
  publish(folder,base,check)
 except Exception as cause:
  report('更新中止',detail=str(cause))
  if j['state']=='preparing':journal(plan,j)
  if load(plan)['state']=='applying':
   raise RuntimeError('请保持 EMM 关闭，排除文件占用后点击“恢复中断批次”继续写入。'+str(cause)) from cause
  raise

def sources():
 jobs=load(DATA/'state.json')['jobs'] if (DATA/'state.json').exists() else {}
 meta=load(DATA/'import_meta.json') if (DATA/'import_meta.json').exists() else {}
 if (HERE/'GalleryWatch.json').exists():
  m=load(HERE/'GalleryWatch.json')['meta'];jobs={}
  for r in rows(APP):
   old=gid(r);v=m.get(old,{})
   new=str(v.get('current_gid',''))
   if not new or old==new or v.get('error'):continue
   jobs[r['id']]=dict(row_id=r['id'],old_gid=old,new_gid=new,new_token=v.get('current_key'),first_gid=str(v.get('first_gid')),title=r['title'])
   if m.get(new,{}).get('import'):meta[new]=m[new]['import']
 return jobs,meta
BACK=HERE/'cache'/'import'
def ui():
 import tkinter as tk
 from tkinter import ttk,messagebox
 win=tk.Tk();win.title('Gallery Watch  ·  更新到 EMM');win.geometry('1150x815');win.minsize(850,480)
 font=('Microsoft YaHei UI',10);win.option_add('*Font',font)
 style=ttk.Style();style.configure('Treeview',rowheight=31,font=font);style.configure('Treeview.Heading',font=font)
 toolbar=ttk.Frame(win,padding=12);toolbar.pack(fill='x')
 status=tk.StringVar(value='只核验下载目录顶层的 .cbz 文件。非 CBZ 请手动整理，临时文件自动跳过。')
 tree=ttk.Treeview(win,columns=('state','title','page','hash','id'),show='headings')
 for k,t,w in zip(tree['columns'],['核验结果','原作品标题','旧 → 新页数','书籍标识','新版 GID'],[200,490,110,100,100]):
  tree.heading(k,text=t);tree.column(k,width=w,stretch=k=='title')
 bar=ttk.Scrollbar(win,command=tree.yview);tree.config(yscrollcommand=bar.set)
 ttk.Label(win,textvariable=status,padding=12,wraplength=1050).pack(side='bottom',fill='x')
 from tkinter.scrolledtext import ScrolledText
 panel=ttk.Frame(win,padding=(10,2));panel.pack(side='bottom',fill='x')
 phase=tk.StringVar(value='等待操作');clock=tk.StringVar();extra=tk.StringVar()
 def logs():
  try:LOGDIR.mkdir(exist_ok=True);os.startfile(LOGDIR)
  except OSError as e:messagebox.showerror('打开失败',str(e))
 header=ttk.Frame(panel);header.pack(fill='x')
 ttk.Button(header,text='打开日志目录',command=logs).pack(side='right')
 ttk.Label(header,textvariable=clock).pack(side='right',padx=15)
 ttk.Label(header,textvariable=phase,font=('Microsoft YaHei UI',10,'bold')).pack(side='left')
 ttk.Label(header,textvariable=extra).pack(side='left',padx=15)
 meter=ttk.Progressbar(panel,maximum=100);meter.pack(fill='x',pady=4)
 log=ScrolledText(panel,height=6,wrap='none',state='disabled',font=('Microsoft YaHei UI',9))
 log.pack(fill='x')
 def append(line):
  scroll=log.yview()[1]>=.995
  log.configure(state='normal');log.insert('end',line+'\n')
  if int(log.index('end-1c').split('.')[0])>800:log.delete('1.0','101.0')
  if scroll:log.see('end')
  log.configure(state='disabled')
 bar.pack(side='right',fill='y');tree.pack(fill='both',expand=True)
 events=queue.Queue();items=[];buttons=[];busy=False;committing=set()
 start=0;last=0
 def async_run(fn,action='核验下载'):
  nonlocal busy,start,last
  if busy:return
  committing.clear()
  if action=='原位更新':committing.update(i for i in tree.selection() if items[int(i)]['status'] in READY)
  busy=True;start=last=time.monotonic();meter["value"]=0;log.see("end");status.set(action+"进行中…")
  for b in buttons:b.config(state='disabled')
  threading.Thread(target=eventlog,args=(events,action,fn)).start()
 def tick():
  nonlocal busy,last
  if busy:
   elapsed=int(time.monotonic()-start);idle=int(time.monotonic()-last)
   clock.set(f'已用 {elapsed//60:02d}:{elapsed%60:02d}   距上次进度 {idle} 秒')
  while not events.empty():
   typ,val=events.get();last=time.monotonic()
   if typ=='warn':append(val);continue
   if typ=='pulse':extra.set(val);continue
   if typ=='line':
    stage,n,total,detail,line=val;append(line);extra.set('')
    phase.set(stage+(f'   已完成 {n}/{total}   {n*100//total}%' if total else ''))
    meter['value']=100*n/total if total else (100 if stage=='完成' else 0)
    status.set(str(detail)[:155]);continue
   clock.set(f'总耗时 {time.monotonic()-start:.1f} 秒')
   busy=False
   for b in buttons:b.config(state='normal')
   if typ=='err':status.set('操作中止，请检查提示');messagebox.showerror('未完成',val);continue
   if isinstance(val,dict) and 'cleanup' in val:
    status.set(val['cleanup']);messagebox.showinfo('清理已入库',val['cleanup']);continue
   if isinstance(val,dict) and 'archive_done' in val:
    done=val['archive_done']
    for i in tree.get_children():
     x=items[int(i)]
     if x['gid'] in done:
      x.update(status='Archive 已下载',fallback=False,detail='请整理为 CBZ 后重新核验。')
      tree.set(i,'state',x['status'])
    status.set('本次 Archive 完成 %d 条，请将文件整理为 CBZ 后重新核验。'%len(done))
    continue
   try:(HERE/'import.refresh').touch()
   except OSError:pass
   if not isinstance(val,tuple) and committing:
    for i in committing:
     tree.delete(i);items[int(i)]['status']='新版已入库'
    committing.clear()
    status.set('更新成功，剩余待处理 %d 条。'%len(tree.get_children()))
    messagebox.showinfo('操作完成',val);continue
   tree.delete(*tree.get_children());items.clear()
   if isinstance(val,tuple):
    val,other,pending=val
    items.extend(x for x in val if x['status']!='新版已入库');items.sort(key=lambda x:x['status'] not in READY)
    for i,x in enumerate(items):
     tree.insert('','end',iid=str(i),values=(x['status'],('【Archive】' if x.get('archive') else '【多文件】' if x.get('multi') else '')+x['title'],str(x.get('oldpages','–'))+' → '+str(x.get('pages','–')),('合并元数据' if x.get('merge_gid') else '迁移' if x['changed'] else '保留') if 'changed' in x else '–',x['gid']))
    status.set('待处理 %d 条  ·  Archive %d  ·  可覆盖 %d  ·  仅同步数据库 %d  ·  缺元数据 %d  ·  待整理 %d 项  ·  临时文件 %d 个  ·  双击查看详情'%(len(items),sum(bool(x.get('archive')) for x in items),sum(x['status']=='可更新' for x in items),sum(x['status']=='仅同步数据库' for x in items),sum(x['status']=='缺新版元数据' for x in items),len(other),pending))
    if other:show_other(other)
   else:status.set(val);messagebox.showinfo('操作完成',val)
  win.after(150,tick)
 def show_other(paths):
  if not paths:return messagebox.showinfo('待整理','未发现待整理的非 CBZ 文件或文件夹。')
  dlg=tk.Toplevel(win);dlg.title('已跳过 %d 项，请手动整理为 CBZ'%len(paths));dlg.geometry('780x350')
  ttk.Label(dlg,text='以下文件或文件夹未参与核验，不会写入漫画库。整理好后请重新核验。\n普通漫画 ZIP 可以复制一份改为 .cbz，保留原文件供做种。重新压缩会改变种子哈希。',wraplength=735,padding=10).pack(fill='x')
  ttk.Button(dlg,text='打开下载目录',command=lambda:os.startfile(SRC)).pack(side='bottom',pady=8)
  listing=tk.Text(dlg,wrap='char',font=font)
  listing.pack(fill='both',expand=True,padx=10)
  listing.insert('end','\n'.join(('文件夹  ' if q.is_dir() else '文件  ')+q.name for q in paths));listing.config(state='disabled')
 def inspect():
  if tree.focus():
   x=items[int(tree.focus())];messagebox.showinfo('文件对应',x.get('dest','')+'\n\n'+x.get('src','')+'\n\n'+x.get('detail',x['status'])+('。库内包与下载包完全相同，保留原文件。' if x.get('sync') else ''))
 def retry_archive():
  ids=tree.selection() or tree.get_children()
  jobs=[items[int(i)] for i in ids if items[int(i)].get('fallback')]
  if not jobs:return messagebox.showinfo('补下 Archive','请先核验下载，选择待补下 Archive 的条目。清空选择可补下全部待补项。')
  if not messagebox.askokcancel('补下 Archive','逐条复核并删除对应的异常 BT 下载包，再打开 %d 个原图包报价。请核对 GP 支付。下载完成前请勿点下一条。\n\n'%len(jobs)+'\n'.join(x['gid']+'  '+x['title'][:52] for x in jobs[:8])):return
  def work():
   targets=[x['gid'] for x in jobs]
   report('补下 Archive',detail='等待报价窗口关闭，请在站点确认。')
   result=subprocess.run([str(HERE/'GalleryWatch-1.9.1.exe'),'--archive-retry',*targets],cwd=HERE)
   require(result.returncode==0,'补下队列无法启动或任务状态已变化，请重新核验。')
   ledger=HERE/'GalleryWatch.archive'
   return {'archive_done':set(targets).intersection(ledger.read_text(encoding='utf-8-sig').splitlines() if ledger.exists() else [])}
  async_run(work,'补下 Archive')
 def commit():
  sel=[items[int(i)] for i in tree.selection() if items[int(i)]['status'] in READY]
  if not sel:return messagebox.showinfo('更新','请先选择核验通过的条目。')
  if any(load(p)['state'] in ('applying','restoring') for p in BACK.glob('*/plan.json')):return messagebox.showerror('请先还原','发现中断的批次，请先恢复中断批次。')
  folder=BACK/datetime.datetime.now().strftime('%Y%m%d-%H%M%S')
  if not messagebox.askyesno('确认原位更新',('本次合并 %d 条同一版本链的历史元数据。\n'%sum(bool(x.get('merge_gid')) for x in sel))+'覆盖文件 %d 个，仅同步数据库 %d 个。共 %d 个新版页数减少，%d 个书籍标识变化。\n直接覆盖原漫画，无法撤销。数据库仅临时备份。入库成功后自动删除与库内文件完全一致的下载 CBZ，可能影响做种。\n请完全退出 EMM，操作结束前不要启动。'%(sum(not x.get('sync') for x in sel),sum(bool(x.get('sync')) for x in sel),sum(x['pages']<x['oldpages'] for x in sel),sum(x['changed'] for x in sel)),default='no'):return
  def work():
   meta=sources()[1];summary=finish_import([(x,meta[x['gid']]) for x in sel],folder)
   return '更新成功，可重新启动 EMM。'+summary
  status.set('复核文件并更新 EMM，请保持程序运行。');async_run(work,'原位更新')
 def clean_history():
  if messagebox.askokcancel('清理已入库','检查已完成的入库批次，仅删除与当前库内文件完全一致的下载 CBZ。可能影响做种。文件夹、临时文件、备份及下载任务均保留。',default='cancel'):
   async_run(lambda:dict(cleanup=cleanup_downloads(sorted(BACK.glob('*/plan.json')))),'清理已入库')
 clean_btn=ttk.Button(header,text='清理已入库',command=clean_history)
 clean_btn.pack(side='right',padx=5);buttons.append(clean_btn)
 def undo():
  plans=sorted(BACK.glob('*/plan.json'),reverse=True)
  plan=next((p for p in plans if load(p)['state'] in ('applying','restoring')),None)
  if not plan:return messagebox.showinfo('恢复','没有中断的批次。')
  if messagebox.askyesno('恢复中断批次','完全退出 EMM 后恢复批次 '+plan.parent.name+'？新版将继续完成写入，旧版中断批次按原逻辑还原。',default='no'):
   def work():
    closed()
    if load(plan).get('forward'):
     publish(plan.parent,APP,closed)
     return '已继续完成入库。'+finish_cleanup(plan.parent)
    rollback(plan.parent);discard_copies(plan.parent);return '已恢复旧版中断批次。'
   async_run(work,'还原批次')
 for label,cmd in [('核验下载',lambda:async_run(lambda:scan(lambda v:None))),('补下 Archive',retry_archive),('查看待整理',lambda:show_other(inventory(SRC)[1])),('仅选数据库同步',lambda:tree.selection_set([str(i) for i,x in enumerate(items) if x['status']=='仅同步数据库'])),('选中全部可更新',lambda:tree.selection_set([str(i) for i,x in enumerate(items) if x['status'] in READY])),('原位更新所选',commit),('恢复中断批次',undo)]:
  b=ttk.Button(toolbar,text=label,command=cmd);b.pack(side='left',padx=5);buttons.append(b)
 tree.bind('<Double-1>',lambda e:inspect());win.protocol('WM_DELETE_WINDOW',lambda:None if busy else win.destroy());tick();win.mainloop()
def worker_row(x):
 fields=('gid','oldgid','status','detail','src','dest','oldpages','pages','changed','merge_gid','archive','multi','fallback','keep_cover')
 row={k:x[k] for k in fields if k in x}
 if x['status'] in READY:
  row['token']=hashlib.sha256(json.dumps(x,sort_keys=True).encode()).hexdigest()
 return row
def run_worker(action,request):
 validate_settings()
 if action=='verify':return scan(lambda _:None)
 if action=='other':return [str(p) for p in inventory(SRC)[1]]
 if action=='cleanup':return cleanup_downloads(sorted(BACK.glob('*/plan.json')))
 plans=sorted(BACK.glob('*/plan.json'),reverse=True)
 plan=next((p for p in plans if load(p)['state'] in ('applying','restoring')),None)
 if action=='resume':
  if not plan:return '没有中断的批次。'
  closed()
  if load(plan).get('forward'):
   publish(plan.parent,APP,closed)
   return '已完成中断批次。'+finish_cleanup(plan.parent)
  rollback(plan.parent);discard_copies(plan.parent);return '已恢复旧版中断批次。'
 require(action=='commit' and isinstance(request,dict) and request,'未选择可更新项目')
 require(not plan,'请先恢复中断批次。')
 closed()
 chosen=scan(lambda _:None,request)[0]
 require(len(chosen)==len(request) and all(x['status'] in READY and worker_row(x)['token']==request[x['gid']] for x in chosen),'所选文件或版本已变化，请重新核验。')
 meta=sources()[1];folder=BACK/datetime.datetime.now().strftime('%Y%m%d-%H%M%S')
 return '入库成功 '+str(len(chosen))+' 条。'+finish_import([(x,meta[x['gid']]) for x in chosen],folder)
class WorkerEvents:
 def put(self,event):
  kind,value=event
  if kind=='line':
   stage,n,total,detail,line=value
   send(kind,line,stage=stage,n=n,total=total)
  elif kind=='done' and isinstance(value,tuple):
   items,other,temp=value
   send(kind,'核验完成',rows={x['gid']:worker_row(x) for x in items},other=len(other),temp=temp)
  elif kind=='done' and isinstance(value,list):send(kind,'待整理 '+str(len(value))+' 项',paths=value)
  else:send(kind,value)
def send(kind,text,**kw):
 print(json.dumps(dict(kind=kind,text=text,**kw),ensure_ascii=True),flush=True)
def worker():
 import msvcrt
 with (HERE/'import.lock').open('a+b') as lock:
  lock.seek(0)
  try:msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
  except OSError:return send('err','另一个入库任务正在运行。')
  action=sys.argv[2]
  names={'verify':'核验下载','other':'待整理','commit':'原位更新','cleanup':'清理已入库','resume':'恢复中断批次'}
  eventlog(WorkerEvents(),names[action],lambda:run_worker(action,json.loads(sys.stdin.buffer.readline().decode('utf-8-sig'))))
if __name__=='__main__':
 if len(sys.argv)==3 and sys.argv[1]=='--worker':sys.exit(worker())
 if len(sys.argv)==3 and sys.argv[1]=='--prepare-retry':
  validate_settings()
  sys.exit(prepare_retry(sys.argv[2]))
 import msvcrt
 with (HERE/'import.lock').open('a+b') as lock:
  lock.seek(0)
  try:msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
  except OSError:
   ctypes.windll.user32.MessageBoxW(0,'已有更新窗口运行中','Gallery Watch',0);sys.exit(1)
  ui()
