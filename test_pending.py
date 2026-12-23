from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
import library_update as u
u.OPTIONS=dict(Cleanup=True,DeleteBad=True)
u.validate_settings=lambda:None

with TemporaryDirectory() as td:
    home = Path(td)
    jobs = {1: dict(old_gid='11', new_gid='12', title='example')}
    with patch.multiple(u, HERE=home, pending_gids=lambda: ['12'],
                        sources=lambda: (jobs, {}), rows=lambda _: [],
                        metadata_map=lambda _: {}, inventory=lambda _: ({}, [], 0)):
        progress = []
        result = u.scan(progress.append)[0]
        assert progress == ['1 / 1'] and result[0]['status'] == '无 BT 提交记录'
        ledger = home/'GalleryWatch.sent'
        ledger.write_text('99\n' + 'a'*40 + '\n')
        assert u.scan(lambda _: None)[0] == result
        with patch.object(u, 'pending_gids', lambda: []):
            assert u.scan()[0] == []
        (home/'GalleryWatch.sent.12.pending').touch()
        assert u.scan(lambda _: None)[0][0]['status'] == 'BT 提交结果不明'
        (home/'GalleryWatch.archive').write_text('12\n')
        assert u.scan(lambda _: None)[0][0]['status'] == '旧条目已变更'
        (home/'GalleryWatch.archive').write_text('')
        ledger.write_text('12\n' + 'a'*40 + '\n12\n' + 'b'*40 + '\n')
        assert u.scan(lambda _: None)[0][0]['status'] == '同一新版有多个种子记录'
print('PASS ledger, history, empty queue, pending, archive and conflicts')

with TemporaryDirectory() as td:
    home=Path(td)
    def pack(p):
        with u.zipfile.ZipFile(p,'w') as z:
            z.writestr('001.jpg',b'123')
            z.writestr('002.png',b'4567')
    bad=home/'sample.cbz'
    pack(bad)
    info={b'name':b'sample',b'files':[{b'path':[b'a.jpg'],b'length':3},{b'path':[b'b.png'],b'length':4}],
          b'piece length':4,b'pieces':u.hashlib.sha1(b'1234').digest()+u.hashlib.sha1(b'567').digest()}
    assert u.match_cbz(info,*u.inventory(home)[:2])==bad
    bad.write_bytes(bad.read_bytes().replace(b'4567',b'4568'))
    good=home/'sample (1).cbz'
    pack(good)
    assert u.match_archive(dict(title='sample',filecount=2,filesize=7),u.inventory(home)[0])==good
print('PASS multi-file cross-boundary hashing and valid Archive alongside corrupt BT')

with TemporaryDirectory() as td:
    row=dict(gid='12',oldgid='11',status='可更新',newhash='v1')
    request={'12':u.worker_row(row)['token']}
    with patch.multiple(u,BACK=Path(td),closed=lambda:None,scan=lambda cb,selected:([row],[],0),sources=lambda:({}, {'12':{}})),patch.object(u,'finish_import',return_value='ok') as commit:
        assert '成功' in u.run_worker('commit',request)
        row['newhash']='v2'
        try:u.run_worker('commit',request)
        except ValueError:pass
        else:raise AssertionError()
        assert commit.call_count==1
print('PASS worker accepts reviewed items and rejects changed results')
