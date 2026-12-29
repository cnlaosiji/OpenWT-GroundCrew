# SPDX-License-Identifier: GPL-3.0-only
PIN={'id': 'groundcrew.fixes.v1_0_2', 'version': '0.1.1', 'category': '版本补丁', 'buildId': '2.63.0.32-9501ac2dfa2269b3', 'includes': ['GC102-001', 'GC102-002'], 'openwtVersion': '1.0.2', 'files': {'delta.json': 'be53aa6aa210845486e417c6b2976e8c2f797c271f9eb2b45fb01b1e5fbd6b0a', 'fixes.json': 'c60dce894e89d516378209301f81959d5d10e65e971163503b45add047652aa7', 'FIXES.md': '9fb9445728052de8cbfe10a08170fcabdbf8d373fa536654c083b7a5be0d3c6a'}, 'before': {'backend/maps.py': '1176253141628b7f21aa502a40cf68ddcb180cf152548827e67afb8a3444a113', 'client/gui.vromfs.bin': '166354f8b728f57276c1d8fcaff724dcdf20e7755144bf725b7a389525141522', 'data/mode-worlds/catalog.json': 'afecba3d35c4483a6a6803cf2ae4dd9d4aa973666b9e9821163036f473a07e31', 'core/reactive_gui.py': 'eba415286deee90f909e4fc78cc4e8d3082ba067edebc94e59aac47797bbaa0c', 'manifests/client.json': 'af80e61ede8e38ec7c0e6510ea54cec1ecef590b0fdc573133114ee448b6ce15', 'manifests/published.json': '8a17b83ca0632056455f4dabd1dc57e7891f9223256349ed8d7d6adf87d44041', 'backend/modifications.py': '7fbcf145a484b5d4533b0aa36bd077bdd6f84e9745044bc65f8c40fc6e74fc87', 'backend/service.py': 'f173895dafe1d520da4d8bea7b6a6717a8fbec97fe5034032baa63717ec5078a', 'data/modification-catalog.json': '3c3a4ca6924fc4190f8c9c2affe95e4ce76b9be9dfa3847c5de74adcba70a0b9', 'client/win64/aces.exe': 'b4513f5e0ccebe85b9c6cf61211f1f56edd79f99fe92eadc775a7a63a8c6b40a'}, 'after': {'core/reactive_gui.py': 'f68f4965d7efb117cd4fe1362b4aa86b1ea5c13a5d79c93170f873f88b328083', 'backend/maps.py': '6052f43eee3475d05d1b2927954f392cdfbc6b5804bfc49f21b3b5f9e1b2b39d'}}

import base64, io, argparse, contextlib, ctypes as ct, hashlib, json, os, stat, sys, tempfile, zipfile
from pathlib import Path
from ctypes import wintypes as wt

ID=PIN['id']
LOCK='work/release-263.lock'
STORE='work/'+ID
RECEIPT=STORE+'/installed.json'
BLOCK=['work/'+n for n in ('update-txn','mod-runtime/pending-change','mod-mount-live','offline263-active.request','standalone-patch-txn','decals-1.8.lock')]+['.wop-launcher/standalone/pending.json']
TARGETS=tuple(PIN['after'])
sha=lambda b:hashlib.sha256(b).hexdigest()
def encode(obj):
    return json.dumps(obj,sort_keys=True,separators=(',',':')).encode()
def need(ok,code):
    if not ok:raise ValueError(code)
def physical(p):
    for q in [*reversed(p.parents),p]:
        try:s=q.lstat()
        except FileNotFoundError:continue
        need(not s.st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT,'unsafe_path')
        if not stat.S_ISDIR(s.st_mode):
            need(q==p and stat.S_ISREG(s.st_mode) and s.st_nlink==1,'unsafe_path')
    return p
def read(p,limit=2<<20):
    physical(p)
    try:
        with p.open('rb') as f:b=f.read(limit+1)
    except FileNotFoundError:return None
    need(len(b)<=limit,'oversize')
    return b
def digest(p):
    with physical(p).open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def atomic(p,old,new):
    physical(p)
    with tempfile.NamedTemporaryFile(dir=p.parent,delete=False) as f:
        tmp=Path(f.name)
        f.write(new)
        f.flush()
        os.fsync(f.fileno())
    try:
        need(read(p)==old,'changed')
        if old is None:os.rename(tmp,p) # Windows fails if destination appeared
        else:os.replace(tmp,p)
    finally:tmp.unlink(missing_ok=True)
K=ct.WinDLL('kernel32',use_last_error=True)
K.CreateMutexW.restype=K.CreateToolhelp32Snapshot.restype=wt.HANDLE
@contextlib.contextmanager
def mutex(root):
    name='Local\\OpenWT.mods.'+sha(str(root.resolve()).casefold().encode())
    h=wt.HANDLE(K.CreateMutexW(None,False,ct.c_wchar_p(name)))
    need(h.value,'mutex_failed')
    try:
        need(K.WaitForSingleObject(h,0) in (0,128),'busy')
        try:yield
        finally:K.ReleaseMutex(h)
    finally:K.CloseHandle(h)
def running():
    class Entry(ct.Structure):
        _fields_=[('size',wt.DWORD),('usage',wt.DWORD),('pid',wt.DWORD),('heap',ct.c_size_t),
                  ('module',wt.DWORD),('threads',wt.DWORD),('parent',wt.DWORD),('priority',wt.LONG),
                  ('flags',wt.DWORD),('exe',wt.WCHAR*260)]
    h=wt.HANDLE(K.CreateToolhelp32Snapshot(2,0))
    need(h.value not in (None,wt.HANDLE(-1).value),'process_probe')
    try:
        e=Entry()
        e.size=ct.sizeof(e)
        more=K.Process32FirstW(h,ct.byref(e))
        while more:
            if e.exe.casefold() in ('aces.exe','aces64.exe','openwt.exe'):return True
            more=K.Process32NextW(h,ct.byref(e))
        need(ct.get_last_error()==18,'process_probe')
        return False
    finally:K.CloseHandle(h)
def idle(r):
    need(not any(os.path.lexists(physical(r/n)) for n in BLOCK) and not running(),'busy')
def host(r):
    need(physical(r/'OpenWT.exe').is_file() and physical(r/'work').is_dir(),'wrong_root')
    for n,h in PIN['before'].items():
        if n not in TARGETS:need(digest(r/n)==h,'baseline:'+n)
    meta=json.loads(read(r/'manifests/client.json'))
    need(meta['buildId']==PIN['buildId'] and meta['openwtVersion']==PIN['openwtVersion'],'wrong_build')
BASE=PIN['version']
ORIGINAL=''
def order(v):
    return tuple(map(int,v.split('.'))) if v else (-1,)
def backup(r,h):
    return r/STORE/(h+'.bak')
def saved(r,h):
    b=read(backup(r,h))
    need(b is not None and sha(b)==h,'backup_conflict')
    return b
def remember(p,b):
    existing=read(p)
    if existing is None:atomic(p,None,b)
    need(read(p)==b,'backup_conflict')

def unpack(encoded):
    # The C# parent authenticates each entire tuple and pins the context digest.
    # There are no user-controlled filenames in the wire format.
    bundle=base64.b64decode(encoded,validate=True)
    raw,sig,archive=[base64.b64decode(s,validate=True) for s in json.loads(bundle)]
    meta=json.loads(raw)
    need(meta['id']==ID and meta['buildId']==PIN['buildId'] and meta['cumulative'] is True and
         meta['package']['sha256']==sha(archive) and meta['package']['size']==len(archive),'metadata_conflict')
    version=meta['version']
    with zipfile.ZipFile(io.BytesIO(archive)) as z:
        need(sorted(z.namelist())==sorted(PIN['files']),'unexpected_entries')
        for entry in z.infolist():
            need(entry.filename==entry.orig_filename and 0<entry.file_size<524288 and not entry.flag_bits&1 and
                 entry.compress_type in (0,8) and stat.S_IFMT(entry.external_attr>>16) in (0,stat.S_IFREG),'unsafe_entry')
            b=z.read(entry)
            need(sha(b)==meta['members'][entry.filename],'payload_hash')
            if entry.filename=='delta.json':delta=json.loads(b)
    need(set(delta['changes'])==set(TARGETS),'bad_input')
    after={n:delta['changes'][n]['after'] for n in TARGETS}
    need(all(len(h)==64 and not set(h)-set('0123456789abcdef') for h in after.values()),'bad_output')
    if version==BASE:
        need(after==PIN['after'] and meta['members']==PIN['files'],'payload_hash')
    return dict(version=version,key=BASE if version==BASE else sha(raw),after=after,
                package=sha(archive),bundle=bundle,delta=delta)

def patch(old,n,data):
    row=data['delta']['changes'][n]
    need(sha(old)==PIN['before'][n]==row['before'],'bad_input')
    pieces=[]
    end=0
    for a,b,s in row['edits']:
        need(type(a)==type(b)==int and end<=a<=b<=len(old),'range')
        pieces.extend((old[end:a],s.encode()))
        end=b
    new=b''.join(pieces+[old[end:]])
    need(0<len(new)<=2<<20 and sha(new)==data['after'][n],'bad_output')
    return new

def run(root,op,context_hash,token=None):
    r=physical(Path(root).absolute())
    need(r==r.resolve() and os.name=='nt','root')
    raw=read(Path(__file__).parent/'context.json',10<<20)
    need(raw is not None and sha(raw)==context_hash,'metadata_conflict')
    context=json.loads(raw)
    candidate=unpack(context['candidate']) if context['candidate'] else None
    known={k:unpack(v) for k,v in context['known'].items()}
    original={n:PIN['before'][n] for n in TARGETS}
    root_id=sha(str(r).casefold().encode())
    legacy=encode(dict(owner=ID,version=BASE,root=root_id,pins=sha(encode(PIN))))
    lock,rec=r/LOCK,r/RECEIPT
    def version(k):
        if k in (ORIGINAL,BASE):return k
        need(isinstance(k,str) and k in known,'metadata_conflict')
        return known[k]['version']
    def receipt(k):
        if not k:return None
        if k==BASE:return legacy
        return encode(dict(owner=ID,root=root_id,version=version(k),catalog=k,package=known[k]['package']))
    def hashes(k):
        if not k:return original
        return PIN['after'] if k==BASE else known[k]['after']
    def marker(a,b):
        # Retain the old lock bytes for original <-> 0.1.1.
        if {a,b}=={ORIGINAL,BASE}:
            return encode(dict(owner=ID,action='install' if b else 'uninstall',receipt=sha(legacy)))
        return encode(dict(owner=ID,schema=2,root=root_id,prior=a,next=b))
    def info(k,**extra):
        return dict(id=ID,version=version(k) or BASE,installedVersion=version(k),installed=bool(k),
                    canRollback=bool(k),launchAllowed=True,**extra)
    def verify_stored():
        for key,data in known.items():
            need(key==data['key'] and key not in (ORIGINAL,BASE) and
                 read(r/STORE/(key+'.bundle'))==data['bundle'],'metadata_conflict')
    with mutex(r):
        idle(r)
        journal=read(lock,8192)
        if journal is not None:
            if journal==marker(ORIGINAL,BASE):a,b=ORIGINAL,BASE
            elif journal==marker(BASE,ORIGINAL):a,b=BASE,ORIGINAL
            else:
                try:
                    j=json.loads(journal)
                    a,b=j['prior'],j['next']
                    need(all(type(x)==str and (x in (ORIGINAL,BASE) or
                         len(x)==64 and not set(x)-set('0123456789abcdef')) for x in (a,b)) and
                         a!=b and journal==marker(a,b),'foreign_lock')
                except (KeyError,TypeError,ValueError,RecursionError):raise ValueError('foreign_lock')
            need(op=='recover','recovery_required')
        host(r)
        verify_stored()
        prior=read(rec,8192)
        current={n:read(r/n) for n in TARGETS}
        if journal is not None:
            need(not b or order(version(b))>order(version(a)),'foreign_lock')
            need(prior in (receipt(a),receipt(b)),'receipt_conflict')
            for n,x in current.items():
                need(x and sha(x) in (hashes(a)[n],hashes(b)[n]),'target_conflict:'+n)
                saved(r,original[n])
            # Recovery always restores the exact pre-transaction version, not
            # necessarily the unpatched game. Both revisions are authenticated.
            dest={n:saved(r,hashes(a)[n]) for n in TARGETS}
            result=a
        else:
            keys=[k for k in [ORIGINAL,BASE,*known] if prior==receipt(k)]
            need(len(keys)==1,'receipt_conflict')
            a=keys[0]
            for n,x in current.items():
                need(x and sha(x)==hashes(a)[n],'target_conflict:'+n)
            originals={n:saved(r,h) for n,h in original.items()} if a else current
            if op in ('status','prelaunch','recover'):return info(a)
            action=op.removeprefix('preview-')
            need(action in ('install','uninstall') and (candidate is not None)==(action=='install'),'action')
            b=ORIGINAL
            package=None
            dest=originals
            if candidate:
                b=candidate['key']
                package=candidate['package']
                before,after=order(version(a)),order(candidate['version'])
                need(after>=before,'downgrade')
                need(after!=before or b==a,'version_conflict')
                dest={n:patch(originals[n],n,candidate) for n in TARGETS}
            plan=sha(encode([root_id,action,sha(prior) if prior else None,b,package]))
            if op.startswith('preview-'):return info(a,token=plan,changes=a!=b)
            need(token==plan,'stale_preview')
            if a==b:return info(a,unchanged=True)
            physical(r/STORE).mkdir(exist_ok=True)
            if b not in (BASE,ORIGINAL):
                remember(r/STORE/(b+'.bundle'),candidate['bundle'])
                known[b]=candidate
            for n,x in current.items():
                remember(backup(r,hashes(a)[n]),x)
                saved(r,original[n])
            idle(r)
            verify_stored()
            need(read(rec)==prior and all(read(r/n)==x for n,x in current.items()),'changed')
            journal=marker(a,b)
            atomic(lock,None,journal)
            result=b
        final=receipt(result)
        for n,x in dest.items():
            idle(r)
            need(read(lock)==journal and read(rec)==prior,'lock_changed')
            if current[n]!=x:atomic(r/n,current[n],x)
        need(all(read(r/n)==x for n,x in dest.items()),'write_failed')
        verify_stored()
        need(read(rec)==prior and read(lock)==journal,'changed')
        if prior!=final:
            if final is None:rec.unlink()
            else:atomic(rec,prior,final)
        need(read(rec)==final and read(lock)==journal,'changed')
        lock.unlink()
        return info(result)
if __name__=='__main__':
    cli=argparse.ArgumentParser(allow_abbrev=False)
    cli.add_argument('op',choices=['status','prelaunch','recover','preview-install','install','preview-uninstall','uninstall'])
    cli.add_argument('--root',required=True)
    cli.add_argument('--context-sha',required=True)
    cli.add_argument('--token')
    args=cli.parse_args()
    try:
        result=run(args.root,args.op,args.context_sha,args.token)
        print(json.dumps(dict(ok=True,**result)))
    except Exception as e:
        print(json.dumps(dict(ok=False,launchAllowed=False,error=str(e) if type(e)==ValueError else type(e).__name__)))
        sys.exit(1)
