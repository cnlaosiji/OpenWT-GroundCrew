# SPDX-License-Identifier: GPL-3.0-only
"""Entry point. Host pins trust.json before extraction. Never import a downloaded module."""
import sys, os, stat, hashlib, json, types
from pathlib import Path
def _dispatch():
    here=Path(__file__).absolute().parent
    if not sys.flags.isolated or not sys.flags.dont_write_bytecode or sys.flags.optimize:
        raise ValueError('请使用目标目录 Python -I -B -X utf8')
    for p in [here,*here.parents]:
        if getattr(p.lstat(),'st_file_attributes',0)&stat.FILE_ATTRIBUTE_REPARSE_POINT:raise ValueError('工具路径含重解析点')
    def load(name):
        p=here/name
        if not p.is_file() or p.lstat().st_nlink!=1 or p.lstat().st_file_attributes&stat.FILE_ATTRIBUTE_REPARSE_POINT:
            raise ValueError('工具文件缺失或路径异常 '+name)
        return p.read_bytes()
    def hashof(b):return hashlib.sha256(b).hexdigest()
    manifest=json.loads(load('trust.json'))
    files=manifest['files']
    payload={k:v for k,v in files.items() if k not in ('pair.py','quick.py')}
    if set(files)!=set(payload)|{'pair.py','quick.py'} or hashof(json.dumps(payload,sort_keys=True).encode())!='9863bca1e8a60ce4ceb66dc0ee51f881253bcc9c1c309a9bec3177b3e3d761b5':
        raise ValueError('工具信任清单不匹配')
    if any(p.name not in files and p.suffix.lower() in ('.py','.pyc','.pyd') for p in here.iterdir()):
        raise ValueError('受信工具目录有额外脚本')
    raw={name:load(name) for name in files}
    if any(hashof(raw[name])!=h for name,h in files.items()):raise ValueError('工具或模板被修改')
    for name in ('layout','engine','display'):
        if name=='display' and 'display'=='engine':break
        mod=types.ModuleType(name)
        mod.__file__=str(here/(name+'.py'))
        sys.modules[name]=mod
        if name=='display':mod.__name__='__main__'
        exec(compile(raw[name+'.py'],mod.__file__,'exec'),mod.__dict__)
try:_dispatch()
except Exception as e:
    print(json.dumps(dict(ok=False,id='wop.fc',code='trust_or_runtime',errorCode='trust_or_runtime',state='blocked',message=str(e)[:250],error=str(e)[:250]),ensure_ascii=False))
    raise SystemExit(1)

