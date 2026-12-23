from pathlib import Path
import json,sqlite3,sys
out=Path(sys.argv[1]).resolve()
if out != Path(__file__).resolve().parent/'bin'/'QA'/'win-x64':
 raise ValueError("Fixtures can only be created in the isolated QA directory")
if (out/'GalleryWatch.settings.json').exists():
 prior=json.loads((out/'GalleryWatch.settings.json').read_text('utf-8-sig'))
 if any(Path(prior[k])!=out/'example'/k for k in ('Library','Emm','Downloads','Torrents')):
  raise ValueError("Refusing to overwrite personal settings")
d=out/'example'
o={k:str(d/k) for k in ['Library','Emm','Downloads','Torrents']}
for p in o.values():Path(p).mkdir(parents=True,exist_ok=True)
b=d/'Emm'
def save(p,v):p.write_text(json.dumps(v,ensure_ascii=False),'utf8')
save(b/'collectionList.json',[])
with sqlite3.connect(b/'metadata.sqlite') as db:db.execute('create table if not exists Metadata(hash text,url text)')
m={}
with sqlite3.connect(b/'database.sqlite') as db:
 db.execute('create table if not exists Mangas(id text,title text,url text,filepath text,exist int)')
 db.execute('delete from Mangas')
 for i,title in enumerate(['雨后的图书馆','月台与远方','海风吹过的夏天','画集 · 建筑与城市速写','沿海环行线','夜航船','山间邮局','彩色铅笔的日常','午夜电台','城南旧事','薄暮']):
  a=str(120001+i);n=str(230001+i) if i<9 else a
  db.execute('insert into Mangas values(?,?,?,?,1)',(a,title,'https://e-hentai.org/g/'+a+'/abc/',str(d/'Library'/(title+'.cbz'))))
  m[a]=dict(token='abc',first_gid=a,current_gid=n,current_key='abc',filecount=str(23+i),checked='2026-12-23 15:00')
  if n!=a:m[n]=dict(m[a],filecount=str(26+i))
save(out/'GalleryWatch.settings.json',o)
save(out/'GalleryWatch.json',dict(meta=m))
