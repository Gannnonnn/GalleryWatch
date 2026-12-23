"""Copy a clean official Windows CPython installation into the ignored runtime folder."""
from pathlib import Path
import sys, shutil, struct, subprocess, tempfile

base = Path(__file__).resolve().parents[1]
out = base / "runtime"
src = Path(sys.base_prefix).resolve()
if sys.platform != "win32" or sys.version_info[:2] != (3, 12) or struct.calcsize("P") != 8:
    raise SystemExit("Use official Windows x64 CPython 3.12 with Tcl/Tk.")
if out.exists():
    raise SystemExit("runtime already exists. Use a fresh checkout to rebuild it.")
ignore = shutil.ignore_patterns("site-packages", "__pycache__", "*.pyc", "*.pyo", "*.pth",
    "sitecustomize.py", "usercustomize.py", "test", "tests", "idlelib", "ensurepip", "tkinter.test")
with tempfile.TemporaryDirectory(dir=base, prefix=".runtime-build-") as td:
    dest = Path(td) / "runtime"
    dest.mkdir()
    for name in ("python.exe", "pythonw.exe", "python3.dll", "python312.dll", "LICENSE.txt"):
        shutil.copy2(src/name, dest/name)
    for dll in src.glob("vcruntime140*.dll"):
        shutil.copy2(dll, dest/dll.name)
    for name in ("Lib", "DLLs", "tcl"):
        shutil.copytree(src/name, dest/name, ignore=ignore)
    subprocess.run([dest/"python.exe", "-I", "-B", "-c",
        "import sqlite3, ssl, tkinter, zipfile, ctypes, hashlib, pathlib, json"], check=True)
    dest.rename(out)
print("Local runtime ready.")
