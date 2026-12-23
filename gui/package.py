from pathlib import Path
import zipfile
files=['GalleryWatch-1.9.1.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll','WebView2-LICENSE.txt','WebView2-NOTICE.txt','使用说明.txt','library_update.py','更新到EMM.cmd']
with zipfile.ZipFile('GalleryWatch-1.9.1-win64.zip','w',zipfile.ZIP_DEFLATED) as z:
 for f in files:z.write(f)
 for p in Path('runtime').rglob('*'):
  if p.is_file() and not p.is_symlink() and '__pycache__' not in p.parts and p.suffix.lower() not in {'.pyc','.log','.sqlite','.cbz','.torrent'}:z.write(p)
with zipfile.ZipFile('GalleryWatch-1.9.1-win64.zip') as z:
 assert not z.testzip();print(len(z.namelist()),Path(z.filename).stat().st_size)
