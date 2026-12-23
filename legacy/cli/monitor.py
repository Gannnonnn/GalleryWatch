"""Local gallery version monitor. Reads EMM, writes only its own state/report.

The remote request is metadata-only; no images or archives are fetched.
"""
from __future__ import annotations

import argparse
import collections
import csv
import hashlib
import html
import json
import os
import re
import sqlite3
import subprocess
import shutil
import sys
import time
import urllib.error
import urllib.request
import zipfile
from datetime import datetime
from pathlib import Path
from urllib.parse import urlsplit

BASE = Path(__file__).resolve().parent
STATE = BASE / 'data'
DB = Path(os.environ.get('APPDATA', str(Path.home()))) / 'exhentai-manga-manager' / 'database.sqlite'
API = 'https://api.e-hentai.org/api.php'
HOSTS = {'e-hentai.org', 'exhentai.org', 'www.e-hentai.org', 'www.exhentai.org'}
IMAGE = re.compile(r'\.(?:jpg|jpeg|png|webp|gif|bmp|avif|tiff?)$', re.I)
GALLERY = re.compile(r'^/g/(\d+)/([a-zA-Z0-9]+)(?:/|$)')


def now():
    return datetime.now().astimezone().isoformat(timespec='seconds')


def gallery(url):
    try:
        u = urlsplit(str(url or ''))
        if u.scheme not in ('https', 'http') or u.hostname not in HOSTS:
            return None
        m = GALLERY.match(u.path)
        return (int(m[1]), m[2]) if m else None
    except ValueError:
        return None


def read_library(db):
    with sqlite3.connect(db.resolve().as_uri() + '?mode=ro', uri=True, timeout=15) as conn:
        conn.row_factory = sqlite3.Row
        conn.execute('PRAGMA query_only=ON')
        rows = [dict(row) for row in conn.execute(
            'SELECT id,title,filepath,url,pageCount,filecount,exist FROM Mangas WHERE exist=1')]
    for r in rows:
        ref = gallery(r['url'])
        r['gid'], r['token'] = ref if ref else (None, None)
    return rows


def atomic_json(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_name(path.name + '.tmp')
    tmp.write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding='utf-8')
    os.replace(tmp, path)


def load_state(folder):
    p = folder / 'state.json'
    if p.exists():
        return json.loads(p.read_text(encoding='utf-8'))
    return {'meta': {}, 'jobs': {}, 'last_scan': None, 'last_complete': None}


def batches(items, n=25):
    for i in range(0, len(items), n):
        yield items[i:i+n]


def api_batch(refs, timeout=25):
    body = json.dumps({'method': 'gdata', 'gidlist': refs, 'namespace': 1}).encode()
    req = urllib.request.Request(API, data=body, headers={
        'Content-Type': 'application/json', 'User-Agent': 'GalleryVersionMonitor/1.0'})
    for attempt in range(3):
        try:
            with urllib.request.urlopen(req, timeout=timeout) as resp:
                result = json.load(resp)
            break
        except urllib.error.HTTPError as exc:
            if exc.code not in (429,500,502,503,504) or attempt==2:
                raise
            wait=integer(exc.headers.get('Retry-After'),10*(attempt+1))
            time.sleep(min(120,max(5,wait)))
        except (urllib.error.URLError,TimeoutError):
            if attempt==2:
                raise
            time.sleep(10*(attempt+1))
    if not isinstance(result.get('gmetadata'), list):
        raise ValueError('API did not return gmetadata')
    return result['gmetadata']


def integer(x, fallback=0):
    try:
        return int(x)
    except (TypeError, ValueError):
        return fallback


def clean_metadata(raw, requested):
    gid, token = requested
    if integer(raw.get('gid')) != gid:
        raise ValueError('unexpected gid')
    if raw.get('error'):
        return {'gid': gid, 'token': token, 'error': str(raw['error']), 'checked': now()}
    key=str(raw.get('current_key') or token)
    latest=integer(raw.get('current_gid'),gid) or gid
    if latest != gid and (not raw.get('current_key') or not re.fullmatch(r'[a-zA-Z0-9]+',key)):
        return {'gid':gid,'token':token,'error':'invalid current version key','checked':now()}
    return {'gid': gid, 'token': token,
            'first_gid': integer(raw.get('first_gid'), gid) or gid,
            'parent_gid': integer(raw.get('parent_gid')),
            'current_gid': latest,
            'current_key': key,
            'filecount': integer(raw.get('filecount')),
            'posted': integer(raw.get('posted')),
            'expunged': bool(raw.get('expunged')),
            'checked': now()}


def fetch_metadata(refs, state, folder, fetch=api_batch, pause=0.25):
    """Batch requests, persist progress, fail closed on transport or missing results."""
    ok = errors = 0
    observed = {}
    for i, group in enumerate(batches(refs)):
        try:
            returned = fetch(group)
            by_id = {integer(r.get('gid')): r for r in returned}
            for gid, token in group:
                try:
                    if gid not in by_id:
                        raise ValueError('missing result')
                    record = clean_metadata(by_id[gid], (gid, token))
                    observed[gid] = record
                    state['meta'][str(gid)] = record
                    if 'error' in record:
                        errors += 1
                    else:
                        ok += 1
                except (ValueError, TypeError) as exc:
                    errors += 1
                    observed[gid] = {'gid': gid, 'error': str(exc), 'checked': now()}
            atomic_json(folder / 'state.json', state)
        except (OSError, ValueError, urllib.error.URLError) as exc:
            state['scan_error'] = f'{type(exc).__name__}: {exc}'
            atomic_json(folder / 'state.json', state)
            return observed, ok, errors, False
        if (i+1) % 4 == 0:
            print(f'  已查询 {ok+errors}/{len(refs)}', flush=True)
            time.sleep(max(5, pause))
        elif (i+1)*25 < len(refs):
            time.sleep(pause)
    return observed, ok, errors, True


def refs_for(rows):
    refs = collections.defaultdict(set)
    for row in rows:
        if row['gid']:
            refs[row['gid']].add(row['token'])
    # Two different keys for the same ID are ambiguous; don't guess.
    return sorted((gid, next(iter(keys))) for gid, keys in refs.items() if len(keys) == 1)


def evaluate(rows, observed, targets, state):
    """Only create a job after a current-version round trip and lineage check."""
    jobs = state['jobs']
    by_gid = collections.defaultdict(list)
    for r in rows:
        if r['gid']:
            by_gid[r['gid']].append(r)
    known_targets={j['new_gid'] for j in jobs.values()}
    discovered_targets=set()
    active_ids = set(by_gid)
    for old_gid, source in observed.items():
        if source.get('error') or source.get('expunged'):
            continue
        new_gid = source['current_gid']
        if new_gid == old_gid:
            continue
        target = targets.get(new_gid)
        if (not target or target.get('error') or target.get('expunged') or
                target['current_gid'] != new_gid or target['first_gid'] != source['first_gid'] or
                target['token'] != source['current_key'] or target['filecount'] <= 0):
            continue
        for row in by_gid[old_gid]:
            key = f'{row["id"]}:{new_gid}'
            status = 'already_in_library' if new_gid in active_ids else 'pending'
            if len(by_gid[old_gid]) > 1 and status == 'pending':
                status = 'manual_review'
            previous = jobs.get(key)
            if previous and previous['status'] == 'pending' and status == 'pending':
                status = previous['status']
            if not previous and status in ('pending','manual_review') and new_gid not in known_targets:
                discovered_targets.add(new_gid)
            for old_key, job in jobs.items():
                if old_key != key and job['row_id'] == str(row['id']) and job['status'] in ('pending','manual_review'):
                    job['status'] = 'superseded'
            jobs[key] = {'row_id': str(row['id']), 'title': row['title'],
                         'filepath': row['filepath'], 'old_gid': old_gid, 'old_pages': row['pageCount'],
                         'new_gid': new_gid, 'new_token': target['token'], 'new_pages': target['filecount'],
                         'first_gid': target['first_gid'], 'status': status,
                         'discovered': previous['discovered'] if previous else now(), 'checked': now()}
    # Existing jobs are reconciled with refreshed EMM each run, even without network.
    for job in jobs.values():
        if job['new_gid'] in active_ids and job['status'] in ('pending','manual_review'):
            job['status'] = 'already_in_library'
        elif job['status'] in ('pending','manual_review') and not any(
                str(r['id']) == job['row_id'] and r['gid'] == job['old_gid'] for r in rows):
            job['status'] = 'old_missing'
    # Multiple local old versions pointing to one new ID are a single download,
    # but the old copies should not be arbitrarily selected for replacement.
    grouped=collections.defaultdict(list)
    for job in jobs.values():
        if job['status'] in ('pending','manual_review'):
            grouped[job['new_gid']].append(job)
    for group in grouped.values():
        if len(group)>1:
            for job in group:
                job['status']='manual_review'
    return len(discovered_targets)


def natural(name):
    return tuple((0,int(x)) if x.isdigit() else (1,x.casefold()) for x in re.split(r'(\d+)',name))


def sevenzip_signatures(path,strong=False):
    exe=shutil.which('7z') or str(Path(os.environ.get('ProgramFiles','C:/Program Files'))/'7-Zip'/'7z.exe')
    if not Path(exe).is_file() and not shutil.which(exe):
        raise ValueError('7-Zip unavailable for non-ZIP archive')
    result=subprocess.run([exe,'l','-slt','-sccUTF-8','--',str(path)],stdin=subprocess.DEVNULL,
                          capture_output=True,timeout=60,check=False)
    if result.returncode!=0:
        raise ValueError('7-Zip listing failed')
    output=result.stdout.decode('utf-8','strict').replace('\r\n','\n')
    if '\n----------\n' not in output:
        raise ValueError('unrecognized 7-Zip listing')
    entries=[]
    for block in output.split('\n----------\n',1)[1].split('\n\n'):
        fields=dict(line.split(' = ',1) for line in block.splitlines() if ' = ' in line)
        name=fields.get('Path','')
        if not IMAGE.search(name) or fields.get('Folder')=='+':
            continue
        if not fields.get('CRC') or not fields.get('Size'):
            raise ValueError('missing member CRC or size')
        entries.append((name,int(fields['CRC'],16),int(fields['Size'])))
    entries.sort(key=lambda t:natural(t[0]))
    if not entries or len({i[0] for i in entries})!=len(entries):
        raise ValueError('no images or duplicate member names')
    if not strong:
        return [(crc,size) for _,crc,size in entries]
    hashes=[]
    for name,_,size in entries:
        # The only fallback in this library is a RAR-in-CBZ. Read members to stdout,
        # never extract to disk. Size/return code must agree with listing.
        if size>128*1024*1024:
            raise ValueError('oversized member requires manual review')
        r=subprocess.run([exe,'x','-so','-y','-spd','--',str(path),name],stdin=subprocess.DEVNULL,
                         stdout=subprocess.PIPE,stderr=subprocess.PIPE,timeout=120,check=False)
        if r.returncode!=0 or len(r.stdout)!=size:
            raise ValueError('7-Zip member extraction failed')
        hashes.append(hashlib.sha256(r.stdout).hexdigest())
    return hashes


def signatures(path, strong=False):
    """Zip central directory quick signature; strong signature reads every image byte."""
    try:
        z=zipfile.ZipFile(path)
    except zipfile.BadZipFile:
        return sevenzip_signatures(path,strong)
    with z:
        images = sorted((i for i in z.infolist() if not i.is_dir() and IMAGE.search(i.filename)),
                        key=lambda i: natural(i.filename))
        if not images:
            raise ValueError('no image entries')
        if len({i.filename for i in images}) != len(images):
            raise ValueError('duplicate archive member names')
        if not strong:
            return [(i.CRC, i.file_size) for i in images]
        result = []
        for i in images:
            with z.open(i) as f:
                result.append(hashlib.file_digest(f, 'sha256').hexdigest())
        return result


def subsequence(old, new):
    it = iter(new)
    return all(any(value == target for value in it) for target in old)


class QuickCache:
    """Persist only ZIP central-directory signatures, keyed by filesystem identity."""
    def __init__(self,path):
        self.db=sqlite3.connect(path,timeout=20)
        self.db.execute('CREATE TABLE IF NOT EXISTS manifest(path TEXT PRIMARY KEY, stamp TEXT, sig TEXT)')

    def get(self,path):
        st=path.stat()
        stamp=f'{st.st_size}:{st.st_mtime_ns}:{st.st_ctime_ns}:{st.st_ino}:{st.st_dev}'
        key=str(path.resolve())
        found=self.db.execute('SELECT stamp,sig FROM manifest WHERE path=?',(key,)).fetchone()
        if found and found[0]==stamp:
            return [tuple(x) for x in json.loads(found[1])]
        sig=signatures(path)
        self.db.execute('INSERT OR REPLACE INTO manifest VALUES(?,?,?)',(key,stamp,json.dumps(sig)))
        return sig

    def close(self):
        self.db.commit(); self.db.close()


def check_archive(rows, jobs, incoming, target_gid=None, cache=None):
    """Check same content anywhere in current library; only suggest replacement."""
    quick = signatures(incoming)
    new = signatures(incoming, strong=True)
    matches = []
    overlaps=[]
    quick_count=collections.Counter(quick)
    new_count=collections.Counter(new)
    unreadable = 0
    for row in rows:
        p = Path(row['filepath'])
        if p.resolve() == incoming.resolve():
            return {'status': 'already_in_library', 'file': str(p), 'reason': 'same path'}
        try:
            existing = cache.get(p) if cache is not None else signatures(p)
            # Verify even if pages were reordered. A CRC match alone is not sufficient.
            existing_count=collections.Counter(existing)
            common=sum((existing_count & quick_count).values())
            if len(existing) == len(quick) and existing_count == quick_count:
                if collections.Counter(signatures(p, strong=True)) == new_count:
                    matches.append(str(p))
            elif common>=3 and common/min(len(quick),len(existing))>=0.9:
                strong_count=collections.Counter(signatures(p,strong=True))
                verified=sum((strong_count & new_count).values())
                if verified>=3 and verified/min(len(new),len(existing))>=0.9:
                    overlaps.append({'path':str(p),'pages':len(existing),'shared_pages':verified})
        except (OSError, ValueError, zipfile.BadZipFile, RuntimeError, subprocess.SubprocessError):
            unreadable += 1
    if matches:
        return {'status': 'duplicate_content', 'matches': matches, 'pages': len(new), 'unreadable': unreadable}
    if target_gid is None:
        return {'status': 'manual_review' if overlaps else 'no_exact_duplicate_found', 'pages': len(new), 'unreadable': unreadable,'overlap_candidates':overlaps,
                'reason': '未指定新版 GID，不能判断版本关系'}
    if any(r['gid'] == target_gid for r in rows):
        return {'status': 'target_already_in_library', 'pages': len(new), 'unreadable': unreadable}
    candidates = [j for j in jobs.values() if j['new_gid'] == target_gid and j['status'] == 'pending']
    if len(candidates) != 1:
        return {'status': 'manual_review', 'reason': '匹配的待更新任务不唯一或不存在', 'pages': len(new), 'unreadable': unreadable}
    job = candidates[0]
    old_path = Path(job['filepath'])
    if not any(str(r['id']) == job['row_id'] and r['gid'] == job['old_gid'] and Path(r['filepath']) == old_path for r in rows):
        return {'status': 'manual_review', 'reason': 'EMM 旧记录已变化，请重新扫描'}
    try:
        old = signatures(old_path, strong=True)
    except (OSError, ValueError, zipfile.BadZipFile, RuntimeError, subprocess.SubprocessError) as exc:
        return {'status': 'manual_review', 'reason': f'旧档读取失败: {exc}'}
    if len(new) != job['new_pages']:
        return {'status': 'manual_review', 'reason': '下载包图片数与来源新版数量不一致', 'pages': len(new), 'expected': job['new_pages']}
    if len(new) <= len(old) or not subsequence(old, new):
        return {'status': 'manual_review', 'reason': '新版未保留旧版全部原始图片字节及顺序，可能是修订、重压或不完整下载', 'old_pages': len(old), 'new_pages': len(new)}
    cross=[x for x in overlaps if Path(x['path']).resolve()!=old_path.resolve()]
    return {'status': 'replacement_candidate' if unreadable == 0 and not cross else 'manual_review',
            'reason': ('另有高重叠的库内档案，请确认是否同一系列或版本' if cross else ('旧版全部图片按原顺序保留' if unreadable == 0 else '存在无法检查的库内压缩包')),
            'old_path': str(old_path), 'old_pages': len(old), 'new_pages': len(new),
            'added_pages': len(new)-len(old), 'unreadable': unreadable,'overlap_candidates':cross}


def write_report(rows, state, folder):
    folder.mkdir(parents=True, exist_ok=True)
    jobs = list(state['jobs'].values())
    jobs.sort(key=lambda j:j['discovered'],reverse=True)
    jobs.sort(key=lambda j:j['status'] not in ('pending','manual_review'))
    counts = collections.Counter(j['status'] for j in jobs)
    def safe_cell(v):
        return "'"+v if isinstance(v,str) and v.lstrip().startswith(('=','+','-','@')) else v
    with (folder/'unlinked.csv').open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.writer(f);w.writerow(['title','filepath','pageCount'])
        for r in rows:
            if r['gid'] is None:
                w.writerow([safe_cell(r[k]) for k in ('title','filepath','pageCount')])
    with (folder/'errors.csv').open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.writer(f);w.writerow(['gid','error','checked'])
        for record in state['meta'].values():
            if record.get('error'):
                w.writerow([safe_cell(record.get(k)) for k in ('gid','error','checked')])
    with (folder/'updates.csv').open('w',encoding='utf-8-sig',newline='') as f:
        fields = ['status','title','old_gid','new_gid','old_pages','new_pages','filepath','url','discovered','checked']
        writer = csv.DictWriter(f,fieldnames=fields); writer.writeheader()
        for j in jobs:
            d={k:j.get(k) for k in fields}
            d['url']=f'https://exhentai.org/g/{j["new_gid"]}/{j["new_token"]}/'
            writer.writerow({k:safe_cell(v) for k,v in d.items()})
    esc=lambda x: html.escape(str(x or ''),quote=True)
    n=sum(r['gid'] is not None for r in rows)
    statuses={'pending':'待下载','manual_review':'需复核','already_in_library':'新版已入库','superseded':'已被更新版本取代','old_missing':'旧记录不在库内'}
    body=[]
    seen_links=set()
    for j in jobs:
        url=f'https://exhentai.org/g/{j["new_gid"]}/{j["new_token"]}/'
        link=(f'<a rel="noreferrer" href="{esc(url)}">打开新版</a>' if j['new_gid'] not in seen_links else '同一新版（见上）')
        seen_links.add(j['new_gid'])
        body.append(f'<tr data-status="{esc(j["status"])}"><td>{esc(statuses.get(j["status"],j["status"]))}</td><td>{esc(j["title"])}</td>'
                    f'<td>{j["old_gid"]} → {j["new_gid"]}</td><td>{esc(j["old_pages"])} → {esc(j["new_pages"])}</td>'
                    f'<td>{link}</td><td>{esc(j["filepath"])}</td></tr>')
    err=state.get('scan_error')
    last=state.get('last_counts',{})
    diagnostic=(f'最近查询：来源成功 {last.get("source_ok",0)}，来源错误 {last.get("source_errors",0)}；新版成功 {last.get("target_ok",0)}，新版错误 {last.get("target_errors",0)}。' if last else '')
    page=f'''<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Gallery 更新监测</title>
    <style>body{{font:15px system-ui,"Microsoft YaHei",sans-serif;background:#f5f7fa;color:#182230;margin:0;padding:32px}}main{{max-width:1500px;margin:auto}}h1{{font-size:27px;margin:0 0 20px}}.cards{{display:flex;gap:14px;flex-wrap:wrap;margin:20px 0}}.card{{background:white;border:1px solid #dbe2e9;border-radius:10px;padding:16px 25px;min-width:110px}}strong{{display:block;font-size:26px}}table{{width:100%;border-collapse:collapse;background:white}}th,td{{padding:12px 10px;border-bottom:1px solid #e5e9ef;text-align:left;overflow-wrap:anywhere}}th{{background:#eaf0f6}}td:last-child{{font-size:12px}}a{{color:#145da0}}.muted{{color:#526375}}.warn{{color:#a24512}}</style>
    <main><h1>Gallery 更新监测</h1><p class="muted">最近尝试：{esc(state.get('last_scan') or '尚未联网扫描')} · 最近完整扫描：{esc(state.get('last_complete') or '尚无')}</p>
    <div class="cards"><div class="card"><strong>{len(rows)}</strong>库内记录</div><div class="card"><strong>{n}</strong>可监测来源</div><div class="card"><strong>{len(rows)-n}</strong>缺少来源</div><div class="card"><strong>{counts['pending']}</strong>待下载</div><div class="card"><strong>{counts['manual_review']}</strong>需复核</div></div>
    <p class="warn">{esc(err or '')}</p><p class="muted">{esc(diagnostic)}</p><p class="muted"><a href="unlinked.csv">无来源链接条目</a> · <a href="errors.csv">来源查询错误</a> · <a href="updates.csv">导出更新清单</a>。下载后用 check 命令验包；不要仅根据页数删除旧版。</p>
    <p><label for="q">搜索：</label><input id="q" type="search" placeholder="标题 / GID / 路径" style="padding:9px;border:1px solid #bdc8d4;border-radius:6px;width:min(360px,65vw)">　<label for="f">状态：</label><select id="f" style="padding:9px;border:1px solid #bdc8d4;border-radius:6px"><option value="">全部</option>{''.join(f'<option value="{k}">{esc(v)}</option>' for k,v in statuses.items())}</select></p>
    <table><thead><tr><th>状态</th><th>标题</th><th>版本 GID</th><th>页数</th><th>新版</th><th>本地文件</th></tr></thead><tbody>{''.join(body) or '<tr><td colspan="6">暂无已确认的更新任务。</td></tr>'}</tbody></table></main>
    <script>const q=document.getElementById('q'),f=document.getElementById('f');function filter(){{for(const r of document.querySelectorAll('tr[data-status]')){{r.hidden=(!r.textContent.toLowerCase().includes(q.value.toLowerCase())||(f.value&&r.dataset.status!==f.value));}}}}q.addEventListener('input',filter);f.addEventListener('change',filter);</script></html>'''
    (folder/'dashboard.html').write_text(page,encoding='utf-8')


def scan(rows, state, folder, limit=None, fetch=api_batch):
    state['last_scan'] = now()
    state.pop('scan_error',None)
    refs=refs_for(rows)
    if limit:
        refs=refs[:limit]
    cached={}
    if not limit:
        fingerprint=hashlib.sha256(json.dumps(refs).encode()).hexdigest()
        run=state.get('run',{})
        try:
            resume=(not run.get('complete') and run.get('fingerprint')==fingerprint and
                    0 <= (datetime.now().astimezone()-datetime.fromisoformat(run['started'])).total_seconds() < 86400)
        except (KeyError,ValueError,TypeError):
            resume=False
        if resume:
            started=datetime.fromisoformat(run['started'])
            for gid,token in refs:
                record=state['meta'].get(str(gid),{})
                if record.get('token')!=token or record.get('error') or not record.get('checked'):
                    continue
                if datetime.fromisoformat(record['checked'])>=started:
                    cached[gid]=record
        else:
            state['run']={'fingerprint':fingerprint,'started':state['last_scan'],'complete':False}
        atomic_json(folder/'state.json',state)
    remaining=[(g,t) for g,t in refs if g not in cached]
    print(f'扫描 {len(refs)} 个来源（仅元数据），本轮需查询 {len(remaining)}，断点复用 {len(cached)}',flush=True)
    observed, ok, errors, complete=fetch_metadata(remaining,state,folder,fetch=fetch)
    observed={**cached,**observed}; ok+=len(cached)
    # An explicit current ID must be independently fetched to verify first ID and count.
    proposed=collections.defaultdict(set)
    for gid,m in observed.items():
        if not m.get('error') and m['current_gid'] != gid:
            proposed[m['current_gid']].add(m['current_key'])
    target_refs=sorted((g,next(iter(t))) for g,t in proposed.items() if len(t)==1)
    targets, ok2, errors2, complete2=fetch_metadata(target_refs,state,folder,fetch=fetch) if complete else ({},0,0,False)
    added=evaluate(rows,observed,targets,state)
    if complete and complete2 and not limit:
        state['last_complete']=now()
        state['run']['complete']=True
    state['last_counts']={'source_ok':ok,'source_errors':errors,'target_ok':ok2,'target_errors':errors2,'new_jobs':added,'complete':complete and complete2 and not limit}
    atomic_json(folder/'state.json',state)
    write_report(rows,state,folder)
    print(json.dumps(state['last_counts'],ensure_ascii=False),flush=True)
    if state.get('scan_error'):
        print(state['scan_error'],file=sys.stderr)
    return added, complete and complete2


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--db',type=Path,default=DB)
    p.add_argument('--state-dir',type=Path,default=STATE)
    sub=p.add_subparsers(dest='command',required=True)
    sub.add_parser('inventory',help='只读本地数据库，生成报告')
    sub.add_parser('index',help='预建全库压缩包签名缓存')
    s=sub.add_parser('scan',help='监测全部有链接的记录'); s.add_argument('--limit',type=int); s.add_argument('--open-on-new',action='store_true')
    c=sub.add_parser('check',help='查重并校验手动下载的压缩包'); c.add_argument('file',type=Path); c.add_argument('--gid',type=int)
    sub.add_parser('open',help='打开本地报告')
    a=p.parse_args(); folder=a.state_dir.resolve()
    folder.mkdir(parents=True,exist_ok=True)
    if a.command=='open':
        os.startfile(folder/'dashboard.html'); return 0
    rows=read_library(a.db)
    state=load_state(folder)
    if a.command=='index':
        cache=QuickCache(folder/'manifest.sqlite'); ok=errors=0
        try:
            for row in rows:
                try: cache.get(Path(row['filepath'])); ok+=1
                except (OSError,ValueError,zipfile.BadZipFile,RuntimeError,subprocess.SubprocessError): errors+=1
                if (ok+errors)%500==0: print(f'签名索引 {ok+errors}/{len(rows)}',flush=True)
        finally: cache.close()
        print(f'索引成功 {ok}，无法读取 {errors}'); return 0
    if a.command=='check':
        cache=QuickCache(folder/'manifest.sqlite')
        try:
            result=check_archive(rows,state['jobs'],a.file.resolve(),a.gid,cache=cache)
        finally:
            cache.close()
        labels={'duplicate_content':'内容已在库中，请勿重复导入','already_in_library':'文件已在库中',
                'target_already_in_library':'新版 GID 已经入库','replacement_candidate':'可考虑用新版替换旧版（请在 EMM 中手动操作）',
                'manual_review':'需人工核实，不建议直接删除旧版','no_exact_duplicate_found':'未发现完全相同的图片集合'}
        print('判定：'+labels.get(result['status'],result['status']))
        print(json.dumps(result,ensure_ascii=False,indent=2)); return 0
    # Non-blocking exclusive lock prevents two scheduled scans from racing.
    lock=folder/'scan.lock'
    with lock.open('a+b') as f:
        if os.name=='nt':
            import msvcrt
            if f.tell()==0: f.write(b'0'); f.flush()
            f.seek(0)
            try: msvcrt.locking(f.fileno(),msvcrt.LK_NBLCK,1)
            except OSError: print('已有扫描正在运行'); return 2
        else:
            import fcntl
            try: fcntl.flock(f,fcntl.LOCK_EX|fcntl.LOCK_NB)
            except BlockingIOError: return 2
        # Reload after acquiring lock, avoid stale state from concurrently finishing scan.
        state=load_state(folder)
        if a.command=='inventory':
            evaluate(rows,{}, {},state)
            atomic_json(folder/'state.json',state); write_report(rows,state,folder)
            print(f'库内 {len(rows)} 条；可监测来源记录 {sum(r["gid"] is not None for r in rows)} 条；唯一来源 {len(refs_for(rows))} 个')
        else:
            added, complete=scan(rows,state,folder,a.limit)
            if added and a.open_on_new:
                os.startfile(folder/'dashboard.html')
            return 0 if complete else 1
    return 0


if __name__=='__main__':
    raise SystemExit(main())
