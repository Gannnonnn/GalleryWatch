from pathlib import Path
import tempfile, shutil, json, subprocess, sys
source=Path(sys.argv[1]).resolve()
test=Path(sys.argv[2]).resolve()
assert (source/'GalleryWatch.exe').exists()
assert test==Path(__file__).resolve().parent/'bin'/'QA'/'win-x64' and (test/'example').exists()
assert not any((source/n).exists() for n in ['GalleryWatch.settings.json','GalleryWatch.cookies.local','GalleryWatch.json','cache','logs','example','qa.log','GalleryWatch.sent'])
assert b'QualityCheck' not in (source/'GalleryWatch.dll').read_bytes()
with tempfile.TemporaryDirectory(dir=test) as root:
 app=Path(root)/'移动测试 A'
 shutil.copytree(source,app)
 for n in ['GalleryWatch.settings.json','GalleryWatch.json']:shutil.copyfile(test/n,app/n)
 for i in range(2):
  for arg in ['--pending-gids','--missing-gids']:
   ids=json.loads(subprocess.check_output([str(app/'GalleryWatch.exe'),arg],cwd=root,timeout=30))
   assert len(ids)==9 and len(set(ids))==9
  for action in ['verify','other','resume','cleanup']:
   data=subprocess.check_output([str(app/'runtime/python.exe'),'-I','-B',str(app/'library_update.py'),'--worker',action],input=b'{}\n',cwd=root,timeout=35)
   response=json.loads(data.splitlines()[-1])
   assert response['kind']=='done',response
   if action=='verify':assert len(response['rows'])==9
  assert (app/'logs').exists() and not (Path(root)/'logs').exists()
  print('PASS relocation',i)
  if not i:app=app.rename(Path(root)/'Relocated B')
