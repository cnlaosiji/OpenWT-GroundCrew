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
def backup(root,before,tid):
    store=tid_dir(root,tid)
    store.mkdir(parents=True)
    for i,n in enumerate(LIVE):
        if before[n] is not None:atomic(store/str(i),before[n])
    need(load_backup(root,tid,hashes(before),VERSION)==before,'备份回读失败')
def load_backup(root,tid,expected,version):
    store=tid_dir(root,tid)
    order=LIVE if has_roster(version) else OLD_LIVE
    need(set(expected)==set(order),'历史备份成员不匹配')
    saved={n:read(store/str(i)) for i,n in enumerate(order)}
    for i,n in enumerate(order):
        if saved[n] is not None:assert_file(store/str(i))
    need(hashes(saved)==expected,'备份损坏')
    classify(expected)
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

def install_history(root,before):
    # A receipt is portable across a verified bridge transition, never across
    # roots. Versions must strictly decrease through the backup chain.
    kind=classify(hashes(before))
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
def release(root,marker):
    path=root/LOCK
    need(read(path)==marker,'锁已变化，保留现场')
    path.unlink()
def recover(root):
    idle(root)
    marker=read(root/LOCK,8192)
    if marker is None:return 'nothing-to-recover'
    rec=json.loads(marker)
    need(rec.get('owner')=='groundcrew/wop.fc' and same_root(rec.get('root'),root)
         and rec.get('build')==BUILD and rec.get('version') in PAIRED.values()
         and rec.get('operation') in ('install','rollback'),'非本工具的更新锁')
    folder=tid_dir(root,rec['id'])
    need(read(folder/'intent.json')==marker,'恢复记录不匹配')
    need('notice' not in rec or rec['notice']==notice_hash(root),'提示模组已变化，保留恢复现场')
    need({k:rec[k] for k in ['modeProof'] if k in rec}==mode_proof(),'中断时的界面组件不匹配')
    verify_mode(root)
    old=load_backup(root,rec['id'],rec['before'],rec['version'])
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
# SPDX-License-Identifier: GPL-3.0-only
# The shipped 1.0.2 registry predates serialization of the SDK's default
# compatMode. Only an exact restore of both files is eligible.
STOCK_REG_SHA='80d43d55ce33a5d9d8bfca1bbaf945294f1e45a05cf11b5d4702167d8d8ef84a'
STOCK_CFG_SHA='050492436b805f329583cb399d80122ee1e074a25a102fa6578ccf9e2a9d721f'
STOCK_VIEW_SHA='e68aa5a7aadcc5d6b50c8748d4baa195cf70557458f7f3ab87566e9f9b14cdbb'

def stock_return(root,mgr,target,*,submitted):
    if target[REG] is None or target[PKG] is not None:return False
    prior=strict_object(target[REG])
    if prior.get('loaded'):return False
    if 'compatMode' in prior:
        if digest(target[CONFIG])==STOCK_CFG_SHA:
            need(prior['compatMode'] is True,'原始登记的兼容选项不一致。')
        return False
    # Do not reinterpret previous builds, modified defaults, settings or
    # other players' historical registries as a factory installation.
    need(digest(target[REG])==STOCK_REG_SHA and digest(target[CONFIG])==STOCK_CFG_SHA
         and target[RECEIPT] is None and classify(hashes(target))=='clean',
         '无法核实安装前的空库登记，已停止回退。')
    expected={**prior,'compatMode':True}
    cfg=strict_object(target[CONFIG])
    need(same_json(cfg,{'apiVersion':1,'enabled':{}}),'原始启用配置异常')
    sources={} if submitted else {MOD:root/PKG}
    need(mgr.sources_for(root)==sources,'模组文件已变化，请刷新后再试。')
    def validate(preview):
        doc,rows,_=preview
        verify_preview(mgr,doc,rows)
        need(not rows and same_json(doc,expected) and
             sha(json.dumps(doc,sort_keys=True,ensure_ascii=False).encode())==STOCK_VIEW_SHA,
             '原始空库与原生预检不一致，已停止回退。')
    validate(mgr.preview(root,sources={},settings=cfg,isolated=True))
    if submitted:
        validate(mgr.preview(root))
        need(mgr.sources_for(root)==sources and local_files(root)==target,'回退后文件或模组选择变化')
    return True


def factory_undo(root,mgr,before):
    # Only the shipped empty library and an exact inactive 1.0.1 vehicle
    # record. No approval for upgrades, settings, unknown history or overlays.
    version,saved,installed=install_history(root,before)
    need(version==VERSION and stock_return(root,mgr,saved,submitted=False) and
         protected(root)[0]==16 and strict_object(read(root/(FIXSTORE+'installed.json')))['version']=='0.1.8',
         '不是已核实的原包环境')
    need(all(digest(before[k])==installed[k] for k in PATHS if k!=REG),'其他安装文件或设置已变化')
    cfg=mgr.loader.config(root)
    need(encoded(cfg)==before[CONFIG] and same_json(cfg,{'apiVersion':1,'enabled':{OWNER:True}}),'开关变化')
    doc,rows,_=mgr.preview(root)
    verify_preview(mgr,doc,rows)
    need(len(rows)==1 and rows[0]['id']==OWNER and rows[0]['source']==MOD and rows[0]['enabled'] is True
         and doc['loaded']==[OWNER] and not doc['conflicts'],'原生选择已变化')
    baseline,checks,_=mgr.preview(root,sources={MOD:root/PKG},settings=cfg,isolated=True)
    verify_preview(mgr,baseline,checks)
    need(sha(encoded(baseline))==installed[REG],'无法重演配套安装前的登记')
    missing=doc['missingResources']
    extra=missing.keys()-baseline['missingResources'].keys()
    need(len(extra)==1,'卸载历史不匹配')
    rid,=extra
    row=missing[rid]
    need(sha(encoded(row))=='b9e4e3f0c423fa0f20869210be6cc17fb76eb0392a28704d764782706b9487df'
         and independent_resource(mgr,row['owner'],rid,row) and row['nativeId'] not in doc['units']
         and rid not in doc['resources'] and not doc['reverse'].get(rid) and not doc.get('missingOptional',{}).get(rid)
         and not any(rid in v.get('required',[]) or rid in v.get('optional',[]) for v in doc['resources'].values()),
         '卸载记录不符或仍有引用')
    need(encoded({**doc,'missingResources':{k:v for k,v in missing.items() if k!=rid}})==encoded(baseline),
         '当前登记有额外变化')
    if encoded(doc)!=before[REG]:
        old=strict_object(before[REG])
        need(len(old['report'])==len(doc['report'])+1 and old['report'][-1]['id']==row['owner']
             and inert_report(root,before,doc,mgr),'登记变化不属于已核实的卸载')
    need(local_files(root)==before and mgr.sources_for(root)=={MOD:root/PKG},'预检期间文件变化')
    return saved

def transaction(root,op,before,after,fault=None,notice=None,history=False):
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
    backup(root,before,tid)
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
        if history:
            import mod_manager as mgr
            need(op=='rollback' and factory_undo(root,mgr,before)==after,'回退前模组变化')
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
            if after[REG] is not None and not (op=='rollback' and stock_return(root,mgr,after,submitted=True)):
                check_current(root,mgr,after)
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
        history=False
        if op in ('preview-rollback','rollback'):
            before=local_files(root)
            import mod_manager as mgr
            try:after=load_install(root,before)
            except (OtherSelection,ConfigForm) as old:
                try:after=factory_undo(root,mgr,before)
                except (ValueError,KeyError,TypeError,IndexError):raise old
                history=True
            else:
                check_current(root,mgr,before)
                stock_return(root,mgr,after,submitted=False)
            kind=classify(hashes(after))
            opName='rollback'
            enabled=None if not after[PKG] else (OWNER in json.loads(after[REG] or b'{}').get('loaded',[]))
        else:
            need(op in ('preflight','install'),'无效操作')
            before,after,kind,enabled=plan(root,folder)
            opName='install'
        need(notice_hash(root)==notice,'提示包已变化')
        plan_id=sha(encoded([opName,str(root),PIN,hashes(before),hashes(after),notice,mode_proof(),protected(root)]))
        report=dict(operation=opName,buildId=BUILD,version=VERSION,baseline=kind,
                    installed=bool(after[PKG]),paired=opName=='install' or kind in PAIRED,
                    canRollback=opName=='install' or kind in PAIRED,
                    enabled=enabled,changed=[n for n in PATHS if before[n]!=after[n]],token=plan_id)
        if history:
            report.update(historyRollback=True,token=sha(encoded(['factoryUndo',plan_id])))
            plan_id=report['token']
        if op.startswith('pre'):return report
        need(token==plan_id,'预检过期，请重新预检')
        if before==after:return dict(report,result='unchanged')
        host(root)
        report['backup']=STORE+'/'+transaction(root,opName,before,after,fault,notice,history)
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
            if kind=='paired' and not out['canRollback'] and out.get('selectionVerified') and len(rows)==1:
                try:factory_undo(root,mgr,raw)
                except (ValueError,KeyError,TypeError,IndexError):pass
                else:out.update(historyRollback=True,launchProof='factoryUndo',rollbackReason='')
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
        cli.add_argument('action',choices=['status','prelaunch','preflight','install','preview-rollback','rollback','recover'])
        cli.add_argument('--root',type=Path,required=True)
        cli.add_argument('--packages',type=Path,default=HERE.parent/'delivery')
        cli.add_argument('--token')
        args=cli.parse_args()
        with contextlib.redirect_stdout(sys.stderr):
            if args.action in ('status','prelaunch'):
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
                              'preview-rollback':'回退预检通过。','rollback':'已回退到安装前状态。','recover':'恢复检查完成。'}[args.action])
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
