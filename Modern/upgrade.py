"""Update an existing local installation from an isolated build, without moving user data."""
import filecmp
import json
import os
from pathlib import Path
import shutil
import sys
import tempfile

# Keep this target independent of the version and future build output paths.
live = Path(__file__).resolve().parent / "bin/Release/net10.0-windows10.0.19041.0/win-x64/publish"
protected = {"data","cache","logs","example","gallerywatch.json","gallerywatch.settings.json",
             "gallerywatch.cookies.local","gallerywatch.archive","gallerywatch.fallback",
             "gallerywatch.repairs.json","gallerywatch.sent","import.lock","qa.log"}

def update(source, destination):
    source, destination = source.resolve(), destination.resolve()
    if source.is_relative_to(destination) or destination.is_relative_to(source):
        raise ValueError("Separate staging folder required")
    for name in ("GalleryWatch.exe","GalleryWatch.dll","GalleryWatch.pri","MainWindow.xbf",
                 "App.xbf","Styles.xbf","library_update.py","runtime/python.exe"):
        if not (source/name).is_file():
            raise ValueError("Incomplete build: "+name)
    if b"QualityCheck" in (source/"GalleryWatch.dll").read_bytes():
        raise ValueError("QA binary cannot be installed")
    changes = []
    for src in source.rglob("*"):
        rel = src.relative_to(source)
        key = rel.parts[0].lower()
        if key in protected or key.startswith("gallerywatch.sent.") or key.endswith((".local",".tmp",".pending",".webview2")):
            raise ValueError("User data in staging folder")
        dst = destination/rel
        if src.is_symlink() or src.is_junction() or dst.is_symlink() or dst.is_junction():
            raise ValueError("Unexpected link")
        if src.is_file() and (not dst.exists() or not filecmp.cmp(src,dst,shallow=False)):
            changes.append((src,dst))
    for plan in (destination/"cache/import").glob("*/plan.json"):
        if json.loads(plan.read_text("utf-8-sig")).get("state") in ("applying","restoring"):
            raise RuntimeError("Resume interrupted imports first")
    destination.mkdir(parents=True,exist_ok=True)
    # Check the loaded binary first so a running application blocks the update.
    changes.sort(key=lambda pair: pair[1].name!="GalleryWatch.dll")
    for src,dst in changes:
        dst.parent.mkdir(parents=True,exist_ok=True)
        with tempfile.NamedTemporaryFile(dir=dst.parent,delete=False) as f:
            tmp=Path(f.name)
        try:
            shutil.copyfile(src,tmp)
            os.replace(tmp,dst)
        finally:
            tmp.unlink(missing_ok=True)
    print("Updated program files:",len(changes))

if __name__=="__main__":
    update(Path(sys.argv[1]),live)
