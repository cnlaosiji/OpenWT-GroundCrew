# SPDX-License-Identifier: GPL-3.0-only
PIN={'id': 'groundcrew.fixes.v1_0_2', 'version': '0.1.1', 'category': '版本补丁', 'buildId': '2.63.0.32-9501ac2dfa2269b3', 'includes': ['GC102-001', 'GC102-002'], 'openwtVersion': '1.0.2', 'files': {'delta.json': 'be53aa6aa210845486e417c6b2976e8c2f797c271f9eb2b45fb01b1e5fbd6b0a', 'fixes.json': 'c60dce894e89d516378209301f81959d5d10e65e971163503b45add047652aa7', 'FIXES.md': '9fb9445728052de8cbfe10a08170fcabdbf8d373fa536654c083b7a5be0d3c6a'}, 'before': {'backend/maps.py': '1176253141628b7f21aa502a40cf68ddcb180cf152548827e67afb8a3444a113', 'client/gui.vromfs.bin': '166354f8b728f57276c1d8fcaff724dcdf20e7755144bf725b7a389525141522', 'data/mode-worlds/catalog.json': 'afecba3d35c4483a6a6803cf2ae4dd9d4aa973666b9e9821163036f473a07e31', 'core/reactive_gui.py': 'eba415286deee90f909e4fc78cc4e8d3082ba067edebc94e59aac47797bbaa0c', 'manifests/client.json': 'af80e61ede8e38ec7c0e6510ea54cec1ecef590b0fdc573133114ee448b6ce15', 'manifests/published.json': '8a17b83ca0632056455f4dabd1dc57e7891f9223256349ed8d7d6adf87d44041', 'backend/modifications.py': '7fbcf145a484b5d4533b0aa36bd077bdd6f84e9745044bc65f8c40fc6e74fc87', 'backend/service.py': 'f173895dafe1d520da4d8bea7b6a6717a8fbec97fe5034032baa63717ec5078a', 'data/modification-catalog.json': '3c3a4ca6924fc4190f8c9c2affe95e4ce76b9be9dfa3847c5de74adcba70a0b9', 'client/win64/aces.exe': 'b4513f5e0ccebe85b9c6cf61211f1f56edd79f99fe92eadc775a7a63a8c6b40a'}, 'after': {'core/reactive_gui.py': 'f68f4965d7efb117cd4fe1362b4aa86b1ea5c13a5d79c93170f873f88b328083', 'backend/maps.py': '6052f43eee3475d05d1b2927954f392cdfbc6b5804bfc49f21b3b5f9e1b2b39d'}}

import re, base64, io, argparse, contextlib, ctypes as ct, hashlib, json, os, stat, sys, tempfile, zipfile
from pathlib import Path
from ctypes import wintypes as wt

ID=PIN['id']
LOCK='work/release-263.lock'
STORE='work/'+ID
RECEIPT=STORE+'/installed.json'
BLOCK=['work/'+n for n in ('update-txn','mod-runtime/pending-change','mod-mount-live','offline263-active.request','standalone-patch-txn','decals-1.8.lock')]+['.wop-launcher/standalone/pending.json']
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
COMPOSER='core/session_composer.py'
BRIDGE_SHA='dbb21d58b4e66ac1122d83f703468118c0c9dc3cfcd6f91c1440b400b1198eac'
BASE=PIN['version']
ORIGINAL=''
GAME='client/game.vromfs.bin'
GAME_HASH='01f8e668ee2fbb7b74bd746258d11b0556f5c20545886fadb7d9792367a1636f'
LEGACY=tuple(PIN['after'])
FIXED={k:h for k,h in PIN['before'].items() if k!='client/win64/aces.exe'}
def order(v):
    return tuple(map(int,v.split('.'))) if v else (-1,)
def hexhash(s):
    return type(s)==str and len(s)==64 and all(c in '0123456789abcdef' for c in s)
def backup(r,h):
    need(hexhash(h),'backup_conflict')
    return r/STORE/(h+'.bak')
def saved(r,h):
    raw=read(backup(r,h))
    need(raw is not None and sha(raw)==h,'backup_conflict')
    return raw
def remember(p,b):
    old=read(p)
    if old is None:atomic(p,None,b)
    need(read(p)==b,'backup_conflict')
def unique(items):
    doc=dict(items)
    need(len(doc)==len(items),'duplicate')
    return doc
def parse(raw):
    return json.loads(raw.decode('utf8'),object_pairs_hook=unique)
def binary(s):
    return base64.b64decode(s,validate=True)

def verify(context,raw,signature):
    # Re-verify the exact signed bytes with the parent's fixed P-256 SPKI.
    # The SPKI is from the authenticated context, never from an asset.
    spki=binary(context['spki'])
    need(len(spki)==91 and sha(spki)==context['pin'] and
         spki[:27]==bytes.fromhex('3059301306072a8648ce3d020106082a8648ce3d03010703420004'),'signature')
    sig=binary(signature)
    need(len(sig)==64 and base64.b64encode(sig)==signature,'signature')
    api=ct.WinDLL('bcrypt.dll',winmode=0x800)
    provider,key=wt.HANDLE(),wt.HANDLE()
    blob=b'ECS1'+(32).to_bytes(4,'little')+spki[-64:]
    need(api.BCryptOpenAlgorithmProvider(ct.byref(provider),'ECDSA_P256',None,0)==0,'signature')
    try:
        need(api.BCryptImportKeyPair(provider,None,'ECCPUBLICBLOB',ct.byref(key),blob,len(blob),0)==0,'signature')
        try:need(api.BCryptVerifySignature(key,None,hashlib.sha256(raw).digest(),32,sig,64,0)==0,'signature')
        finally:api.BCryptDestroyKey(key)
    finally:api.BCryptCloseAlgorithmProvider(provider,0)

def unpack(encoded,context,policy,templates):
    bundle=binary(encoded)
    raw,sig,archive=[binary(s) for s in parse(bundle)]
    verify(context,raw,sig)
    meta=parse(raw)
    version=meta['version']
    schema=meta['schema']
    need(type(schema)==int and schema in (1,2) and meta['id']==ID and
         meta['openwtVersion']==PIN['openwtVersion'] and meta['buildId']==PIN['buildId'] and
         meta['cumulative'] is True and meta['category']==PIN['category'] and
         meta['package']['sha256']==sha(archive) and meta['package']['size']==len(archive)<=1<<20,
         'metadata_conflict')
    need(re.fullmatch(r'(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){2}',version) and
         order(version)>=order(BASE if schema==1 else '0.1.3'),'unsupported_version')
    if schema==2:
        targets=meta['targets']
        need(meta['minLauncherVersion']=='0.6.9' and type(targets)==list and 1<=len(targets)<=32 and
             sorted(set(targets))==targets and all(n in policy for n in targets),'unsafe_target')
    else:targets=sorted(LEGACY)
    with zipfile.ZipFile(io.BytesIO(archive)) as z:
        need(sorted(z.namelist())==sorted(PIN['files'])==sorted(meta['members']),'unexpected_entries')
        for entry in z.infolist():
            need(entry.filename==entry.orig_filename and 0<entry.file_size<524288 and not entry.flag_bits&1 and
                 entry.compress_type in (0,8) and stat.S_IFMT(entry.external_attr>>16) in (0,stat.S_IFREG),'unsafe_entry')
            b=z.read(entry)
            need(sha(b)==meta['members'][entry.filename],'payload_hash')
            if entry.filename=='delta.json':delta=parse(b)
            if entry.filename=='fixes.json':details=parse(b)
    keys=('version','id','buildId','openwtVersion','category','includes','cumulative')
    need(all(details[k]==meta[k] for k in keys),'metadata_conflict')
    before=delta['before']
    if schema==1:
        need(set(delta)=={'before','changes','member','display'} and before==FIXED,'bad_input')
    else:
        need(set(delta)=={'schema','before','changes'} and type(delta['schema'])==int and delta['schema']==2 and
             all(before.get(k)==h for k,h in FIXED.items()),'bad_input')
        for k,h in before.items():
            need(k in FIXED or k==GAME and h==GAME_HASH or k in policy and policy[k]['hash']==h,'dependency')
    need(sorted(delta['changes'])==targets,'bad_input')
    if COMPOSER in before or COMPOSER in targets:
        need(schema==2 and COMPOSER in targets and 'core/reactive_gui.py' in targets
             and 'GC102-014' in meta['includes'] and
             encode(delta['changes'][COMPOSER])==encode(templates['stock']),'bridge_template')
    after={}
    for n,row in delta['changes'].items():
        need(set(row)=={'before','after','edits'} and
             policy[n]['hash']==before[n]==row['before'] and hexhash(row['after']),'bad_input')
        after[n]=row['after']
    if version==BASE:
        need(schema==1 and after==PIN['after'] and meta['members']==PIN['files'] and
             sha(raw)=='afb2c06143320cf0a67f63fb1ae316f30ca4acf16859620c655e05f0345fbd6e' and
             sha(archive)=='3ceb70ecaf319303d3514634179016777a88ab0d96575a8425bdc2d35167eaf3','payload_hash')
    return dict(version=version,schema=schema,key=BASE if version==BASE else sha(raw),after=after,before=before,
                package=sha(archive),bundle=bundle,delta=delta)

def patch(old,n,data):
    row=data['delta']['changes'][n]
    need(sha(old)==row['before'],'bad_input')
    pieces=[]
    end=0
    last=-1
    need(len(row['edits'])<=4096,'range')
    for a,b,s in row['edits']:
        need(type(a)==type(b)==int and end<=a<=b<=len(old) and (data['schema']==1 or a!=last)
             and type(s)==str and '\0' not in s,'range')
        pieces.extend((old[end:a],s.encode()))
        end,last=b,a
    new=b''.join(pieces+[old[end:]])
    need(0<len(new)<=2<<20 and sha(new)==data['after'][n],'bad_output')
    if data['schema']==2:
        try:compile(new,n,'exec',dont_inherit=True)
        except (SyntaxError,ValueError,OverflowError):raise ValueError('bad_output')
    return new

def exact(r,n):
    p=physical(r/n)
    need(p.is_file() and p.resolve().relative_to(r).as_posix()==n,'unsafe_path')
    return p

class ComposerView:
    """Authenticated logical view. Neither a backup nor a package supplies fire hooks."""
    def __init__(self,r,templates):
        self.r=r
        p=exact(r,COMPOSER)
        actual=read(p)
        matches=[(k,side) for k,row in templates.items() for side in ('before','after') if sha(actual)==row[side]]
        need(len(matches)==1,'bridge_layout')
        self.layout,side=matches[0]
        row=templates[self.layout]
        unbridged=actual
        if side=='after':
            for a,b,text in row['edits']:
                data=text.encode()
                need(a==b and unbridged[a:a+len(data)]==data,'bridge_layout')
                unbridged=unbridged[:a]+unbridged[a+len(data):]
        need(sha(unbridged)==row['before'],'bridge_layout')
        # These ranges are strictly local to the pinned physical before-images.
        # Remove the two known fire-only blocks in memory for logical backups.
        # Never write that stripped copy to the physical composer path.
        stock=unbridged
        ranges={'stock':(), 'paired':((10368,10524),(8211,8368)),
                'legacy':((10358,10513),(8211,8358))}
        for a,b in ranges[self.layout]:stock=stock[:a]+stock[b:]
        need(sha(stock)==templates['stock']['before'],'bridge_layout')
        def add(raw,recipe):
            for a,b,text in reversed(recipe['edits']):
                need(0<a==b<len(raw),'bridge_template')
                raw=raw[:a]+text.encode()+raw[b:]
            need(sha(raw)==recipe['after'],'bridge_layout')
            return raw
        self.physical_bytes={'before':unbridged,'after':add(unbridged,row)}
        self.logical_bytes={'before':stock,'after':add(stock,templates['stock'])}
        self.side=side
        self.identity=self.stamp()
        self.guard()

    def stamp(self):
        p=exact(self.r,COMPOSER)
        s=p.stat()
        return (self.layout,sha(read(p)),s.st_ino,s.st_mtime_ns)

    def guard(self):
        need(self.stamp()==self.identity and self.identity[1]==sha(self.physical_bytes[self.side]),'bridge_changed')

    def logical(self):
        self.guard()
        return self.logical_bytes[self.side]

    def commit(self,data):
        choices=[key for key,value in self.logical_bytes.items() if value==data]
        need(len(choices)==1,'bridge_template')
        self.guard()
        key=choices[0]
        atomic(exact(self.r,COMPOSER),self.physical_bytes[self.side],self.physical_bytes[key])
        self.side=key
        self.identity=self.stamp()
        self.guard()

def run(root,op,context_hash,token=None):
    r=physical(Path(root).absolute())
    need(r==r.resolve() and os.name=='nt','root')
    r=r.resolve()
    raw=read(Path(__file__).parent/'context.json',10<<20)
    need(raw is not None and sha(raw)==context_hash,'metadata_conflict')
    context=parse(raw)
    policy=parse(binary(context['policy']))
    bridge=binary(context['bridge'])
    need(sha(bridge)==BRIDGE_SHA,'bridge_template')
    templates=parse(bridge)
    candidate=unpack(context['candidate'],context,policy,templates) if context['candidate'] else None
    known={k:unpack(v,context,policy,templates) for k,v in context['known'].items()}
    # Do not change the canonical legacy hash: old 0.1.1 receipts depend on PIN.
    root_id=sha(str(r).casefold().encode())
    legacy=encode(dict(owner=ID,version=BASE,root=root_id,pins=sha(encode(PIN))))
    lock,rec=r/LOCK,r/RECEIPT
    def version(k):
        if k in (ORIGINAL,BASE):return k
        need(hexhash(k) and k in known,'metadata_conflict')
        return known[k]['version']
    def schema(k):
        return (1 if k==BASE else known[k]['schema']) if k else 0
    def receipt(k):
        if not k:return None
        if k==BASE:return legacy
        return encode(dict(owner=ID,root=root_id,version=version(k),catalog=k,package=known[k]['package']))
    def hashes(k):
        if not k:return {}
        return PIN['after'] if k==BASE else known[k]['after']
    def marker(a,b,layout=''):
        if {a,b}=={ORIGINAL,BASE}:
            return encode(dict(owner=ID,action='install' if b else 'uninstall',receipt=sha(legacy)))
        record=dict(owner=ID,schema=2,root=root_id,prior=a,next=b)
        if layout:
            need(layout in templates,'foreign_lock')
            record['bridgeLayout']=layout
        return encode(record)
    def info(k,**extra):
        return dict(id=ID,version=version(k) or BASE,installedVersion=version(k),installed=bool(k),
                    installedSchema=schema(k),installedTargets=sorted(hashes(k)),canRollback=bool(k),launchAllowed=True,**extra)
    def verify_stored():
        for key,data in known.items():
            need(hexhash(key) and key==data['key'] and
                 read(r/STORE/(key+'.bundle'))==data['bundle'],'metadata_conflict')
    def host(deps,targets):
        need(physical(r/'OpenWT.exe').is_file() and physical(r/'work').is_dir(),'wrong_root')
        for n,h in deps.items():
            if n not in targets:
                need(digest(exact(r,n))==h,('baseline:' if n in PIN['before'] else 'dependency:')+n)
        manifest=read(exact(r,'manifests/published.json'))
        need(sha(manifest)==FIXED['manifests/published.json'],'wrong_build')
        pub=parse(manifest)
        need(pub['buildId']==PIN['buildId'] and pub['core']['game.vromfs.bin']==GAME_HASH and
             all(pub['files'].get(n)==x['hash'] for n,x in policy.items()),'wrong_build')
        meta=parse(read(r/'manifests/client.json'))
        need(meta['buildId']==PIN['buildId'] and meta['openwtVersion']==PIN['openwtVersion'],'wrong_build')

    with mutex(r):
        idle(r)
        journal=read(lock,8192)
        recorded=''
        if journal is not None:
            if journal==marker(ORIGINAL,BASE):a,b=ORIGINAL,BASE
            elif journal==marker(BASE,ORIGINAL):a,b=BASE,ORIGINAL
            else:
                try:
                    j=parse(journal)
                    a,b=j['prior'],j['next']
                    recorded=j.get('bridgeLayout','')
                    need(all(x in (ORIGINAL,BASE) or hexhash(x) for x in (a,b)) and
                         a!=b and journal==marker(a,b,recorded),'foreign_lock')
                except (KeyError,TypeError,ValueError,RecursionError):raise ValueError('foreign_lock')
            need(op=='recover','recovery_required')
        verify_stored()
        prior=read(rec,8192)
        if journal is None:
            keys=[k for k in [ORIGINAL,BASE,*known] if prior==receipt(k)]
            need(len(keys)==1,'receipt_conflict')
            a=keys[0]
            b=candidate['key'] if candidate else ORIGINAL
            upcoming=candidate
        else:
            need(not b or order(version(b))>order(version(a)) and schema(b)>=schema(a),'foreign_lock')
            need(prior in (receipt(a),receipt(b)),'receipt_conflict')
            upcoming=known.get(b)

        old=hashes(a)
        new=upcoming['after'] if upcoming else hashes(b)
        union=set(old)|set(new)
        # Keep the original v1 write order and use ordinal order for dynamic transitions.
        targets=LEGACY if union==set(LEGACY) and schema(a)<=1 and (not upcoming or upcoming['schema']==1) else sorted(union)
        deps=dict(PIN['before'])
        for data in (known.get(a),upcoming):
            if data:deps.update(data['before'])
        host(deps,union)
        original={n:policy[n]['hash'] for n in targets}
        view=ComposerView(r,templates) if COMPOSER in union else None
        layout=view.layout if view else ''
        if journal is not None:need(layout==recorded,'bridge_changed')
        def observe(n):
            return view.logical() if n==COMPOSER else read(exact(r,n))
        def guard():
            if view:view.guard()
        current={n:observe(n) for n in targets}
        for n,x in current.items():
            allowed={old.get(n,original[n])}
            if journal is not None:allowed.add(new.get(n,original[n]))
            need(x and sha(x) in allowed,'target_conflict:'+n)
        if journal is not None:
            # All originals and pre-action versions must be present and valid
            # before any recovery write. Unknown edits are never overwritten.
            for n in targets:saved(r,original[n])
            dest={n:saved(r,old.get(n,original[n])) for n in targets}
            result=a
        else:
            originals={n:saved(r,original[n]) if n in old else current[n] for n in targets}
            if op in ('status','prelaunch','recover'):return info(a)
            action=op.removeprefix('preview-')
            need(action in ('install','uninstall') and bool(candidate)==(action=='install'),'action')
            package=None
            dest=dict(originals)
            if candidate:
                package=candidate['package']
                before,after=order(version(a)),order(candidate['version'])
                need(after>=before,'downgrade')
                need(after!=before or b==a,'version_conflict')
                need(candidate['schema']>=schema(a),'schema_downgrade')
                for n in new:dest[n]=patch(originals[n],n,candidate)
            # Check all pre-existing destinations in the backup store before writing.
            for n,x in current.items():
                cached=read(backup(r,sha(x)))
                need(cached is None or cached==x,'backup_conflict')
            if candidate and b not in (BASE,a):
                found=read(r/STORE/(b+'.bundle'))
                need(found is None or found==candidate['bundle'],'metadata_conflict')
            binding=[root_id,action,sha(prior) if prior else None,b,package,sorted(union),deps]
            if view:binding.append(view.identity)
            plan=sha(encode(binding))
            if op.startswith('preview-'):
                return info(a,token=plan,changes=a!=b,affectedTargets=sorted(union),
                            addedTargets=sorted(set(new)-set(old)),removedTargets=sorted(set(old)-set(new)))
            need(token==plan,'stale_preview')
            if a==b:return info(a,unchanged=True)
            physical(r/STORE).mkdir(exist_ok=True)
            if b not in (BASE,ORIGINAL):
                remember(r/STORE/(b+'.bundle'),candidate['bundle'])
                known[b]=candidate
            for n,x in current.items():
                remember(backup(r,sha(x)),x)
                saved(r,original[n])
            idle(r)
            verify_stored()
            guard()
            need(read(rec)==prior and all(observe(n)==x for n,x in current.items()),'changed')
            journal=marker(a,b,layout)
            atomic(lock,None,journal)
            result=b
        final=receipt(result)
        for n,x in dest.items():
            idle(r)
            need(read(lock)==journal and read(rec)==prior,'lock_changed')
            guard()
            if current[n]!=x:
                if n==COMPOSER:view.commit(x)
                else:atomic(exact(r,n),current[n],x)
        need(all(observe(n)==x for n,x in dest.items()),'write_failed')
        verify_stored()
        for n in targets:saved(r,original[n])
        host(deps,union)
        idle(r)
        need(read(rec)==prior and read(lock)==journal,'changed')
        guard()
        if prior!=final:
            if final is None:rec.unlink()
            else:atomic(rec,prior,final)
        need(read(rec)==final and read(lock)==journal,'changed')
        guard()
        need(all(observe(n)==x for n,x in dest.items()),'write_failed')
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
