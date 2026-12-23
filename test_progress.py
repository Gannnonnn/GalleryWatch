import library_update as u
import tkinter as tk
from tkinter import ttk
import tempfile,queue,time
from pathlib import Path
def widgets(w):
 for child in w.winfo_children():
  yield child
  yield from widgets(child)
with tempfile.TemporaryDirectory() as td:
 u.LOGDIR=Path(td)
 def scan(cb):
  u.report('核验下载',1,2,'模拟记录');u.pulse('BT 分块 1/2');time.sleep(.65);return ([dict(status='新版已入库',title='done',gid='1'),dict(status='可更新',title='pending',gid='2'),dict(status='旧档差异',title='review',gid='3')],[],0)
 u.scan=scan
 original=tk.Tk.mainloop
 checks=[]
 def smoke(w):
  w.withdraw()
  def button():
   next(x for x in widgets(w) if isinstance(x,ttk.Button) and x.cget('text')=='核验下载').invoke()
  def check():
   bar=next(x for x in widgets(w) if isinstance(x,ttk.Progressbar))
   checks.append(float(bar['value']))
   if len(checks)==2:
    tree=next(x for x in widgets(w) if isinstance(x,ttk.Treeview));checks.append([tree.set(i,'title') for i in tree.get_children()])
  w.after(10,button);w.after(450,check);w.after(1100,check);w.after(1300,w.destroy)
  original(w)
 tk.Tk.mainloop=smoke
 u.ui()
 assert checks==[50,100,['pending','review']],checks
 assert '模拟记录' in next(u.LOGDIR.glob('*.log')).read_text(encoding='utf8')
 q=queue.Queue()
 def fail():raise ValueError('故障测试')
 u.eventlog(q,'测试',fail)
 assert list(q.queue)[-1]==('err','故障测试')
 u.LOGDIR=Path(td)/'conflict';u.LOGDIR.write_text('test')
 u.eventlog(q,'模拟日志写入失败',lambda:'ok')
 assert list(q.queue)[-1]==('done','ok') and any(t=='warn' for t,v in q.queue)
 print('PASS live GUI progress, log, error, unavailable log directory')
