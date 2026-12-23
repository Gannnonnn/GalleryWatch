from pathlib import Path
from tempfile import TemporaryDirectory
from upgrade import update
with TemporaryDirectory() as td:
    src=Path(td)/"source"
    dst=Path(td)/"live"
    for name in ("GalleryWatch.exe","GalleryWatch.dll","GalleryWatch.pri","MainWindow.xbf","App.xbf","Styles.xbf","library_update.py","runtime/python.exe"):
        p=src/name
        p.parent.mkdir(parents=True,exist_ok=True)
        p.write_bytes(b"new program")
    for name in ("GalleryWatch.settings.json","GalleryWatch.cookies.local","GalleryWatch.json","GalleryWatch.sent","GalleryWatch.archive","GalleryWatch.repairs.json","cache/Browser/local","logs/log.txt"):
        p=dst/name
        p.parent.mkdir(parents=True,exist_ok=True)
        p.write_bytes(b"retain")
    before={p:p.read_bytes() for p in dst.rglob("*") if p.is_file()}
    (dst/"GalleryWatch.dll").write_bytes(b"old")
    update(src,dst)
    assert (dst/"GalleryWatch.dll").read_bytes()==b"new program"
    update(src,dst)
    (src/"GalleryWatch.settings.json").write_bytes(b"default")
    try: update(src,dst)
    except ValueError: pass
    else: raise AssertionError()
    assert all(p.read_bytes()==content for p,content in before.items())
    print("PASS upgrade, repeat, reject contaminated build, preserve profile")
