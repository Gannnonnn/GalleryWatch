from pathlib import Path
import shutil,sys
base=Path(__file__).resolve().parent.parent
out=Path(sys.argv[1]).resolve()
assert (out/'GalleryWatch.exe').exists() and out!=base
source=(base/'library_update.py').read_text('utf-8-sig')
source=source[:source.index('def ui():')]+source[source.index('def worker_row('):]
source=source[:source.rindex(' import msvcrt\n with (HERE/')].replace('GalleryWatch-1.9.1.exe','GalleryWatch.exe')
compile(source,'library_update.py','exec')
(out/'library_update.py').write_text(source,'utf8')
shutil.copytree(base/'runtime',out/'runtime',dirs_exist_ok=True,ignore=shutil.ignore_patterns('__pycache__','*.pyc','*.log','*.sqlite','*.torrent','*.cbz'))
for name in ('LICENSE', 'LICENSING.md'):
 shutil.copyfile(base/name,out/name)
licenses=out/'licenses'
licenses.mkdir(exist_ok=True)
# Use resolved package versions, never whichever version happens to be cached.
import json
deps=json.loads((out/'GalleryWatch.deps.json').read_text('utf-8-sig'))['libraries']
assets=json.loads((base/'Modern/obj/project.assets.json').read_text('utf-8-sig'))['libraries']
packages={k.lower() for k in assets if not k.lower().startswith('microsoft.windows.sdk.buildtools')}
packages.update(k.lower().removeprefix('runtimepack.') for k in deps if k.startswith('runtimepack.'))
for package in sorted(packages):
 folder=base/'.tools'/'packages'/package
 if not folder.is_dir():
  raise FileNotFoundError('Missing restored package '+package)
 for f in folder.iterdir():
  if f.is_file() and f.suffix.lower() in ('','.txt','.md') and any(word in f.name.lower() for word in ('license','notice','copying')):
   shutil.copyfile(f,licenses/(package.replace('/','-')+'-'+f.name))
(licenses/'packages.txt').write_text('\n'.join(sorted(packages))+'\n',encoding='utf8')
readme=(base/'使用说明.txt').read_text('utf-8-sig').replace('1.9.1','2.0').replace('GalleryWatch-2.0.exe','GalleryWatch.exe').replace('设置与维护 → 偏好设置','设置').replace('设置与维护','设置 → 维护').replace('双击核验列','按 Enter 或双击核验列').replace('操作流程','操作流程\n各步骤右侧的下拉菜单提供批量选择、下载未下载更新、补下、打开目录等操作。Ctrl 和 Shift 可多选。设置页可选择跟随系统、浅色或深色。')
readme=readme.replace('密码只在当次队列使用。','可在下载设置中输入或清除密码，保存后生效。登录框默认记住密码，验证通过后使用当前 Windows 用户加密保存。更换电脑、端口或用户名后需重新输入。')
(out/'使用说明.txt').write_text(readme,'utf-8-sig')
