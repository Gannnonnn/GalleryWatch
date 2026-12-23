import tempfile
import unittest
import zipfile
import os
import shutil
import subprocess
from pathlib import Path
from unittest.mock import patch

import monitor as m


def archive(path, contents):
    with zipfile.ZipFile(path,'w') as z:
        for i, content in enumerate(contents,1):
            z.writestr(f'{i}.png',content)
    return path


def row(path, gid=100, ident='row1'):
    return {'id':ident,'title':'Test gallery','filepath':str(path),'url':f'https://e-hentai.org/g/{gid}/abc/',
            'gid':gid,'token':'abc','pageCount':2,'filecount':2}


def old(gid=100, latest=101):
    return {'gid':gid,'first_gid':100,'current_gid':latest,'current_key':'def','filecount':2,'token':'abc'}


def new(gid=101, first=100):
    return {'gid':gid,'first_gid':first,'current_gid':gid,'current_key':'def','token':'def','filecount':3}


class MonitorTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory(); self.p=Path(self.temp.name)
        self.archive=archive(self.p/'old.cbz',[b'page a',b'page b'])
        self.rows=[row(self.archive)]
        self.state={'jobs':{},'meta':{}}

    def tearDown(self): self.temp.cleanup()

    def test_parse(self):
        self.assertEqual(m.gallery('https://exhentai.org/g/123/aBc/?x=1'),(123,'aBc'))
        self.assertIsNone(m.gallery('https://bad.example/g/123/abc/'))

    def test_confirm_and_repeat(self):
        self.assertEqual(m.evaluate(self.rows,{100:old()},{101:new()},self.state),1)
        self.assertEqual(m.evaluate(self.rows,{100:old()},{101:new()},self.state),0)
        self.assertEqual(len(self.state['jobs']),1)

    def test_wrong_lineage(self):
        self.assertEqual(m.evaluate(self.rows,{100:old()},{101:new(first=42)},self.state),0)

    def test_existing_source(self):
        m.evaluate(self.rows+[row(self.p/'already.cbz',101,'row2')],{100:old()},{101:new()},self.state)
        self.assertEqual(next(iter(self.state['jobs'].values()))['status'],'already_in_library')

    def test_one_target_multiple_old(self):
        rows=self.rows+[row(self.p/'another.cbz',99,'row2')]
        self.assertEqual(m.evaluate(rows,{100:old(),99:old(gid=99)},{101:new()},self.state),1)
        self.assertEqual({j['status'] for j in self.state['jobs'].values()},{'manual_review'})

    def test_replacement(self):
        m.evaluate(self.rows,{100:old()},{101:new()},self.state)
        candidate=archive(self.p/'new.cbz',[b'page a',b'page b',b'page c'])
        result=m.check_archive(self.rows,self.state['jobs'],candidate,101)
        self.assertEqual(result['status'],'replacement_candidate')
        self.assertEqual(result['added_pages'],1)
        self.assertTrue(self.archive.exists())

    def test_mutated_page(self):
        m.evaluate(self.rows,{100:old()},{101:new()},self.state)
        candidate=archive(self.p/'new.cbz',[b'page a',b'changed',b'page c'])
        self.assertEqual(m.check_archive(self.rows,self.state['jobs'],candidate,101)['status'],'manual_review')

    def test_exact_duplicate_even_reordered(self):
        candidate=archive(self.p/'new.cbz',[b'page b',b'page a'])
        self.assertEqual(m.check_archive(self.rows,self.state['jobs'],candidate)['status'],'duplicate_content')

    def test_containment_without_gid_needs_review(self):
        archive(self.archive,[b'a',b'b',b'c'])
        candidate=archive(self.p/'new.cbz',[b'a',b'b',b'c',b'd'])
        result=m.check_archive(self.rows,self.state['jobs'],candidate)
        self.assertEqual(result['status'],'manual_review')
        self.assertEqual(result['overlap_candidates'][0]['shared_pages'],3)

    def test_cache_invalidation(self):
        cache=m.QuickCache(self.p/'cache.sqlite')
        try:
            first=cache.get(self.archive)
            self.assertEqual(cache.get(self.archive),first)
            archive(self.archive,[b'page a',b'page b',b'page c'])
            self.assertNotEqual(cache.get(self.archive),first)
        finally: cache.close()

    def test_sevenzip_non_zip_fallback(self):
        exe=shutil.which('7z') or str(Path(os.environ.get('ProgramFiles','C:/Program Files'))/'7-Zip'/'7z.exe')
        if not Path(exe).is_file(): self.skipTest('7-Zip not installed')
        page=self.p/'page.png';page.write_bytes(b'test-page-data')
        packed=self.p/'not-a-zip.cbz'
        subprocess.run([exe,'a','-t7z',str(packed),str(page)],capture_output=True,check=True)
        zipped=archive(self.p/'equivalent.cbz',[page.read_bytes()])
        self.assertEqual(m.signatures(packed),m.signatures(zipped))
        self.assertEqual(m.signatures(packed,strong=True),m.signatures(zipped,strong=True))

    def test_pagecount_mismatch(self):
        m.evaluate(self.rows,{100:old()},{101:new()},self.state)
        candidate=archive(self.p/'new.cbz',[b'page a',b'page b',b'page c',b'page d'])
        self.assertEqual(m.check_archive(self.rows,self.state['jobs'],candidate,101)['status'],'manual_review')

    def test_newer_supersedes(self):
        m.evaluate(self.rows,{100:old()},{101:new()},self.state)
        m.evaluate(self.rows,{100:old(latest=102)},{102:new(gid=102)},self.state)
        self.assertEqual(self.state['jobs']['row1:101']['status'],'superseded')
        self.assertEqual(self.state['jobs']['row1:102']['status'],'pending')

    def test_transport_failure_does_not_fake_success(self):
        def fail(_): raise OSError('mock timeout')
        observed,ok,err,complete=m.fetch_metadata([(100,'abc')],self.state,self.p,fetch=fail)
        self.assertFalse(complete); self.assertEqual(observed,{});self.assertIn('scan_error',self.state)

    def test_source_api_roundtrip(self):
        def fake(refs):
            return [{'gid':gid,'current_gid':'101','current_key':'def','first_gid':'100','filecount':'3' if gid==101 else '2'} for gid,_ in refs]
        added,complete=m.scan(self.rows,self.state,self.p,fetch=fake)
        self.assertTrue(complete);self.assertEqual(added,1)
        self.assertTrue((self.p/'dashboard.html').is_file())

    def test_incomplete_run_resumes(self):
        rows=[row(self.archive,gid=i,ident=str(i)) for i in range(100,126)]
        called=[]
        def fake(refs):
            called.append(refs)
            if len(called)==2: raise OSError('simulated network failure')
            return [{'gid':gid,'filecount':'2'} for gid,_ in refs]
        with patch.object(m.time,'sleep'):
            _,complete=m.scan(rows,self.state,self.p,fetch=fake)
            self.assertFalse(complete)
            _,complete=m.scan(rows,self.state,self.p,fetch=fake)
            self.assertTrue(complete)
        self.assertEqual([len(x) for x in called],[25,1,1])


if __name__=='__main__': unittest.main()
