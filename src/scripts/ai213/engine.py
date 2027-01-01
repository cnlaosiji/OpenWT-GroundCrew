"""Trusted local pairing tool. Run with the target's embedded Python and -B.
The ZIPs are data only. This tool only accepts one locally pinned release and build.
"""
import argparse, hashlib, io, json, os, re, stat, sys, tempfile, uuid, zipfile
from pathlib import Path
sys.dont_write_bytecode = True
sys.path.insert(0,str(Path(__file__).resolve().parent))
from layout import (ADAPTER, BUILD, COMP, CONFIG, GAME, GUI, HELP, HERE, MOD, OWNER,
                    PATHS, PKG, REG, STOCK, VERSION, composer, encoded, helper, need, sha,
                    bridge_state, logical_hash, split_composer, apply_bridge)

PIN=json.loads((HERE/'pins.json').read_bytes())
PRIOR=(PIN['prior'],PIN['prior140'],PIN['prior200'],PIN['prior201'],PIN['prior210'],PIN['prior211'],PIN['prior212'])
need(tuple(p['version'] for p in PRIOR)==('1.3.1','1.4.0','2.0.0','2.0.1','2.1.0','2.1.1','2.1.2') and
     all(p['composer']==PIN['composer'] for p in PRIOR),'旧版配套指纹异常')
PAIRED={'paired':VERSION,**{'upgrade-'+p['version']:p['version'] for p in PRIOR}}
NATIVE=('native-only',*('native-only-'+p['version'] for p in PRIOR))
STORE='work/groundcrew-wop.fc'
RECEIPT=STORE+'/installed.json'
LOCK='work/release-263.lock'
BASE_PATHS=PATHS
OLD_LIVE=BASE_PATHS+(RECEIPT,)
ROSTER='backend/task_actor_roster.py'
PATHS=BASE_PATHS+(ROSTER,)
LIVE=OLD_LIVE+(ROSTER,)
BLOCKERS=['work/update-txn','work/mod-runtime/pending-change','work/mod-mount-live',
          'work/offline263-active.request','work/standalone-patch-txn',
          '.wop-launcher/standalone/pending.json','work/decals-1.8.lock','work/groundcrew-hq/txn']

# R6, 017 and 018 reuse the same 016 composer. Authenticate each bundle independently. Its transaction, evidence and backups
# are read-only inputs to the AI service. The AI service never repairs them.
ROSTER='backend/task_actor_roster.py'
FIX='groundcrew.fixes.v1_0_2'
FIXSTORE='work/'+FIX+'/'
PUBLISHED='8a17b83ca0632056455f4dabd1dc57e7891f9223256349ed8d7d6adf87d44041'
R6CAT='4edd183199f9afd606bcd678428397fa049249e800fb8c91c5f6b9792404df1d'
R6ZIP='30ba7afd7534905108fc9b8cda3056a285dff5c9e59e05604eb89a79d7878e1f'
MATCH_TARGETS=('backend/ground_player_ai.py','backend/modes.py')
ALL_TARGETS=sorted([*PIN['patchTargets'],*MATCH_TARGETS])
SIGNED_PATCHES={
    '0.1.6': (R6CAT,R6ZIP,PIN['patchTargets']),
    '0.1.7': ('99865133c443726f8c9a1f9b185852feb784efecda292f25c8d8382d231f7a23','84d83c48bf7a03c5b61edade67b7f5eb3dca11c16d9b92ae0710d3345585efac',ALL_TARGETS),
    '0.1.8': ('b1137ea69c56b0a4a02864e6ad092233c9c29fa30e051b04c1de1cc90ee30f32','9bd64c5bb4a80984c687cbbfc43b9210e9f28b901c086f97e59980955caa93d8',ALL_TARGETS),
}
def signed_patch(raw,signature):
    import ctypes as ct, base64
    from ctypes import wintypes as wt
    spki=base64.b64decode('MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAET8+AYTf5yelDuJS4ND6yRTXKlocWBuACq6/GdJ+d28l8/Fl9H7obQOvFDlfY2+x1EP8oMNAnpRjAcVjSaqXtEA==')
    def verify(ok,_label):
        need(ok,'综合补丁正式签名无效')
    sig=base64.b64decode(signature,validate=True)
    verify(len(sig)==64 and base64.b64encode(sig)==signature,'signature')
    api=ct.WinDLL('bcrypt.dll',winmode=0x800)
    provider,key=wt.HANDLE(),wt.HANDLE()
    blob=b'ECS1'+(32).to_bytes(4,'little')+spki[-64:]
    verify(api.BCryptOpenAlgorithmProvider(ct.byref(provider),'ECDSA_P256',None,0)==0,'signature')
    try:
        verify(api.BCryptImportKeyPair(provider,None,'ECCPUBLICBLOB',ct.byref(key),blob,len(blob),0)==0,'signature')
        try:verify(api.BCryptVerifySignature(key,None,hashlib.sha256(raw).digest(),32,sig,64,0)==0,'signature')
        finally:api.BCryptDestroyKey(key)
    finally:api.BCryptCloseAlgorithmProvider(provider,0)


def assert_file(p):
    check_path(p)
    need(p.is_file() and p.stat().st_nlink==1,'拒绝硬链接或缺失文件 '+str(p))
def fixed(root,n,h):
    assert_file(root/n)
    with (root/n).open('rb') as f:
        need(hashlib.file_digest(f,'sha256').hexdigest()==h,'上游文件变化 '+n)
def protected(root):
    import base64
    fixed(root,'manifests/published.json',PUBLISHED)
    manifest=json.loads(read(root/'manifests/published.json'))
    files=manifest['files']
    for n in ['manifests/client.json','runtime/python/python.exe','runtime/python/python314._pth','backend/mod_transaction.py','backend/mod_loader.py']:
        fixed(root,n,files[n])
    assert_file(root/COMP)
    raw=read(root/COMP)
    plain,level=split_composer(raw)
    expected={k:files[k] for k in ALL_TARGETS if k!=COMP}
    rec=read(root/(FIXSTORE+'installed.json'))
    if not level:
        need(rec is None,'补丁回执与原版不一致')
    else:
        need(level==16 and rec,'需要正式 R6、0.1.7、0.1.8 或完整原版')
        version=json.loads(rec).get('version')
        need(version in SIGNED_PATCHES,'综合补丁版本未获批准')
        catalog_hash,zip_hash,targets=SIGNED_PATCHES[version]
        expected_receipt=dict(owner=FIX,version=version,root=sha(str(root.resolve()).casefold().encode()),catalog=catalog_hash,package=zip_hash)
        need(rec==json.dumps(expected_receipt,sort_keys=True,separators=(',',':')).encode(),'综合补丁回执不匹配')
        assert_file(root/(FIXSTORE+'installed.json'))
        bundle_name=FIXSTORE+catalog_hash+'.bundle'
        assert_file(root/bundle_name)
        bundle=read(root/bundle_name,1<<20)
        cat,sig,archive=[base64.b64decode(x,validate=True) for x in json.loads(bundle)]
        need(sha(cat)==catalog_hash and sha(archive)==zip_hash,'综合补丁不匹配受信版本')
        signed_patch(cat,sig)
        info=json.loads(cat)
        need(info['version']==version and info['targets']==targets and info['package']['sha256']==zip_hash,
             '已签目录与补丁目标不符')
        with zipfile.ZipFile(io.BytesIO(archive)) as z:
            delta=json.loads(z.read('delta.json'))
        need(sorted(delta['changes'])==targets and ROSTER not in delta['before'] and ROSTER not in targets,'补丁目标冲突')
        for name,item in delta['changes'].items():
            need(item['before']==files[name],'上游文件不匹配 '+name)
            fixed(root,FIXSTORE+item['before']+'.bak',item['before'])
            if name!=COMP:expected[name]=item['after']
        for name,h in delta['before'].items():
            if name not in delta['changes'] and name not in (GAME,GUI):fixed(root,name,h)
    for n,h in expected.items():fixed(root,n,h)
    return [level,digest(rec),sha(bundle) if rec else None]
def roster_bytes(original):
    b=read(HERE/'roster.delta.json')
    need(sha(b)==PIN['roster']['delta'],'编队差分异常')
    spec=json.loads(b)
    need(list(spec)==[ROSTER] and sha(original)==spec[ROSTER]['before']==PIN['roster']['before'],'编队基线异常')
    pieces=[];last=0
    for start,end,val in spec[ROSTER]['edits']:
        need(last<=start<=end<=len(original) and isinstance(val,str),'编队差分位置异常')
        pieces.extend([original[last:start],val.encode('utf8')])
        last=end
    out=b''.join(pieces+[original[last:]])
    need(sha(out)==spec[ROSTER]['after']==PIN['roster']['after'],'编队结果异常')
    compile(out,ROSTER,'exec')
    return out
# 2.1.0 already owns slot 6. Never classify its receipts as pre-roster.
def has_roster(version):
    return version in ('2.1.0','2.1.1','2.1.2',VERSION)

def verify_roster(d,kind):
    version=PAIRED.get(kind)
    if ROSTER not in d:
        need(not has_roster(version),'缺少编队回执')
        return
    expected=PIN['roster']['before']
    if version==VERSION:expected=PIN['roster']['after']
    elif version=='2.1.2':expected=PIN['prior212']['roster']
    elif version=='2.1.1':expected=PIN['prior211']['roster']
    elif version=='2.1.0':expected=PIN['prior210']['roster']
    need(d[ROSTER]==expected,'编队文件与配套版本不符')

def project_roster(root,kind,before,prior):
    # Each historical slot 6 belongs to its own verified installation.
    # Only replay against the pinned stock member, never a prior patch.
    version=PAIRED.get(kind)
    if not has_roster(version):
        return roster_bytes(before[ROSTER])
    need(version in ('2.1.0','2.1.1','2.1.2') and prior is not None,'配车基线异常')
    verify_roster(hashes(before),kind)
    while digest(prior[ROSTER])!=PIN['roster']['before']:
        expected=PAIRED.get(classify(hashes(prior)))
        need(expected in ('2.1.0','2.1.1') and expected<version,'编队历史不匹配')
        version,prior,_=install_history(root,prior)
        need(version==expected,'编队历史版本异常')
    return roster_bytes(prior[ROSTER])

def legacy_registry_version(saved):
    return next((p['version'] for p in PRIOR if p['version'] in ('2.0.0','2.0.1','2.1.0','2.1.1','2.1.2') and p['package']==digest(saved[PKG])),None)


def check_path(p):
    for part in reversed([p,*p.parents]):
        if os.path.lexists(part):
            s=part.lstat()
            need(not (getattr(s,'st_file_attributes',0)&stat.FILE_ATTRIBUTE_REPARSE_POINT)
                 and not part.is_symlink(),'拒绝重解析路径 '+str(part))
            if part!=p:need(part.is_dir(),'路径不是目录 '+str(part))
    return p
def read(p,limit=16<<20):
    check_path(p)
    if not p.exists():return None
    need(p.is_file() and p.stat().st_size<=limit,'不是受支持的普通文件 '+str(p))
    return p.read_bytes()
def digest(b):return sha(b) if b is not None else None
def hashes(contents):return {name:digest(b) for name,b in contents.items()}
def atomic(p,b):
    check_path(p)
    if b is None:
        p.unlink(missing_ok=True)
        return
    p.parent.mkdir(parents=True,exist_ok=True)
    check_path(p)
    with tempfile.NamedTemporaryFile(dir=p.parent,delete=False) as fh:
        tmp=Path(fh.name)
        try:
            fh.write(b);fh.flush();os.fsync(fh.fileno())
        except BaseException:
            fh.close();tmp.unlink(missing_ok=True);raise
    try:os.replace(tmp,p)
    finally:tmp.unlink(missing_ok=True)
def local_files(root):
    result={n:read(root/n) for n in LIVE}
    for n,data in result.items():
        if data is not None:assert_file(root/n)
    if result[COMP] is not None:
        need((root/COMP).stat().st_nlink==1,'合成器文件存在硬链接')
    return result
def idle(root):
    for n in BLOCKERS:need(not os.path.lexists(root/n),'仍有会话或未结束的事务 '+n)
    need(not os.path.lexists(root/'Mod/wop.fc'),'同名目录冲突')
def same_root(recorded,root):
    return isinstance(recorded,str) and Path(recorded).is_absolute() and Path(recorded)==root

_VERIFIED_MODE='@VERIFIED_MODE_GUI@'
_MODE_CATALOG='@VERIFIED_MODE_CATALOG@'
def mode_proof():
    if not re.fullmatch(r'[0-9a-f]{64}',_VERIFIED_MODE):return {}
    need(re.fullmatch(r'[0-9a-f]{64}',_MODE_CATALOG),'界面组件缺少签名依据')
    return {'modeProof':dict(hash=_VERIFIED_MODE,catalog=_MODE_CATALOG)}

def verify_mode(root):
    path=check_path(root/'core/mode_gui.py')
    expected=mode_proof().get('modeProof',{}).get('hash',PIN['stock']['core/mode_gui.py'])
    need(path.stat().st_nlink==1 and digest(read(path))==expected,'界面组件发生变化，请保留现场')

def host(root):
    need(Path(sys.executable).resolve()==root/'runtime/python/python.exe' and sys.flags.dont_write_bytecode,
         '请使用目标目录 runtime/python/python.exe -B -X utf8')
    need(os.name=='nt','此安装器适用于 Windows')
    check_path(root)
    idle(root)
    protected(root)
    sys.path[:0]=[str(root/p) for p in ('tools','backend','tools/vendor','')]
    for manifest in ('manifests/client.json','manifests/published.json'):
        meta=json.loads(read(root/manifest))
        need(meta.get('buildId')==BUILD,'目标构建不匹配 '+manifest)
        if manifest.startswith('manifests/client'):
            need(meta.get('openwtVersion')=='1.0.2' and meta.get('clientBuild')=='2.63.0.32','客户端版本不匹配')
    for name,d in PIN['stock'].items():
        if name=='core/mode_gui.py':
            verify_mode(root)
            continue
        p=check_path(root/name)
        with p.open('rb') as f:need(hashlib.file_digest(f,'sha256').hexdigest()==d,'上游文件变化 '+name)
    need(PIN['version']==VERSION and PIN['buildId']==BUILD,'工具版本不匹配')
    for n in ('Mod','work','work/mod-runtime'):check_path(root/n)
def package(folder):
    expected=dict(schema=1,id=OWNER,version=VERSION,buildId=BUILD,mod=MOD,adapter=ADAPTER)
    for name in ('artifacts.json','roster.delta.json'):
        external=read(folder/name,1<<20)
        if external is not None:
            assert_file(folder/name)
            need(external==read(HERE/name),'索引输入被修改 '+name)
    for name,key in [('policy.json','policySha256'),('catalog.json','catalogSha256'),('catalog.json.sig','catalogSignatureSha256')]:
        if os.path.lexists(folder/name):
            fixed(folder,name,PIN[key])
    if os.path.lexists(folder/'catalog.json') or os.path.lexists(folder/'catalog.json.sig'):
        for name in ('catalog.json','catalog.json.sig'):assert_file(folder/name)
        signed_patch(read(folder/'catalog.json'),read(folder/'catalog.json.sig'))
    for name in (MOD,ADAPTER):assert_file(folder/name)
    data=json.loads(read(HERE/'artifacts.json',4096))
    need(data==expected and type(data['schema']) is int,'索引输入不匹配')
    blobs={name:read(folder/name,1<<20) for name in [MOD,ADAPTER]}
    need(hashes(blobs)==PIN['artifacts'],'包缺失、被修改或不是受信配对')
    def members(name,allowed):
        with zipfile.ZipFile(io.BytesIO(blobs[name])) as z:
            need(sorted(z.namelist())==sorted(allowed) and all(i.file_size<1<<20 for i in z.infolist()),'包结构异常')
            return {k:z.read(k) for k in allowed}
    mod=members(MOD,['mod.json','scripts/policy_common.das'])
    m=json.loads(mod['mod.json'])
    need(m['id']==OWNER and m['apiVersion']==2 and m['version']==VERSION and m['dependencies']==[],'原生声明不匹配')
    files=members(ADAPTER,['adapter.json','session-patches.json'])
    meta=json.loads(files['adapter.json'])
    data=json.loads(files['session-patches.json'])
    need(meta['id']==OWNER and meta['version']==data['version']==VERSION and meta['buildId']==BUILD
         and meta['modSha256']==sha(blobs[MOD]) and meta['payloadSha256']==sha(files['session-patches.json'])
         and meta['upstreamComposer']==STOCK and meta['composerSha256']==PIN['composer']
         and meta['policySha256']==data['policy']['sha256']==sha(mod['scripts/policy_common.das']),'适配信息不匹配')
    code=helper(data)
    need(sha(code)==meta['helperSha256']==PIN['helper'],'桥接模板不匹配')
    return blobs[MOD],code,data,mod['scripts/policy_common.das']
def replay(root,data,code,policy):
    # Both patches must succeed in memory before any new files are installed.
    import wtvromfs as vr
    ns={}
    need(sha(code)==PIN['helper'],'未核验的适配代码')
    exec(compile(code,HELP,'exec'),ns)
    key=data['policy']['path']
    doc={'loaded':[OWNER],'report':[dict(id=OWNER,version=VERSION)],'ecsScripts':{key:dict(owner=OWNER)}}
    for group,name in [('game',GAME),('gui',GUI)]:
        a=vr.load_archive(root/name)
        need(not vr.checksum_problems(a),'归档完整性异常 '+name)
        wanted={s.encode() for s in data[group]}
        table={e.name:a.inner_bytes[e.offset:e.offset+e.size] for e in a.inner.entries if e.name in wanted}
        if group=='game':
            need(key.encode() not in {e.name for e in a.inner.entries},'策略目标已存在')
            table[key.encode()]=policy
        ns['apply_pair'](table,doc,group)
        need(all(sha(table[k.encode()])==v['after'] for k,v in data[group].items()),'合成校验失败')
def classify(d):
    kind=_classify(d)
    verify_roster(d,kind)
    return kind

def _classify(d):
    sig=logical_hash(d[COMP]),d[HELP],d[PKG]
    legacy=PIN['legacy']
    for p in PRIOR:
        if sig==(p['composer'],p['helper'],p['package']):return 'upgrade-'+p['version']
        if sig==(STOCK,None,p['package']):return 'native-only-'+p['version']
    if sig==(STOCK,None,None):return 'clean'
    if sig==(STOCK,None,PIN['artifacts'][MOD]):return 'native-only'
    if sig==(legacy['composer'],legacy['helper'],legacy['package']):return 'upgrade-1.3.0'
    if sig==(PIN['composer'],PIN['helper'],PIN['artifacts'][MOD]):return 'paired'
    raise ValueError('未知合成器、适配器、模组版本或不完整组合，保留现有文件')
def stock_composer(body,kind):
    if kind=='clean' or kind in NATIVE:return body
    tag=('integrate' if kind=='upgrade-1.3.0' else 'apply_pair')
    lines=body.splitlines(keepends=True)
    for i in reversed(range(len(lines))):
        if lines[i].strip().startswith(('from core.wop_firecontrol import '+tag).encode()):
            del lines[i-1:i+2]
    raw=b''.join(lines)
    need(sha(raw)==STOCK and composer(raw,kind=='upgrade-1.3.0')==body,'无法还原受信上游')
    return raw
def active(doc):return OWNER in doc.get('loaded',[])

def conflicts(mgr,doc,rows):
    blocked=mgr.mc.blocked(doc.get('conflicts',[]))
    invalid=[str(r.get('id') or r.get('name') or '?') for r in rows if r.get('error') and not r.get('missing')]
    return blocked,invalid

def verify_preview(mgr,doc,rows):
    blocked,invalid=conflicts(mgr,doc,rows)
    if blocked or invalid:
        raise PairError('conflict','未解决的资源冲突或无效包：'+str(blocked or ', '.join(invalid))[:300])

def check_current(root,mgr,before):
    doc,rows,_=mgr.preview(root)
    verify_preview(mgr,doc,rows)
    if not before[REG] or doc!=json.loads(before[REG]):
        raise PairError('registry_pending','原生清单与注册表不同，需先在原生管理器同步。')
    return doc

def plan(root,folder):
    import mod_manager as mgr
    before=local_files(root)
    kind=classify(hashes(before))
    pkg,code,data,policy=package(folder)
    plain,bridged=split_composer(before[COMP])
    raw=stock_composer(plain,kind)
    replay(root,data,code,policy)
    prior=None
    cfg=mgr.loader.config(root)
    enabled=cfg['enabled'].get(OWNER,True)
    if kind in PAIRED:
        need(before[RECEIPT] is not None,'配套回执缺失')
        prior=load_install(root,before)
        doc=check_current(root,mgr,before)
        need(active(doc)==enabled,'注册表与模组开关不一致')
        if kind=='paired':return before,before,kind,enabled
    else:
        need(before[RECEIPT] is None,'已有安装记录，需先检查上次安装')
    src=mgr.sources_for(root)
    action='install' if not before[PKG] else 'update'
    if kind!='native-only':
        check=mgr.manage(root,action,str(folder/MOD))
        need(check['ok'] and not check.get('waiting') and not check.get('removed'),check.get('error') or '存在冲突或暂停的模组')
    # Keep user switches. The official API normally enables packages on update.
    cfg['enabled'][OWNER]=enabled
    current,_,_=mgr.preview(root,sources=src)
    src[MOD]=folder/MOD
    doc,rows,_=mgr.preview(root,sources=src,settings=cfg)
    owners=[r for r in rows if r.get('id')==OWNER]
    need(len(owners)==1 and not owners[0].get('error') and owners[0].get('version')==VERSION,'模组重复或无效')
    need(active(doc)==enabled and set(doc['loaded'])-{OWNER}==set(current['loaded'])-{OWNER},'启用状态或其他模组将受影响')
    verify_preview(mgr,doc,rows)
    need(read(folder/MOD)==pkg,'预览期间模组发生变化')
    updated=dict(before)
    updated.update({ROSTER:project_roster(root,kind,before,prior),COMP:composer(raw),HELP:code,PKG:pkg,CONFIG:encoded(cfg),REG:encoded(doc)})
    need(sha(updated[COMP])==PIN['composer'],'合成器结果不匹配')
    updated[COMP]=apply_bridge(updated[COMP],bridged)
    return before,updated,kind,enabled


def tid_dir(root,tid):
    need(isinstance(tid,str) and re.fullmatch('[0-9a-f]{32}',tid),'事务 ID 无效')
    return check_path(root/STORE/tid)
def backup(root,before,tid,cleanup=False):
    store=tid_dir(root,tid)
    store.mkdir(parents=True)
    for i,n in enumerate(LIVE):
        if before[n] is not None:atomic(store/str(i),before[n])
    need(load_backup(root,tid,hashes(before),VERSION,cleanup)==before,'备份回读失败')
def load_backup(root,tid,expected,version,cleanup=False):
    store=tid_dir(root,tid)
    order=LIVE if has_roster(version) else OLD_LIVE
    need(set(expected)==set(order),'历史备份成员不匹配')
    saved={n:read(store/str(i)) for i,n in enumerate(order)}
    for i,n in enumerate(order):
        if saved[n] is not None:assert_file(store/str(i))
    need(hashes(saved)==expected,'备份损坏')
    if cleanup:cleanup_core(root,saved)
    else:classify(expected)
    return saved
NOTICE='groundcrew.hide_model_notice'
NOTICE_ZIP=NOTICE+'.zip'
NOTICE_PATH='Mod/'+NOTICE_ZIP
NOTICE_PINS={'14f9894292bcabbc794e1b25282152ca27379e20eb8de72f906641ce8e002145',
             'a31a4003971cbfb15edb90d62cec0f1a0fb5e35ccaf2dda69da6f808475b1486'}
def notice_hash(root):
    return digest(read(root/NOTICE_PATH,4<<20))

def native_view(mgr,root,sources,cfg):
    doc,rows,_=mgr.preview(root,sources=sources,settings=cfg)
    verify_preview(mgr,doc,rows)
    return doc

def previous_view(doc,owner,version=VERSION):
    # Native previews carry history from the live registry, even when given an
    # explicit historic source list. Reverse only this exact synthetic tombstone
    # in the reconstructed copy, never in the live document or the receipt.
    rid=owner+('.notice' if owner==NOTICE else '.script.policy')
    item=dict(id=rid,type='archive.override' if owner==NOTICE else 'gameplay.script',
              data=dict(archive='lang',source='notice.csv',target='lang/menu.csv') if owner==NOTICE
                   else dict(scripts=['scripts/policy_common.das']),
              owner=owner,required=[],optional=[],version='0.1.0' if owner==NOTICE else version)
    ghost=dict(id=owner,source=owner,enabled=False,missing=True,name=owner,version='',error='模组文件缺失',dependencies=[])
    need(doc['missingResources'].get(rid)==item and [r for r in doc['report'] if r['id']==owner] in ([],[ghost]),
         '无法复核模组变更历史')
    return {**doc,'report':[r for r in doc['report'] if r!=ghost],
        'missingResources':{k:v for k,v in doc['missingResources'].items() if k!=rid}}

def restored_notice(root,receipt,zip_sha,added_under):
    # A notice may have been added under a newer pair and retained across
    # one or more verified rollbacks. Follow only complete rollback edges.
    version=json.loads(receipt)['version']
    if version==VERSION or not added_under:return False
    for folder in check_path(root/STORE).iterdir():
        if not re.fullmatch('[a-f0-9]{32}',folder.name):continue
        raw=read(folder/'intent.json',8192)
        if not raw:continue
        undo=json.loads(raw)
        if (undo.get('operation')!='rollback' or undo.get('owner')!='groundcrew/wop.fc'
            or undo.get('id')!=folder.name or undo.get('build')!=BUILD
            or not same_root(undo.get('root'),root) or undo.get('notice')!=zip_sha
            or undo.get('after',{}).get(RECEIPT)!=sha(receipt)):continue
        need(raw==encoded(undo) and set(undo['after'])==set(LIVE if has_roster(undo.get('version')) else OLD_LIVE)
             and PAIRED.get(classify(undo['after']))==version,'提示回退记录异常')
        newer=load_backup(root,folder.name,undo['before'],undo['version'])
        new_version,saved,_=install_history(root,newer)
        need(new_version>version and undo.get('version') in PAIRED.values() and undo['version']>=new_version
             and saved[RECEIPT]==receipt and
             all(undo['after'][n]==digest(saved[n]) for n in (COMP,HELP,PKG)),
             '提示回退与原配套记录不符')
        if digest(newer[RECEIPT])==added_under:
            new_id=json.loads(newer[RECEIPT])['id']
            intent=json.loads(read(tid_dir(root,new_id)/'intent.json',8192))
            if 'notice' in intent and intent['notice'] is None:return True
        elif restored_notice(root,newer[RECEIPT],zip_sha,added_under):
            return True
    return False

def proof(root,receipt,zip_sha):
    # This evidence only identifies our separate first-add operation. It never
    # substitutes for the install intent or the exact config/registry proof.
    base=check_path(root/'.wop-launcher/quick-backups')
    need(base.is_dir(),'缺少低清提示的首次安装备份')
    for folder in base.iterdir():
        if not re.fullmatch('[a-f0-9]{32}',folder.name):continue
        raw=read(folder/'receipt.json',8192)
        if not raw:continue
        doc=json.loads(raw)
        if doc.get('build')!=BUILD:continue
        files=doc['files']
        if files.get(NOTICE_PATH)!=[None,zip_sha]:continue
        if doc.get('pair')!=sha(receipt) and not restored_notice(root,receipt,zip_sha,doc.get('pair')):continue
        if all(files[n][0]==digest(read(folder/Path(n).name)) for n in (CONFIG,REG)):
            return
    need(False,'缺少匹配的低清提示安装记录')

def disabled_history(doc,cfg,saved):
    # The SDK seeds missingResources with prior rows via history.setdefault.
    # Enabling the new package supersedes a disabled predecessor's row. Replay
    # only that exact old row from the verified transaction for digest checks.
    if not saved or not saved[REG] or cfg['enabled'].get(OWNER) is not False:
        return doc
    rid=OWNER+'.script.policy'
    old=json.loads(saved[REG]).get('missingResources',{}).get(rid)
    if not old or OWNER in doc['loaded'] or rid in doc['resources']:
        return doc
    def row(v):
        return dict(id=rid,type='gameplay.script',data=dict(scripts=['scripts/policy_common.das']),
                    owner=OWNER,required=[],optional=[],version=v)
    if (doc['missingResources'].get(rid)!=row(VERSION) or
        not any(old==row(p['version']) and digest(saved[PKG])==p['package'] for p in PRIOR)):
        return doc
    return {**doc,'missingResources':{**doc['missingResources'],rid:old}}

def rollback_overlay(root,mgr,saved,cfg,sources,added,version):
    # Prepare the OLD package under its original filename, never write to Mod here.
    # First prove the backup with the old package. Then replay just the notice.
    prior=json.loads(saved[CONFIG]) if saved[CONFIG] else {'apiVersion':1,'enabled':{}}
    need(isinstance(prior.get('enabled'),dict),'旧模组配置异常')
    with tempfile.TemporaryDirectory(prefix='gc-check-') as scratch:
        old=dict(sources)
        old.pop(MOD,None)
        if saved[PKG] is not None:
            temp=Path(scratch)/MOD
            temp.write_bytes(saved[PKG])
            old[MOD]=temp
        if added:
            need(NOTICE not in prior['enabled'],'旧配置已有同名提示')
            old.pop(NOTICE_ZIP,None)
        baseline=disabled_history(native_view(mgr,root,old,prior),prior,saved)
        if added:baseline=previous_view(baseline,NOTICE)
        if saved[PKG] is None:baseline=previous_view(baseline,OWNER,version)
        if saved[REG] is None:
            need(not saved[PKG] and not baseline['loaded'],'原注册表缺失')
        elif baseline!=json.loads(saved[REG]):
            # Both 2.x versions consume the same independent switch file.
            # Reproduce the prior registration with the pinned 2.0.0 ZIP first.
            need(legacy_registry_version(saved) and
                 original_registry(mgr,root,old,prior,legacy_registry_version(saved),added,sha(encoded(json.loads(saved[REG])))),
                 '无法复核火控原始注册表')
        if cfg is None:
            return {**saved,REG:encoded(baseline)}
        updated={**prior,'enabled':{**prior['enabled'],NOTICE:cfg['enabled'][NOTICE]}}
        old[NOTICE_ZIP]=root/NOTICE_PATH
        result=disabled_history(native_view(mgr,root,old,updated),updated,saved)
        if saved[PKG] is None:result=previous_view(result,OWNER,version)
        need((NOTICE in result['loaded'])==cfg['enabled'][NOTICE] and
             set(result['loaded'])-{NOTICE}==set(baseline['loaded'])-{NOTICE},'回退会改变其他模组')
        return {**saved,CONFIG:encoded(updated),REG:encoded(result)}

def install_history(root,before,*,removed=False):
    # A receipt is portable across a verified bridge transition, never across
    # roots. Versions must strictly decrease through the backup chain.
    if removed:
        need(before[PKG] is None and before[RECEIPT],'主包状态异常')
        kind=classify(strict_object(before[RECEIPT])['installed'])
    else:kind=classify(hashes(before))
    need(before[RECEIPT] is not None and kind in PAIRED,'缺少配套安装记录')
    version=PAIRED[kind]
    record=json.loads(before[RECEIPT])
    need(record.get('buildId')==BUILD and record.get('version')==version and same_root(record.get('root'),root),'安装记录不匹配')
    original=record['installed']
    manifest=read(tid_dir(root,record['id'])/'intent.json',8192)
    intent=json.loads(manifest or b'{}')
    need(manifest==encoded(intent) and ('notice' not in intent or intent['notice'] is None or intent['notice']==notice_hash(root)),
         '火控安装证据或原提示包发生变化')
    stamp={'modeProof':record['modeProof']} if 'modeProof' in record else {}
    need({k:v for k,v in intent.items() if k!='notice'}==dict(**stamp,owner='groundcrew/wop.fc',root=record['root'],build=BUILD,
        version=version,id=record['id'],operation='install',before=record['before'],
        after={**original,RECEIPT:sha(before[RECEIPT])}),'火控原始事务记录不匹配')
    saved=load_backup(root,record['id'],record['before'],version)
    old=classify(record['before'])
    if old in PAIRED:
        need(PAIRED[old]<version and saved[RECEIPT] is not None,'升级前的配套回执缺失或版本倒置')
        install_history(root,saved)
    else:
        allowed={'clean','upgrade-1.3.0'}
        if version==VERSION:allowed.add('native-only')
        allowed.update('native-only-'+p['version'] for p in PRIOR if p['version']<=version)
        need(old in allowed and saved[RECEIPT] is None,'非法初始状态')
    # Check the physical receipt, intent and backups first. Only a complete
    # reviewed bridge may differ since that transaction. Never rewrite history.
    need(set(original)==set(PATHS if has_roster(version) else BASE_PATHS) and classify(original)==kind,'原始火控安装结果异常')
    prior,was_bridged=split_composer(saved[COMP])
    need(bridge_state(original[COMP])[1]==was_bridged,'历史桥接状态不一致')
    current,is_bridged=split_composer(before[COMP])
    need(sha(current)==logical_hash(original[COMP]),'当前合成器与安装回执不符')
    saved={**saved,COMP:apply_bridge(prior,is_bridged)}
    original={**original,COMP:sha(apply_bridge(current,is_bridged))}
    return version,saved,original

def original_registry(mgr,root,sources,cfg,version,absent,expected,saved=None):
    # SDK fingerprints include all settings. Recompute the complete document,
    # never ignore its fingerprint, unrelated mods, or any user configuration.
    def matches():
        doc=native_view(mgr,root,sources,cfg)
        if absent:doc=previous_view(doc,NOTICE)
        if sha(encoded(doc))==expected:return True
        return version==VERSION and sha(encoded(disabled_history(doc,cfg,saved)))==expected
    if matches():return True
    if version not in ('2.0.0','2.0.1','2.1.0','2.1.1','2.1.2',VERSION) or not cfg['enabled'].get(OWNER,True):return False
    import mod_settings
    load=mod_settings.load_values
    def snapshot(project,owner,schema):
        if owner!=OWNER or Path(project)!=root:return load(project,owner,schema)
        need(len(schema)==2 and {item['id']:item['type'] for item in schema}==
             {'fireControl':'toggle','command':'toggle'},'独立开关声明不匹配')
        return mod_settings.validate_values(schema,values)
    # The local helper runs in a private, single-use interpreter under the mod mutex.
    try:
        mod_settings.load_values=snapshot
        for fire in (True,False):
            for command in (True,False):
                values=dict(fireControl=fire,command=command)
                if matches():return True
    finally:
        mod_settings.load_values=load
    return False

def restore_switches(root,saved,version):
    # Never write Mod/settings. If the two preferences changed since upgrade,
    # preserve them and validate the older SDK registry with its own schema.
    if not legacy_registry_version(saved) or not saved[REG]:return saved
    entry=json.loads(saved[REG]).get('modSettings',{}).get(OWNER)
    if entry is None:return saved
    import mod_settings
    schema=mod_settings.validate_schema(entry['schema'])
    need(len(schema)==2 and {item['id']:item['type'] for item in schema}==
         {'fireControl':'toggle','command':'toggle'},'旧版独立开关声明不匹配')
    if mod_settings.load_values(root,OWNER,schema)==entry['values']:return saved
    import mod_manager as mgr
    return rollback_overlay(root,mgr,saved,None,mgr.sources_for(root),False,version)

class OtherSelection(ValueError):
    pass

class ConfigForm(ValueError):
    pass

def cfg_tokens(src):
    # Preserve strings (including escapes), key order, duplicate keys and all
    # other tokens. Only JSON whitespace outside strings is insignificant.
    json.loads(src.decode('utf8'))
    return re.sub(rb'"(?:[^"\\]|\\.)*"|[ \t\n\r]+',
                  lambda m: m[0] if m[0].startswith(b'"') else b'',src)

def independent_resource(mgr,owner,rid,item):
    if (item.get('owner')!=owner or item.get('id')!=rid or not rid.startswith(owner+'.') or
        item.get('required')!=[] or item.get('optional')!=[] or
        not mgr.loader.mod_graph.VERSION.fullmatch(item.get('version',''))):
        return False
    base={'owner','id','type','required','optional','version'}
    if item['type']=='vehicle':
        vehicle=item.get('nativeId','')
        return (set(item)<=base|{'nativeId','reviewed'} and item.get('reviewed',False) is False and
                bool(re.fullmatch('mod_[a-z0-9_]{1,44}',vehicle)) and mgr.loader.owns_vehicle(owner,vehicle) and
                rid==owner+'.vehicle.'+vehicle)
    if set(item)!=base|{'data'}:
        return False
    data=item['data']
    if item['type']=='archive.override':
        return (set(data)=={'archive','source','target'} and data['archive']=='lang' and
                re.fullmatch(r'lang/[a-zA-Z0-9_./-]+\.csv',data['target']) and
                re.fullmatch(r'[a-zA-Z0-9_./-]+\.csv',data['source']) and
                '..' not in data['source']+data['target'])
    return (item['type']=='gameplay.script' and set(data)=={'scripts'} and type(data['scripts'])==list and
            0<len(data['scripts'])<=32 and all(re.fullmatch(r'scripts/[a-zA-Z0-9_/-]+\.das',p) for p in data['scripts']))

def inert_report(root,raw,doc,mgr):
    # Native uninstall of an enabled ZIP keeps one last missing report row
    # until the next inventory. Validate the complete serialized difference.
    saved=json.loads(raw[REG])
    if encoded(saved)!=raw[REG]:
        return False
    old=saved['report']
    live=doc['report']
    if type(old)!=list or not len(live)<len(old)<=len(live)+32 or old[:len(live)]!=live:
        return False
    seen={r['id'] for r in live}|set(doc['loaded'])|{OWNER,NOTICE,'core'}
    stock=json.loads(read(root/'manifests/2.63/vehicles.json'))['packages']
    for row in old[len(live):]:
        name=row.get('id')
        if name in seen or not mgr.loader.mod_graph.valid(name):
            return False
        seen.add(name)
        ghost=dict(id=name,source=name,enabled=False,missing=True,name=name,
                   version=stock.get(name,{}).get('version',''),error='模组文件缺失',dependencies=[])
        if encoded(row)!=encoded(ghost):
            return False
        refs={k:v for k,v in doc['missingResources'].items() if v.get('owner')==name}
        if not refs:
            return False
        for rid,item in refs.items():
            if rid in doc['resources'] or doc.get('reverse',{}).get(rid):
                return False
            if independent_resource(mgr,name,rid,item):
                continue
            if name not in stock or item.get('nativeId') not in stock[name]['units']:
                return False
            native=item['nativeId']
            if rid!=name+'.vehicle.'+native or item!=dict(id=rid,type='vehicle',nativeId=native,owner=name,
                version=stock[name]['version'],required=[],optional=[],reviewed=True):
                return False
    return encoded({**saved,'report':live})==encoded(doc)


def independent_launch(root,raw,mgr,doc,rows):
    # 213 + 018. Never create a write plan. Keep the actual live document
    # intact and require both historical hashes on a separate projection.
    version,saved,installed=install_history(root,raw)
    if version!=VERSION or json.loads(read(root/(FIXSTORE+'installed.json')))['version']!='0.1.8':
        return None
    current=hashes(raw)
    if any(current[k]!=installed[k] for k in PATHS if k not in (CONFIG,REG)):
        return None
    cfg=mgr.loader.config(root)
    ghost_only=encoded(doc)!=raw[REG]
    if ghost_only and not inert_report(root,raw,doc,mgr):
        return None
    if cfg_tokens(encoded(cfg))!=cfg_tokens(raw[CONFIG]) or doc.get('conflicts'):
        return None
    switches=cfg['enabled']
    if type(switches.get(OWNER))!=bool or switches[OWNER]!=active(doc):
        return None
    prior=json.loads(saved[CONFIG]) if saved[CONFIG] else {'apiVersion':1,'enabled':{}}
    previous=prior['enabled']
    expected={**prior,'enabled':{**previous,OWNER:previous.get(OWNER,True)}}
    if sha(encoded(expected))!=installed[CONFIG] or encoded({**cfg,'enabled':expected['enabled']})!=encoded(expected):
        return None
    if not set(expected['enabled'])<=set(switches):
        return None
    changes={k for k,v in switches.items() if k!=OWNER and v!=previous.get(k)}
    if NOTICE in changes or len(changes)>32:
        return None
    sources=mgr.sources_for(root)
    original_sources=dict(sources)
    previous_registry=json.loads(saved[REG]) if saved[REG] else {}
    old_ids={r['id'] for r in previous_registry.get('report',[])}
    removed={}
    reviewed={}
    checked={}
    for name in changes:
        entries=[r for r in rows if r.get('id')==name]
        if len(entries)!=1 or type(switches[name])!=bool:
            return None
        entry=entries[0]
        key=entry.get('source')
        res=entry.get('_resources',{})
        manifest=entry.get('manifest',{})
        if not res and not switches[name] and manifest.get('vehicles') and not entry.get('error'):
            # A disabled legacy vehicles.json package exposes no resources in
            # discover(). Resolve declarations with a read-only SDK preview.
            probe={**cfg,'enabled':{**switches,name:True}}
            future,candidates,_=mgr.preview(root,sources=sources,settings=probe)
            verify_preview(mgr,future,candidates)
            enabled,=[r for r in candidates if r.get('id')==name]
            if (future.get('conflicts') or enabled.get('source')!=key or
                enabled.get('manifest')!=manifest or set(future['loaded'])!=set(doc['loaded'])|{name}):
                return None
            res=enabled.get('_resources',{})
            if not all(item.get('type')=='vehicle' for item in res.values()):
                return None
            entry={**enabled,'enabled':False}
        if (entry.get('missing') or entry.get('error') or entry.get('dependencies') or
            entry.get('_backendScripts') or manifest.get('patches') or manifest.get('apiVersion') not in (1,2) or
            not res or key not in sources or not key.lower().endswith('.zip') or
            entry.get('enabled')!=switches[name] or (name in doc['loaded'])!=switches[name] or
            any(name in r.get('dependencies',[]) for r in rows)):
            return None
        path=sources[key]
        if path.parent!=root/'Mod' or path.name!=key:
            return None
        assert_file(path)
        with path.open('rb') as f:checked[path]=hashlib.file_digest(f,'sha256').hexdigest()
        domain=doc['resources'] if switches[name] else doc['missingResources']
        owned={}
        for rid,item in res.items():
            if not independent_resource(mgr,name,rid,item):
                return None
            observed=domain.get(rid)
            if item['type']=='vehicle':
                if (rid not in entry.get('_legacyVehicles',{}) or
                    (switches[name] and doc['units'][item['nativeId']]['modId']!=name)):
                    return None
            elif observed!=item or manifest.get('apiVersion')!=2:
                return None
            if rid not in entry.get('_reviewed',[]):
                if item['type']=='vehicle' and observed not in (item,{**item,'reviewed':False}):
                    return None
                owned[rid]=observed
            elif (item['type']!='vehicle' or observed.get('reviewed') is not True or observed.get('owner')!=name or
                  observed.get('nativeId')!=item['nativeId'] or observed.get('id')!=rid or observed.get('type')!='vehicle'):
                return None
        if name not in previous and name not in old_ids:
            original_sources.pop(key)
            removed[name]=owned
            if entry.get('_reviewed'):
                reviewed[name]=json.loads(read(root/'manifests/2.63/vehicles.json'))['packages'][name]['version']
    original=native_view(mgr,root,original_sources,expected)
    # The native preview synthesizes history for temporarily omitted packages.
    for name,resources in removed.items():
        ghost=dict(id=name,source=name,enabled=False,missing=True,name=name,version=reviewed.get(name,''),error='模组文件缺失',dependencies=[])
        if [r for r in original['report'] if r['id']==name] not in ([],[ghost]):
            return None
        original['report']=[r for r in original['report'] if r!=ghost]
        for rid,item in resources.items():
            if original['missingResources'].get(rid)!=item:
                return None
            del original['missingResources'][rid]
    if sha(encoded(original))!=installed[REG]:
        # SDK preinstalled vehicle slots may move to the end of history.
        # Accept its own cold ordering only when every field agrees and the
        # complete historical SHA-256 can be reproduced.
        cold,checks,_=mgr.preview(root,sources=original_sources,settings=expected,isolated=True)
        verify_preview(mgr,cold,checks)
        if cold==original and sha(encoded(cold))==installed[REG]:
            original=cold
    reason='independent' if changes else 'configWhitespace'
    if sha(encoded(original))!=installed[REG]:
        # An uninstall may retain only non-active resource history. Do not
        # change the live registry or remove any resource known at install.
        known=set(previous_registry.get('resources',{}))|set(previous_registry.get('missingResources',{}))
        occupied=old_ids|set(switches)|{r['id'] for r in rows}|{OWNER,NOTICE,'core'}
        extra=[]
        for rid,item in original['missingResources'].items():
            owner=item.get('owner','')
            if (rid not in known and owner not in occupied and mgr.loader.mod_graph.valid(owner) and
                rid not in doc['resources'] and not doc.get('reverse',{}).get(rid) and
                independent_resource(mgr,owner,rid,item)):
                extra.append(rid)
        if not 0<len(extra)<=128:
            return None
        for rid in extra:del original['missingResources'][rid]
        if sha(encoded(original))!=installed[REG]:
            return None
        reason='inactiveHistory'
    elif ghost_only:
        reason='inactiveHistory'
    elif not changes and not (raw[CONFIG]!=encoded(cfg) and sha(encoded(cfg))==installed[CONFIG] and current[REG]==installed[REG]):
        return None
    for path,h in checked.items():
        fixed(root,'Mod/'+path.name,h)
    if (local_files(root)!=raw or sources!=mgr.sources_for(root) or
        encoded(native_view(mgr,root,sources,cfg))!=encoded(doc) or os.path.lexists(root/LOCK)):
        return None
    return reason


def load_install(root,before):
    version,saved,original=install_history(root,before)
    if not has_roster(version):
        need(digest(before[ROSTER])==PIN['roster']['before'],'旧版编队异常')
        original[ROSTER]=PIN['roster']['before']
        saved[ROSTER]=before[ROSTER]
    actual=hashes(before)
    actual.pop(RECEIPT)
    if original==actual:return restore_switches(root,saved,version)
    import mod_manager as mgr
    cfg=mgr.loader.config(root)
    now,rows,_=mgr.preview(root)
    verify_preview(mgr,now,rows)
    if encoded(cfg)!=before[CONFIG] or encoded(now)!=before[REG]:raise ConfigForm('安装后配置或注册表有额外改动')
    switches=cfg['enabled']
    need(type(switches.get(OWNER)) is bool,'火控开关异常')
    sources=mgr.sources_for(root)
    hits=[r for r in rows if r.get('id')==NOTICE]
    recognized=(type(switches.get(NOTICE)) is bool and len(hits)==1 and
        hits[0].get('source')==NOTICE_ZIP and not hits[0].get('error') and
        notice_hash(root) in NOTICE_PINS)
    # Try only exact historical states. No wildcard JSON fields or ignored hashes.
    for variant in (['same','flipped','absent'] if recognized else ['same']):
        for fc in (switches[OWNER],not switches[OWNER]):
            proposed={**switches,OWNER:fc}
            prior_sources=dict(sources)
            if variant=='flipped':proposed[NOTICE]=not switches[NOTICE]
            if variant=='absent':
                del proposed[NOTICE]
                prior_sources.pop(NOTICE_ZIP,None)
            proposal={**cfg,'enabled':proposed}
            if sha(encoded(proposal))!=original[CONFIG]:continue
            if original!={**actual,CONFIG:sha(encoded(proposal)),REG:original[REG]}:continue
            if not original_registry(mgr,root,prior_sources,proposal,version,variant=='absent',original[REG],saved):continue
            if variant=='same':return restore_switches(root,saved,version)
            if variant=='absent':proof(root,before[RECEIPT],notice_hash(root))
            return rollback_overlay(root,mgr,saved,cfg,sources,variant=='absent',version)
    raise OtherSelection('其他模组或设置已变化，已保留现状')
def cleanup_core(root,before):
    need(before[PKG] is None and before[RECEIPT], '仅支持原生管理器已卸载的 2.1.3')
    record=strict_object(before[RECEIPT])
    need(encoded(record)==before[RECEIPT] and set(record)-{'modeProof'}=={'root','version','buildId','id','installed','before'}
         and record['version']==VERSION and record['buildId']==BUILD and same_root(record['root'],root),
         '安装记录不匹配')
    need(classify(record['before'])=='clean' and record['before'][RECEIPT] is None and
         classify(record['installed'])=='paired','只支持从干净基线安装的 2.1.3')
    assert_file(tid_dir(root,record['id'])/'intent.json')
    version,saved,installed=install_history(root,before,removed=True)
    need(version==VERSION and installed==record['installed'] and
         all(digest(before[n])==installed[n] for n in (COMP,HELP,ROSTER)) and
         all(re.fullmatch('[a-f0-9]{64}',installed[n]) for n in (REG,CONFIG)), '核心或安装证据不一致')
    bridge=split_composer(before[COMP])[1]
    patch=read(root/(FIXSTORE+'installed.json'))
    need((bridge==16 and patch and strict_object(patch)['version']=='0.1.8') or
         (not bridge and patch is None),'仅支持原版或已验证的 0.1.8')
    need(hashes(saved)==record['before'] and saved[HELP] is None and saved[PKG] is None,'原始备份不完整')
    return saved

def cleanup_plan(root,before):
    import mod_manager as mgr
    saved=cleanup_core(root,before)
    need(not os.path.lexists(root/PKG),'主包仍在')
    cfg=strict_object(before[CONFIG])
    need(same_json(cfg,mgr.loader.config(root)) and cfg['apiVersion']==1 and
         type(cfg['enabled'])==dict and all(type(x)==bool for x in cfg['enabled'].values()) and
         set(cfg)<={'apiVersion','enabled','loadOrder','conflictResolutions','compatMode','presets'} and
         OWNER not in cfg['enabled'] and OWNER not in cfg.get('loadOrder',[]),'原生开关或加载顺序仍有 AI 登记')
    need(all(k.casefold()!=OWNER for k in cfg['enabled']) and
         all(k.casefold()!=OWNER for k in cfg.get('loadOrder',[])),'存在同名 AI 登记')
    current=strict_object(before[REG])
    rid=OWNER+'.script.policy'
    need(rid in current['missingResources'] and not active(current) and rid not in current['resources']
         and not current['reverse'].get(rid),'缺少原生卸载证据或仍存在引用')
    cleaned=previous_view(current,OWNER)
    sources=mgr.sources_for(root)
    need(all(n.casefold() not in (MOD,OWNER) for n in sources),'存在同名 AI 文件')
    doc,rows,_=mgr.preview(root)
    verify_preview(mgr,doc,rows)
    need(not any(r.get('id','').casefold()==OWNER or r.get('missing') for r in rows) and
         not doc['conflicts'] and not active(doc),'模组仍在、存在冲突或其他缺包')
    need(same_json(doc,cleaned) or same_json(doc,{**cleaned,'missingResources':current['missingResources']}),
         '原生清单与登记不一致，请先在原生管理器中核实')
    cold,checks,_=mgr.preview(root,sources=sources,settings=cfg,isolated=True)
    verify_preview(mgr,cold,checks)
    need(same_json({**cold,'missingResources':cleaned['missingResources']},cleaned) and
         not any(k.casefold()==rid or v.get('owner','').casefold()==OWNER for k,v in cleaned['missingResources'].items()),
         '独立加载结果不符或仍有 AI 资源')
    validate_options(root)
    proof=[digest(read(root/'Mod/settings/wop.fc.json')),sorted((n,mgr.digest(p)) for n,p in sources.items())]
    after={**before,COMP:saved[COMP],HELP:None,ROSTER:saved[ROSTER],REG:encoded(cleaned),RECEIPT:None}
    need(classify(hashes(after))=='clean','清理目标不匹配')
    return after,proof


# 082. A dedicated repair never changes package bytes, user options or patch files.
ENV_OPS=('diagnose','preview-repair','repair','preview-undo-repair','undo-repair')
ENV_PATHS=(PKG,CONFIG,REG,HELP,COMP,ROSTER,RECEIPT)
LAST=STORE+'/last-environment.json'
RID=OWNER+'.script.policy'
def guarded_bytes(p,limit=16<<20):
    b=read(p,limit)
    if b is not None:assert_file(p)
    return b

def reverse_213(data):
    need(sha(data)==PIN['roster']['after'],'配车版本不匹配')
    edits=json.loads(read(HERE/'roster.delta.json'))[ROSTER]['edits']
    old=(b'',b'',b'                opening = draw.choose(openings, lambda n: openings[n][1])')
    for (i,j,v),prev in zip(edits,old,strict=True):
        v=v.encode()
        need(j-i==len(prev) and data[i:i+len(v)]==v,'配车增量不匹配')
        data=data[:i]+prev+data[i+len(v):]
    need(sha(data)==PIN['roster']['before'],'配车原件不匹配')
    return data

def env_history(root,raw,stock,paired,issues,full,level):
    receipt=raw[RECEIPT]
    proof=[]
    if receipt is None:issues.append('receipt_absent')
    else:
        try:
            r=strict_object(receipt)
            need(receipt==encoded(r) and set(r)-{'modeProof'}=={'version','buildId','root','installed','before','id'} and
                 r['version']==VERSION and r['buildId']==BUILD and same_root(r['root'],root) and
                 set(r['installed'])==set(PATHS) and set(r['before'])==set(LIVE) and
                 classify(r['installed'])=='paired' and classify(r['before'])=='clean' and r['before'][RECEIPT] is None and
                 r['installed'][COMP]==sha(paired) and r['before'][COMP]==sha(stock) and
                 all(re.fullmatch('[0-9a-f]{64}',r['installed'][n]) for n in (REG,CONFIG)),'安装回执与配套不匹配')
            need(all(re.fullmatch('[0-9a-f]{64}',r['installed'][k]) for k in (CONFIG,REG)) and
                 all(r['before'][k] is None or re.fullmatch('[0-9a-f]{64}',r['before'][k]) for k in (CONFIG,REG)),'配置证据格式不符')
            folder=tid_dir(root,r['id'])
        except Exception:raise PairError('env_receipt','安装回执存在但与本次配套不匹配，已保留。')
        blob=guarded_bytes(folder/'intent.json',8192)
        if blob is None:issues.append('intent_absent')
        else:
            stamp={'modeProof':r['modeProof']} if 'modeProof' in r else {}
            try:
                intent=strict_object(blob)
                need(type(intent)==dict,'事务记录格式异常')
            except Exception:raise PairError('env_intent','安装事务记录格式异常')
            if not (encoded(intent)==blob and intent.get('notice') in (None,*NOTICE_PINS) and
                    {k:v for k,v in intent.items() if k!='notice'}==dict(**stamp,owner='groundcrew/wop.fc',
                    root=r['root'],build=BUILD,version=VERSION,id=r['id'],operation='install',
                    before=r['before'],after={**r['installed'],RECEIPT:sha(receipt)})):
                raise PairError('env_intent','原安装事务记录受损，未改动。')
        proof.append(digest(blob))
        for i,n in enumerate(LIVE):
            b=guarded_bytes(folder/str(i))
            proof.append(digest(b))
            if b is None and r['before'][n] is not None:
                if 'backup_absent' not in issues:issues.append('backup_absent')
            elif digest(b)!=r['before'][n]:raise PairError('env_backup','原安装备份摘要不符，未改动。')
    absent=set(issues)&{'receipt_absent','intent_absent','backup_absent'}
    if absent and not (full and level==16):
        why='主包仍在，请先在原生管理器确认并卸载陆战 AI，再重新诊断。' if raw[PKG] else '需要正式 0.1.8 和完整匹配的三项 AI 核心。'
        raise PairError('env_receipt' if not receipt else 'env_intent' if 'intent_absent' in absent else 'env_backup','安装证据缺失。'+why)
    return proof,bool(absent)

def env_native(root,raw,after,issues):
    import mod_manager as mgr
    gone=after[PKG] is None
    src=mgr.sources_for(root)
    if gone and raw[PKG] is not None:src.pop(MOD,None)
    if any(n.casefold() in (OWNER,MOD) and (gone or n!=MOD) for n in src):
        raise PairError('env_package','存在同名模组，请先在原生管理器核实。')
    cfg0,reg0=raw[CONFIG],raw[REG]
    try:
        cfg=strict_object(cfg0) if cfg0 and cfg0.strip() else {}
        blank=cfg=={}
        if blank:
            cfg={'apiVersion':1,'enabled':{}}
            if not gone:
                receipt=strict_object(raw[RECEIPT])
                need(digest(reg0)==receipt['installed'][REG],'无法还原原始开关')
                cfg['enabled'][OWNER]=active(strict_object(reg0))
                need(sha(encoded(cfg))==receipt['installed'][CONFIG],'无法确定配置')
                after[CONFIG]=encoded(cfg)
        need(type(cfg)==dict and same_json(cfg,mgr.loader._validate_config(json.loads(encoded(cfg)))) and
             not set(cfg)-{'apiVersion','enabled','loadOrder','compatMode','presets','conflictResolutions'},'配置格式异常')
        if OWNER in cfg['enabled'] or OWNER in cfg.get('loadOrder',[]):issues.append('ai_switch')
        if gone and 'ai_switch' in issues:
            cfg['enabled'].pop(OWNER,None)
            if 'loadOrder' in cfg:cfg['loadOrder']=[n for n in cfg['loadOrder'] if n!=OWNER]
            after[CONFIG]=encoded(cfg)
        elif blank and cfg0 is not None:after[CONFIG]=encoded(cfg)
        if not gone:need(type(cfg['enabled'].get(OWNER))==bool,'缺少原生开关')
        validate_options(root)
    except Exception:raise PairError('env_config','原生配置不完整或开关不明确，请在原生管理器核实。')
    reg=strict_object(reg0) if reg0 and reg0.strip() else {}
    need(type(reg)==dict,'注册表类型异常')
    if reg:
        need(reg.get('apiVersion')==1 and type(reg.get('loaded'))==list and type(reg.get('report'))==list
             and all(type(k)==str for k in reg['loaded']) and all(type(row)==dict and type(row.get('id'))==str for row in reg['report']),
             '注册表格式异常')
        if gone:
            for row in reg['report']:
                if row['id']==OWNER:
                    need((row.get('missing') is True and row.get('source')==OWNER and row.get('enabled') is False)
                         or (row.get('source')==MOD and row.get('version')==VERSION),'AI 登记身份不符')
    miss=reg.get('missingResources',{})
    if RID not in miss and RID not in reg.get('resources',{}):issues.append('policy_absent')
    if len(miss.keys()-{RID}):issues.append('other_history')
    if RID in miss:
        previous_view({**reg,'report':[]},OWNER)
        issues.append('ai_history')
    if any(v.get('owner')==OWNER and k!=RID for k,v in miss.items()):raise PairError('env_library','发现非预期 AI 历史登记。')
    if gone and RID in reg.get('resources',{}):
        previous_view({'report':[],'missingResources':{RID:reg['resources'][RID]}},OWNER)
    need(not os.path.lexists(root/'work/mod-runtime/assets'),'存在旧挂载资源')
    doc,rows,_=mgr.preview(root,sources=src,settings=cfg,isolated=True)
    verify_preview(mgr,doc,rows)
    if blank and any(r.get('id')!=OWNER for r in rows):
        raise PairError('env_config','缺少其他模组的原始开关，请先在原生管理器核实。')
    old_rows={r.get('id'):r for r in reg.get('report',[]) if not r.get('missing')}
    for row in rows:
        key=row.get('id')
        if key==OWNER or key in cfg['enabled']:continue
        if row.get('enabled') and old_rows.get(key,{}).get('enabled') is not True:
            raise PairError('env_config','无法确定其他模组开关，请先在原生管理器核实。')
    owners=[r for r in rows if str(r.get('id')).casefold()==OWNER]
    need(not doc['conflicts'] and not any(r.get('missing') for r in rows) and
         (not owners and not active(doc) if gone else len(owners)==1 and owners[0]['source']==MOD and
          owners[0]['version']==VERSION and active(doc)==cfg['enabled'][OWNER]),'原生模组冲突、缺失或仍有 AI')
    # Carry only inert history. Live declarations are always regenerated by the SDK.
    for rid,item in (miss|reg.get('resources',{})).items():
        if rid==RID or rid in doc['resources'] or rid in doc['missingResources'] or item.get('owner')=='core':continue
        need(item.get('id')==rid and item.get('owner')!=OWNER and not doc['reverse'].get(rid),'历史资源不匹配')
        doc['missingResources'][rid]=item
    if not gone and not blank and reg and not same_json(doc,reg):
        raise PairError('env_library','主包仍在但原生登记有其他差异，请先在原生管理器核实。')
    if not same_json(doc,reg):
        issues.append('registry_stale')
        need(not set(reg)-set(doc)-{'modSettings','scripts','hybridDrive','aiDoctrine','gameplay','scriptFiles','scriptOwners','activation','ecsScripts','archiveOverrides','assets'},'注册表存在未知字段')
        after[REG]=encoded(doc)
        need(len(after[REG])<=4<<20,'注册表过大')
    return sorted((k,mgr.digest(v)) for k,v in src.items())

def env_plan(root,raw,issues):
    level=split_composer(raw[COMP])[1]
    patch=read(root/(FIXSTORE+'installed.json'))
    need((level==16 and patch and strict_object(patch)['version']=='0.1.8') or (not level and not patch),'需要正式 0.1.8 或原版')
    for n,label in ((PKG,'package'),(CONFIG,'config'),(REG,'registry')):
        if raw[n] is None:issues.append(label+'_absent')
        elif n!=PKG and raw[n].strip() in (b'',b'{}'):issues.append(label+'_empty')
    if not (root/'Mod').exists():issues.append('mod_absent')
    if raw[PKG] is not None and digest(raw[PKG])!=PIN['artifacts'][MOD]:
        raise PairError('env_package','主包不是受支持的 2.1.3，请核对配套版本。')
    plain,_=split_composer(raw[COMP])
    stock=apply_bridge(stock_composer(plain,'paired'),level) if sha(plain)!=STOCK else raw[COMP]
    paired=apply_bridge(composer(split_composer(stock)[0]),level)
    if raw[COMP]==stock:issues.append('composer_stock')
    if raw[HELP] is None:issues.append('helper_absent')
    if digest(raw[ROSTER])==PIN['roster']['before']:issues.append('roster_stock')
    if raw[RECEIPT] is None and raw[PKG] is None and {'composer_stock','helper_absent','roster_stock'}<=set(issues):
        return 'env_clean',raw,[]
    full=raw[COMP]==paired and digest(raw[HELP])==PIN['helper'] and digest(raw[ROSTER])==PIN['roster']['after']
    if not (raw[COMP] in (stock,paired) and digest(raw[HELP]) in (None,PIN['helper']) and
            digest(raw[ROSTER]) in (PIN['roster']['before'],PIN['roster']['after']) and (full or raw[PKG] is None)):
        raise PairError('env_core','核心文件未知或不完整，未改动。')
    proof,baseline=env_history(root,raw,stock,paired,issues,full,level)
    after=dict(raw)
    if raw[PKG] is None or baseline:
        after[PKG]=None
        roster=raw[ROSTER]
        if 'roster_stock' not in issues:
            roster=reverse_213(roster)
            need(roster_bytes(roster)==raw[ROSTER],'配车还原不匹配')
        after.update({COMP:stock,HELP:None,ROSTER:roster,RECEIPT:None})
        need(classify(hashes(after))=='clean','无法恢复原版')
    try:proof.append(env_native(root,raw,after,issues))
    except PairError:raise
    except Exception:raise PairError('env_library','原生清单、历史资源或模组状态不一致。')
    return ('env_intact' if after==raw else 'env_quarantine' if baseline and raw[PKG] else 'env_registry' if raw[PKG] else 'env_baseline' if baseline else 'env_orphan'),after,proof


ENV_TEXT={'env_clean':'未发现陆战 AI 配套残留。','env_intact':'AI 登记完整，无需写入。',
 'env_orphan':'撤回已卸载 AI 的配套核心并同步原生登记，保留其他模组和设置。',
 'env_baseline':'安装证据缺失。按已验证的 0.1.8 基线恢复 AI 配套，保留其他模组和设置。',
 'env_quarantine':'安装证据缺失。备份并移出已核实的 2.1.3 主包，恢复 0.1.8 核心并同步登记。可重新安装 AI。',
 'env_registry':'主包和核心完整，按当前原生配置重新生成登记。',
 'env_undo':'恢复上次环境修复前的文件，可能再次无法启动。'}

def env_stamp(root,raw,after,proof):
    return sha(encoded([str(root),BUILD,VERSION,mode_proof(),protected(root),hashes(raw),hashes(after),proof]))

def env_load(root,marker,undo=False):
    rec=strict_object(marker)
    need(marker==encoded(rec) and rec['owner']=='groundcrew/wop.fc' and rec['version']==VERSION and
         rec['build']==BUILD and rec['root']==str(root) and rec['operation'] in ('repair','undo-repair') and
         (not undo or rec['operation']=='repair'),'无可用修复记录')
    folder=tid_dir(root,rec['id'])
    need(guarded_bytes(folder/'intent.json',8192)==marker,'修复记录不一致')
    raw={n:guarded_bytes(folder/str(i)) for i,n in enumerate(LIVE)}
    need(hashes(raw)==rec['before'],'修复备份损坏')
    reason,after,proof=env_plan(root,raw,[])
    for i,n in enumerate(LIVE):
        if after[n]!=raw[n] and after[n] is not None:
            need(guarded_bytes(folder/('post-'+str(i)))==after[n],'修复结果备份已变化')
    need(raw!=after and hashes(after)==rec['after'] and rec['stamp']==env_stamp(root,raw,after,proof),'修复后环境已变化')
    return raw,after,rec

def env_restore(root,marker):
    raw,after,rec=env_load(root,marker)
    if rec['operation']=='undo-repair':raw,after=after,raw
    now=local_files(root)
    need(all(now[n] in (raw[n],after[n]) for n in LIVE),'检测到其他更改，保留现场')
    for n in reversed(ENV_PATHS):
        if now[n]!=raw[n]:
            need(guarded_bytes(root/n)==now[n],'恢复期间发生变化')
            atomic(root/n,raw[n])
    need(local_files(root)==raw,'恢复校验失败')
    protected(root)
    release(root,marker)
    return 'restored-before-'+rec['operation']

def env_write(root,op,raw,after,stamp,last,fault):
    original,target=(raw,after) if op=='repair' else (after,raw)
    tid=uuid.uuid4().hex
    folder=tid_dir(root,tid)
    folder.mkdir(parents=True)
    marker=encoded(dict(owner='groundcrew/wop.fc',root=str(root),build=BUILD,version=VERSION,id=tid,
                        operation=op,before=hashes(raw),after=hashes(after),stamp=stamp))
    for i,n in enumerate(LIVE):
        if raw[n] is not None:atomic(folder/str(i),raw[n])
        if after[n]!=raw[n] and after[n] is not None:
            atomic(folder/('post-'+str(i)),after[n])
            need(guarded_bytes(folder/('post-'+str(i)))==after[n],'目标备份异常')
    atomic(folder/'intent.json',marker)
    idle(root)
    need(guarded_bytes(root/LAST,8192)==last and local_files(root)==original,'环境已变化')
    atomic(folder/'pending.lock',marker)
    os.rename(folder/'pending.lock',root/LOCK)
    try:
        idle(root)
        verify_mode(root)
        env_load(root,marker)
        need(local_files(root)==original,'环境已变化')
        for n in ENV_PATHS:
            if original[n]==target[n]:continue
            need(guarded_bytes(root/n)==original[n],'提交期间文件发生变化')
            atomic(root/n,target[n])
            if fault:fault(n)
        protected(root)
        if op=='repair':
            import mod_manager as mgr
            check_current(root,mgr,target)
        env_load(root,marker)
        idle(root)
        need(local_files(root)==target and guarded_bytes(root/LAST,8192)==last and guarded_bytes(root/LOCK,8192)==marker,'提交状态变化')
        os.replace(root/LOCK,root/LAST)
    except BaseException:
        env_restore(root,marker)
        raise
    return STORE+'/'+tid

def env_dispatch(root,op,token=None,fault=None):
    issues=[]
    out=dict(ok=True,id=OWNER,state=op,version=VERSION,buildId=BUILD,issues=issues,changed=[],canRepair=False,canUndo=False)
    category='env_host'
    try:
        root=check_path(Path(root).absolute())
        need(root==root.resolve(),'路径异常')
        category='env_lock'
        idle(root)
        need(not os.path.lexists(root/LOCK),'存在未完成事务，请先恢复。')
        category='env_host'
        host(root)
        import mod_transaction
        with mod_transaction.locked(root):
            idle(root)
            need(not os.path.lexists(root/LOCK),'存在未完成事务')
            category='env_core'
            current=local_files(root)
            category='env_evidence'
            last=guarded_bytes(root/LAST,8192)
            undo=None
            if last:
                try:
                    u=env_load(root,last,True)
                    if current==u[1]:undo=u
                except Exception:pass
            out['canUndo']=undo is not None
            if op.endswith('undo-repair'):
                category='env_stale'
                need(undo is not None,'没有可撤回的修复，或修复后文件已变化。')
                raw,after,rec=undo
                reason,stamp='env_undo',rec['stamp']
            else:
                raw=current
                category='env_core'
                reason,after,proof=env_plan(root,raw,issues)
                stamp=env_stamp(root,raw,after,proof)
                out['canRepair']=after!=raw
            out.update(reasonCode=reason,code=reason,message=ENV_TEXT[reason],changed=[n for n in ENV_PATHS if raw[n]!=after[n]])
            if op=='diagnose':return out
            category='env_stale'
            need(raw!=after,'没有需要执行的修复。')
            action=op.removeprefix('preview-')
            key=sha(encoded([action,stamp,digest(last)]))
            if action!=op:return dict(out,token=key)
            need(token==key,'预览已过期，请重新检查。')
            backup=env_write(root,action,raw,after,stamp,last,fault)
            return dict(out,result='applied',backup=backup)
    except Exception as e:
        if isinstance(e,PairError):category=e.code if e.code.startswith('env_') else 'env_library'
        msg='无法安全读取或校验配套文件，请保留现场。'
        if '合成器' in str(e):category='env_core'
        msg={'env_receipt':'配套回执缺失或不匹配。','env_backup':'原安装备份不匹配。','env_intent':'安装事务记录不匹配。',
             'env_library':'原生清单或资源异常，请在原生管理器核对。','env_config':'无法确认原有设置，请先在原生管理器检查开关。',
             'env_core':'核心文件未知或不完整。','env_lock':'存在占用或未完成事务。','env_stale':'预览或备份已变化，请重新检查。',
             'env_package':'主包版本或路径不符。'}.get(category,msg)
        return dict(out,ok=op=='diagnose',canRepair=False,reasonCode=category,code=category,errorCode=category,message=msg[:220],error=msg[:220])

def release(root,marker):
    path=root/LOCK
    need(read(path)==marker,'锁已变化，保留现场')
    path.unlink()
def recover(root):
    idle(root)
    marker=read(root/LOCK,8192)
    if marker is None:return 'nothing-to-recover'
    rec=json.loads(marker)
    if rec.get("operation") in ("repair","undo-repair"):
        assert_file(root/LOCK)
        return env_restore(root,marker)
    need(rec.get('owner')=='groundcrew/wop.fc' and same_root(rec.get('root'),root)
         and rec.get('build')==BUILD and rec.get('version') in PAIRED.values()
         and rec.get('operation') in ('install','rollback','cleanup'),'非本工具的更新锁')
    folder=tid_dir(root,rec['id'])
    need(read(folder/'intent.json')==marker,'恢复记录不匹配')
    need('notice' not in rec or rec['notice']==notice_hash(root),'提示模组已变化，保留恢复现场')
    need({k:rec[k] for k in ['modeProof'] if k in rec}==mode_proof(),'中断时的界面组件不匹配')
    verify_mode(root)
    cleanup=rec['operation']=='cleanup'
    old=load_backup(root,rec['id'],rec['before'],rec['version'],cleanup)
    if cleanup:
        assert_file(root/LOCK)
        assert_file(folder/'intent.json')
        need(encoded(strict_object(marker))==marker,'恢复记录格式异常')
        need(rec['version']==VERSION and hashes(cleanup_plan(root,old)[0])==rec['after'],'清理事务证据变化')
    if not has_roster(rec['version']):
        need(digest(read(root/ROSTER))==PIN['roster']['before'],'旧事务编队版本冲突')
        old[ROSTER]=read(root/ROSTER)
        for side in ['before','after']:
            need(set(rec[side])==set(OLD_LIVE),'旧事务成员异常')
            rec[side][ROSTER]=PIN['roster']['before']
    need(set(rec['after'])==set(LIVE),'无效事务文件')
    classify(rec['after'])
    need(bridge_state(rec['before'][COMP])[1]==bridge_state(rec['after'][COMP])[1],'事务桥接状态不一致')
    now=local_files(root)
    need(split_composer(now[COMP])[1]==split_composer(old[COMP])[1],'恢复时桥接状态变化')
    for n in LIVE:
        need(digest(now[n]) in (rec['before'][n],rec['after'][n]),'事务中检测到第三方更改 '+n)
    for n in reversed(LIVE):
        if now[n]!=old[n]:
            need(read(root/n)==now[n],'恢复期间文件变化 '+n)
            atomic(root/n,old[n])
    need(local_files(root)==old,'恢复校验失败')
    release(root,marker)
    return 'restored-before-'+rec['operation']
def transaction(root,op,before,after,fault=None,notice=None,proof=None):
    # On Windows an atomic rename publishes a complete flushed marker and
    # fails if another process has already acquired the destination lock.
    # The same marker blocks OpenWT launch and native mod actions after a power loss.
    idle(root)
    need(notice_hash(root)==notice,'提示模组已变化，请重新预检')
    need(split_composer(before[COMP])[1]==split_composer(after[COMP])[1],'火控操作不能改变桥接状态')
    tid=uuid.uuid4().hex
    folder=tid_dir(root,tid)
    if op=='install':
        record=dict(**mode_proof(),id=tid,version=VERSION,buildId=BUILD,root=str(root),before=hashes(before),
                    installed=hashes({n:after[n] for n in PATHS}))
        after[RECEIPT]=encoded(record)
    backup(root,before,tid,op=="cleanup")
    marker=encoded(dict(**mode_proof(),owner='groundcrew/wop.fc',root=str(root),build=BUILD,version=VERSION,id=tid,
                        operation=op,before=hashes(before),after=hashes(after),notice=notice))
    atomic(folder/'intent.json',marker)
    need(local_files(root)==before,'备份时文件变化')
    idle(root)
    need(os.name=='nt','事务锁需要 Windows')
    staged=folder/'pending.lock'
    atomic(staged,marker)
    os.rename(staged,root/LOCK)
    try:
        idle(root)
        verify_mode(root)
        need(local_files(root)==before,'上锁后文件变化')
        protected(root)
        if op=='cleanup':need(cleanup_plan(root,before)==(after,proof),'模组状态变化')
        for n in LIVE:
            if after[n]==before[n]:continue
            need(read(root/n)==before[n],'写入时文件变化 '+n)
            atomic(root/n,after[n])
            if fault:fault(n)
        verify_mode(root)
        need(local_files(root)==after,'提交校验失败')
        protected(root)
        if op=='install':
            # Regenerate the native registry from the on-disk package, not the download path.
            import mod_manager as mgr
            observed,_,_=mgr.preview(root)
            need(observed==json.loads(after[REG]),'原生注册表回读失败')
            load_install(root,after)
        else:
            import mod_manager as mgr
            if after[REG] is not None:check_current(root,mgr,after)
        if op=='cleanup':
            need(cleanup_plan(root,before)==(after,proof),'清理期间其他模组或设置发生变化')
        need(notice_hash(root)==notice,'提示模组在提交期间发生变化')
        release(root,marker)
    except BaseException:
        recover(root)
        raise
    return tid
def action(root,folder,op,token=None,fault=None):
    root=check_path(Path(root).absolute())
    folder=check_path(Path(folder).absolute())
    need(root==root.resolve(),'请使用真实路径')
    sys.path.insert(0,str(root/'tools'))
    host(root)
    import mod_transaction
    with mod_transaction.locked(root):
        idle(root)
        if op=='recover':
            return dict(result=recover(root))
        need(not os.path.lexists(root/LOCK),'更新进行中或配套事务待恢复')
        notice=notice_hash(root)
        proof=[]
        if op in ('preview-cleanup','cleanup'):
            before=local_files(root)
            after,proof=cleanup_plan(root,before)
            kind,opName,enabled='clean','cleanup',False
        elif op in ('preview-rollback','rollback'):
            before=local_files(root)
            after=load_install(root,before)
            import mod_manager as mgr
            check_current(root,mgr,before)
            kind=classify(hashes(after))
            opName='rollback'
            enabled=None if not after[PKG] else (OWNER in json.loads(after[REG] or b'{}').get('loaded',[]))
        else:
            need(op in ('preflight','install'),'无效操作')
            before,after,kind,enabled=plan(root,folder)
            opName='install'
        need(notice_hash(root)==notice,'提示包已变化')
        plan_id=sha(encoded([opName,str(root),PIN,hashes(before),hashes(after),notice,mode_proof(),protected(root)]+proof))
        report=dict(operation=opName,buildId=BUILD,version=VERSION,baseline=kind,
                    installed=bool(after[PKG]),paired=opName=='install' or kind in PAIRED,
                    canRollback=opName=='install' or kind in PAIRED,
                    enabled=enabled,changed=[n for n in PATHS if before[n]!=after[n]],token=plan_id)
        if op.startswith('pre'):return report
        need(token==plan_id,'预检过期，请重新预检')
        if before==after:return dict(report,result='unchanged')
        host(root)
        report['backup']=STORE+'/'+transaction(root,opName,before,after,fault,notice,proof)
        report['result']='applied'
        return report
class PairError(ValueError):
    def __init__(self,code,message):
        self.code=code
        super().__init__(message)

def fields():
    return dict(ok=True,id=OWNER,version='',enabled=False,active=None,paired=False,
                canRollback=False,message='',installed=False,nativeActive=None,
                registered=None,composition='unknown',mounted=None,networkUsed=False,
                targetVersion=VERSION,buildId='',state='unknown',code='ok')

def finish(out,state,message,*,error=False,**extra):
    out.update(extra)
    out.update(ok=not error,state=state,code=state,message=message)
    out['launchAllowed']=bool(not error and state in ('pending','ready','disabled') and out.get('paired') and
        (out.get('canRollback') or out.get('selectionVerified')))
    if error:out.update(error=message,errorCode=state)
    return out

def load_local(root,out):
    raw=local_files(root)
    sig=hashes(raw)
    body,_=split_composer(raw[COMP])
    sig[COMP]=sha(body)
    out['installed']=raw[PKG] is not None
    if out['installed']:
        try:
            with zipfile.ZipFile(io.BytesIO(raw[PKG])) as z:
                info=z.getinfo('mod.json')
                need(info.file_size<=1048576,'模组元数据超限')
                meta=json.loads(z.read(info))
                if meta.get('id')==OWNER and isinstance(meta.get('version'),str):
                    out['version']=meta['version'][:64]
        except (ValueError,TypeError,AttributeError,KeyError,OSError,RuntimeError,zipfile.BadZipFile):
            pass
    out['paired']=(sig[COMP],sig[HELP],sig[PKG]) in (
        (PIN['composer'],PIN['helper'],PIN['artifacts'][MOD]),
        *((p['composer'],p['helper'],p['package']) for p in PRIOR))
    cfg=json.loads(raw[CONFIG] or b'{}')
    switches=cfg.get('enabled',{}) if isinstance(cfg,dict) else cfg
    if out['installed']:
        out['enabled']=(OWNER in switches if isinstance(switches,list) else switches.get(OWNER,True) is True)
    if raw[REG] is not None:
        reg=json.loads(raw[REG])
        if isinstance(reg,dict) and isinstance(reg.get('loaded'),list):
            out['registered']=active(reg)
    return raw,sig

def mount_status(root,out,raw):
    # The host swaps archives during a session. Never treat them as stock, call
    # recover(), or claim a running game on the evidence of a directory alone.
    d=check_path(root/'work/mod-mount-live')
    if not d.is_dir() or not (root/'work/offline263-active.request').is_file():
        return finish(out,'session_busy','会话正在切换或挂载记录待恢复，未检查实时加载。')
    expected={}
    for name,prefix in [(GAME,'game-'),(GUI,'gui-')]:
        ref=read(d/(prefix+'expected.txt'),128)
        if not ref:return finish(out,'session_busy','会话记录不完整，未核实火控挂载。')
        digest0=read(d/(prefix+'baseline.sha256'),128)
        if digest0!=PIN['stock'][name].encode() or not re.fullmatch(b'[0-9a-f]{64}',ref):
            return finish(out,'mount_unknown','基线或挂载标记不匹配。')
        with check_path(root/name).open('rb') as f:
            if hashlib.file_digest(f,'sha256').hexdigest()!=ref.decode():
                return finish(out,'mount_unknown','挂载尚未完成或资源已变化。')
        expected[Path(name).name]=ref.decode()
    # Require a matching native cache meta and registry for proof of active projection.
    cache=check_path(root/'work/mod-cache')
    if cache.is_dir() and out['paired'] and out['registered']:
        for p in cache.iterdir():
            if not re.fullmatch('[0-9a-f]{64}',p.name):continue
            try:meta=json.loads(read(p/'meta.json') or b'{}')
            except (ValueError,TypeError):continue
            if not isinstance(meta,dict):continue
            stamp=meta.pop('metaSHA256',None)
            canon=lambda o:json.dumps(o,sort_keys=True,ensure_ascii=False,separators=(',',':')).encode()
            inputs=meta.get('inputs',{})
            if (isinstance(inputs,dict) and sha(canon(meta))==stamp and sha(canon(inputs))==p.name==meta.get('combo_sha256')
                and inputs.get('files',{}).get(CONFIG)==digest(raw[CONFIG])
                and inputs.get('registry')==digest(raw[REG]) and OWNER in meta.get('normalPackages',[])
                and all(meta.get('outputs',{}).get(n)==d for n,d in expected.items())
                and (root/'work/offline263-active.request').is_file() and local_files(root)==raw):
                return finish(out,'mounted','当前会话的火控挂载与注册表及缓存一致。',active=True,mounted=True,composition='ready')
    return finish(out,'mount_unknown','无法确定当前挂载属于哪套火控。')

def error_code(e):
    if isinstance(e,PairError):return e.code
    msg=str(e)
    for code,keys in [
        ('unsafe_path',('重解析','普通文件','真实路径','路径不是目录')),
        ('token_stale',('预检过期','预览已过期')),
        ('build_mismatch',('构建不匹配','客户端版本','工具版本')),
        ('busy',('会话','事务待恢复','更新进行中','更新锁','正在提交')),
        ('package_invalid',('两份','索引输入','包缺失','原生声明','适配信息','包结构','桥接模板','适配代码')),
        ('upstream_changed',('上游文件','归档完整性','受信上游','合成器结果')),
        ('unsupported_install',('未知合成器','同名目录','重复或无效')),
        ('rollback_blocked',('第三方更改','恢复期间','备份损坏','备份回读','改动','原组合','记录','回执','配套安装','初始状态')),
        ('conflict',('冲突','暂停','受影响','加载状态','停用其他包')),
        ('runtime_required',('目标目录 runtime','Windows'))]:
        if any(k in msg for k in keys):return code
    if isinstance(e,FileNotFoundError):return 'offline'
    if isinstance(e,(ValueError,TypeError,KeyError,zipfile.BadZipFile)):return 'invalid_data'
    return 'io_error' if isinstance(e,OSError) else 'internal_error'

# Launch-only proof. No replay of uninstalled packages and no write plan.
def strict_object(data):
    def unique(items):
        obj=dict(items)
        need(len(obj)==len(items),'配置或注册表包含重复键')
        return obj
    def invalid(value):
        raise ValueError('配置或注册表数字无效')
    return json.loads(data.decode('utf-8-sig'),object_pairs_hook=unique,parse_constant=invalid)

def same_json(a,b):
    return json.dumps(a,sort_keys=True,allow_nan=False)==json.dumps(b,sort_keys=True,allow_nan=False)

def validate_options(root):
    p=root/'Mod/settings/wop.fc.json'
    if not os.path.lexists(p):return {}
    assert_file(p)
    values=strict_object(read(p,1<<20))
    need(type(values)==dict and not set(values)-{'fireControl','command'} and
         all(type(x)==bool for x in values.values()),'AI 配置项异常')
    return values

def reason_for(result):
    if result.get('launchAllowed') or result.get('state')=='not_installed':return 'ok'
    state=result.get('state')
    msg=result.get('rollbackReason') or result.get('message','')
    if state in ('busy','session_busy','recovery_required'):return 'busy'
    if state in ('conflict','inactive'):return 'conflict'
    if state in ('registry_pending','missing_receipt'):return 'registry' if state=='registry_pending' else 'receipt'
    if state in ('cache_invalid','mount_unknown'):return 'cache'
    for code,keys in [
          ('access',('Permission denied','WinError 5]','WinError 32]','拒绝访问','被占用')),
          ('patch',('综合补丁','补丁目标','groundcrew.fixes.','补丁回执','补丁备份')),
          ('backup',('备份','历史备份')),
          ('receipt',('回执','安装记录','安装证据','事务记录','安装结果','历史桥接','初始状态')),
          ('selection',('其他模组或设置',)),
          ('config',('配置','设置','config.json')),
          ('registry',('注册表','registry.json','原生清单')),
          ('identity',('配套','适配器','编队','合成器','本地包','主包','策略'))]:
        if any(x in msg for x in keys):return code
    if state in ('upstream_changed','build_mismatch','runtime_required','offline'):return 'build'
    if state in ('unsupported_install','adapter_conflict','missing_adapter','unknown_package','missing_mod'):return 'identity'
    return 'unknown'

def current_only(root,raw,mgr,doc,rows):
    # Host/build/patch verification and registry sync precede this check.
    # Only the pinned AI, optionally with the known notice package, may run.
    loaded=set(doc['loaded'])
    if loaded-{OWNER,NOTICE} or doc.get('conflicts'):return None
    version,saved,installed=install_history(root,raw)
    if version!=VERSION or json.loads(read(root/(FIXSTORE+'installed.json')))['version']!='0.1.8':
        return None
    if not all(digest(raw[k])==installed[k] for k in PATHS if k not in (CONFIG,REG)):
        return None
    if not all(re.fullmatch('[0-9a-f]{64}',installed[k]) for k in (CONFIG,REG)):
        return None
    prior=strict_object(saved[CONFIG]) if saved[CONFIG] else {'apiVersion':1,'enabled':{}}
    old=prior['enabled']
    original={**prior,'enabled':{**old,OWNER:old.get(OWNER,True)}}
    if sha(encoded(original))!=installed[CONFIG]:return None
    cfg=mgr.loader.config(root)
    if (not same_json(cfg,strict_object(raw[CONFIG])) or
        not same_json({**cfg,'enabled':original['enabled']},original) or
        set(cfg)-{'apiVersion','enabled','loadOrder','conflictResolutions','compatMode','presets'}):
        return None
    switches=cfg['enabled']
    if switches.get(OWNER) is not active(doc):return None
    if any(type(v)!=bool or v!=(k in loaded) for k,v in switches.items()):return None
    if not same_json(strict_object(raw[REG]),doc) and not inert_report(root,raw,doc,mgr):
        return None
    options=validate_options(root)
    if OWNER in loaded:
        expected={'fireControl':True,'command':True,**options}
        if not same_json(doc['modSettings'][OWNER]['values'],expected):return None
    sources=mgr.sources_for(root)
    seen=set()
    for entry in rows:
        name=entry['id']
        if name in seen or entry.get('enabled')!=(name in loaded):return None
        seen.add(name)
        if entry.get('missing'):
            if name in (OWNER,NOTICE) or switches.get(name) is not False:return None
            continue
        if entry.get('error'):return None
        key=entry['source']
        if key not in sources:return None
        path=sources[key]
        if path.parent!=root/'Mod' or path.name!=key:return None
        assert_file(path)
        if name==OWNER:
            if key!=MOD or entry.get('version')!=VERSION:return None
        elif name==NOTICE:
            if key!=NOTICE_ZIP or notice_hash(root) not in NOTICE_PINS:return None
        elif entry.get('_backendScripts') or entry.get('enabled'):return None
    if OWNER not in seen or not set(switches)<=seen:return None
    # A second, cold native preview cannot inherit stale registration data.
    # Only inactive resource history may differ. Every loaded field, digest,
    # script owner, conflict, catalog entry and activation must still agree.
    cold,checks,_=mgr.preview(root,sources=sources,settings=cfg,isolated=True)
    verify_preview(mgr,cold,checks)
    if cold.get('conflicts') or not same_json({**doc,'missingResources':{}},{**cold,'missingResources':{}}):
        return None
    missing=doc['missingResources']
    historical=strict_object(saved[REG]) if saved[REG] else {}
    known={**historical.get('resources',{}),**historical.get('missingResources',{})}
    for rid,item in cold['missingResources'].items():
        if rid not in missing:return None
    for rid,item in missing.items():
        if same_json(cold['missingResources'].get(rid),item):continue
        owner=item.get('owner')
        if (owner in (OWNER,NOTICE,'core') or owner in loaded or not mgr.loader.mod_graph.valid(owner)
            or rid in doc['resources'] or doc.get('reverse',{}).get(rid)):return None
        if not (same_json(known.get(rid),item) or independent_resource(mgr,owner,rid,item)):return None
    if (local_files(root)!=raw or validate_options(root)!=options or sources!=mgr.sources_for(root)
        or encoded(native_view(mgr,root,sources,cfg))!=encoded(doc) or os.path.lexists(root/LOCK)):
        return None
    protected(root)
    return 'nativeCurrent'


def inspect_status(root):
    out=fields()
    try:
        root=check_path(Path(root).absolute())
        if not root.is_dir() or not (root/'manifests/client.json').is_file():
            return finish(out,'offline','本地 OpenWT 安装不可用，无法确认加载状态。',error=True,installed=None,enabled=None)
        need(root==root.resolve(),'请使用真实路径')
        out['buildId']=json.loads(read(root/'manifests/client.json')).get('buildId','')
        if out['buildId']!=BUILD:return finish(out,'build_mismatch','不支持此 OpenWT 构建。',error=True)
        if os.path.lexists(root/LOCK):
            try:
                marker=json.loads(read(root/LOCK,8192))
                owned=isinstance(marker,dict) and marker.get('owner')=='groundcrew/wop.fc' and same_root(marker.get('root'),root)
            except (ValueError,TypeError,OSError):owned=False
            return finish(out,'recovery_required' if owned else 'busy',
                          '火控事务进行中或待恢复，请确认操作结束后再恢复。' if owned else '更新锁存在，状态暂不可用。',installed=None,enabled=None)
        if any(os.path.lexists(root/k) for k in BLOCKERS if k not in ('work/mod-mount-live','work/offline263-active.request')):
            return finish(out,'busy','存在其他未完成事务，查询未执行恢复。',installed=None,enabled=None)
        if os.path.lexists(root/'Mod/wop.fc'):
            return finish(out,'unsupported_install','发现同名目录包，不能按受控 ZIP 核验。',error=True,installed=True,enabled=None)
        raw,sig=load_local(root,out)
        if any(os.path.lexists(root/n) for n in ('work/mod-mount-live','work/offline263-active.request')):
            return mount_status(root,out,raw)
        out['mounted']=False
        packages=(PIN['artifacts'][MOD],*(p['package'] for p in PRIOR))
        if out['installed'] and sig[PKG] not in (*packages,PIN['legacy']['package']):
            return finish(out,'unknown_package','本地包与受信版本不符，已保留。',error=True)
        if sig[COMP] not in (STOCK,PIN['legacy']['composer'],PIN['composer']) or sig[HELP] not in (None,PIN['helper'],PIN['legacy']['helper'],*(p['helper'] for p in PRIOR)):
            return finish(out,'adapter_conflict','本地合成器或适配器有其他修改，未执行未知代码。',error=True)
        native_only=(sig[PKG] in packages and sig[HELP] is None and sig[COMP]==STOCK)
        if out['installed'] and not native_only and (sig[HELP] is None or sig[COMP]==STOCK):
            return finish(out,'missing_adapter','已安装普通包，缺少匹配的核心适配器，完整火控未生效。',active=False)
        if not out['installed'] and (sig[HELP] is not None or sig[COMP]!=STOCK or raw[RECEIPT] is not None):
            return finish(out,'missing_mod','适配器或安装记录仍在，缺少普通包。',active=False)
        kind=classify(sig)
        out['baseline']=kind
        host(root)
        sys.path.insert(0,str(root/'tools'))
        import mod_transaction
        with mod_transaction.locked(root):
            if local_files(root)!=raw or os.path.lexists(root/LOCK):
                return finish(out,'busy','核验期间文件发生变化，请刷新。')
            idle(root)
            import mod_manager as mgr
            # manage(status) automatically recovers pending writes; preview never does.
            doc,rows,_=mgr.preview(root)
            ours=[r for r in rows if r.get('id')==OWNER and not r.get('missing')]
            out['nativeActive']=active(doc)
            if len(ours)==1:out['enabled']=bool(ours[0].get('enabled',False))
            issue,invalid=conflicts(mgr,doc,rows)
            if issue or invalid:
                return finish(out,'conflict','模组组合存在冲突或无效包，需先在原生管理器处理。',conflict=str(issue)[:500],invalidMods=invalid[:20])
            out.update(otherEnabledCount=len(set(doc['loaded'])-{OWNER}),
                       otherDisabledCount=sum(1 for r in rows if r.get('id')!=OWNER and not r.get('enabled') and not r.get('missing')),
                       missingResourceCount=len(doc['missingResources']))
            if kind=='paired':
                validate_options(root)
                strict_object(raw[CONFIG])
                strict_object(raw[REG])
            synced=bool(raw[REG]) and json.loads(raw[REG])==doc
            if kind=='paired' and not synced and raw[REG] and inert_report(root,raw,doc,mgr):
                reason=independent_launch(root,raw,mgr,doc,rows) or current_only(root,raw,mgr,doc,rows)
                if reason:
                    out.update(launchProof=reason,selectionVerified=True,rollbackReason='其他模组或设置已变化，已保留现状')
            if kind in PAIRED and synced:
                try:
                    load_install(root,raw)
                    out['canRollback']=True
                except (OtherSelection,ConfigForm) as e:
                    out['rollbackReason']=str(e)
                    reason=independent_launch(root,raw,mgr,doc,rows) or current_only(root,raw,mgr,doc,rows)
                    if reason:
                        out['launchProof']=reason
                        out['selectionVerified']=True
                except Exception as e:out['rollbackReason']=str(e)[:300]
            if kind=='clean':
                if ours:return finish(out,'unsupported_install','检测到其他路径的同名模组。',error=True,installed=True)
                return finish(out,'not_installed','未安装火控模组。',active=False)
            if len(ours)!=1 or ours[0].get('version')!=out['version']:
                return finish(out,'conflict','无法在原生清单中唯一识别当前包。')
            if kind in NATIVE:
                return finish(out,'missing_adapter','普通包已安装，缺少匹配的核心适配器，完整火控未生效。',active=False)
            if kind in PAIRED and not raw[RECEIPT]:
                return finish(out,'missing_receipt','配套文件完整但缺少安装回执，不能自动回退。')
            if not synced and not out.get('selectionVerified'):
                return finish(out,'registry_pending','原生选择与注册表不一致，等待同步。')
            if not out['enabled'] and not out['nativeActive']:
                return finish(out,'disabled','已安装，当前停用。',active=False)
            if not out['nativeActive']:
                return finish(out,'inactive','已打开开关，原生管理器未加载该包。',active=False)
            from core.session_composer import SessionComposer
            status=SessionComposer(root).status(doc)
            state=status['state']
            out['composition']=state
            if state in ('invalid','blocked'):
                return finish(out,'cache_invalid' if state=='invalid' else 'conflict',status.get('error') or '缓存异常或合成被阻止。')
            if state not in ('ready','pending'):
                return finish(out,'unknown','原生合成状态无法确认。')
            # Native loaded membership and cache readiness are independent. Never infer a live mount here.
            out['active']=True
            if kind=='upgrade-1.3.0':
                return finish(out,'legacy','旧版 1.3.0 已加载，可预检升级。')
            if state=='pending':
                return finish(out,'pending','已加入原生加载清单，等待合成。')
            return finish(out,'ready','火控已加载，合成缓存就绪。')
    except Exception as e:
        return finish(out,error_code(e),str(e)[:500] or '状态查询失败',error=True,active=None,canRollback=False)

class Parser(argparse.ArgumentParser):
    def error(self,message):raise PairError('invalid_arguments',message)

def main():
    import contextlib
    try:
        cli=Parser(allow_abbrev=False)
        cli.add_argument('action',choices=['status','prelaunch','preflight','install','preview-rollback','rollback','recover','preview-cleanup','cleanup',*ENV_OPS])
        cli.add_argument('--root',type=Path,required=True)
        cli.add_argument('--packages',type=Path,default=HERE.parent/'delivery')
        cli.add_argument('--token')
        args=cli.parse_args()
        with contextlib.redirect_stdout(sys.stderr):
            if args.action in ENV_OPS:result=env_dispatch(args.root,args.action,args.token)
            elif args.action in ('status','prelaunch'):
                result=inspect_status(args.root)
                result['reasonCode']=reason_for(result)
                if args.action=='prelaunch':
                    need(result['ok'] and result['state'] in ('not_installed','pending','disabled','ready','legacy')
                         and (not result['installed'] or result['launchAllowed']),
                         result.get('rollbackReason') or result.get('message') or '启动前检查失败')
            else:
                operation=action(args.root,args.packages,args.action,args.token)
                result=fields()
                result.update(version=VERSION,buildId=BUILD,state=args.action,enabled=None,
                              paired=None,installed=None,message={'preflight':'配套预检通过。','install':'配套安装完成。',
                              'preview-rollback':'回退预检通过。','rollback':'已回退到安装前状态。','recover':'恢复检查完成。','preview-cleanup':'已核实原生卸载记录，可恢复 AI 核心文件并移除残留登记，保留其他模组及设置。','cleanup':'已完成陆战 AI 卸载。'}[args.action])
                result.update(operation)
    except Exception as e:
        earlier=locals().get('result',{})
        result=finish(fields(),error_code(e),str(e)[:500] or '操作失败',error=True,installed=None,enabled=None,paired=None)
        for k in ('reasonCode','otherEnabledCount','otherDisabledCount','missingResourceCount'):
            if k in earlier:result[k]=earlier[k]
        result.setdefault('reasonCode',reason_for(result))
    print(json.dumps(result,ensure_ascii=False))
    if not result['ok']:raise SystemExit(1)
if __name__=='__main__':main()
