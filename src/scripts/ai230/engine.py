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
PRIOR=(PIN['prior'],PIN['prior140'],PIN['prior200'],PIN['prior201'],PIN['prior210'],PIN['prior211'],PIN['prior212'],PIN['prior213'])
need(tuple(p['version'] for p in PRIOR)==('1.3.1','1.4.0','2.0.0','2.0.1','2.1.0','2.1.1','2.1.2','2.1.3') and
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
    return version in ('2.1.0','2.1.1','2.1.2','2.1.3',VERSION)

def verify_roster(d,kind):
    version=PAIRED.get(kind)
    if ROSTER not in d:
        need(not has_roster(version),'缺少编队回执')
        return
    expected=PIN['roster']['before']
    if version==VERSION:expected=PIN['roster']['after']
    elif version=='2.1.3':expected=PIN['prior213']['roster']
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
    need(version in ('2.1.0','2.1.1','2.1.2','2.1.3') and prior is not None,'配车基线异常')
    verify_roster(hashes(before),kind)
    while digest(prior[ROSTER])!=PIN['roster']['before']:
        expected=PAIRED.get(classify(hashes(prior)))
        need(expected in ('2.1.0','2.1.1','2.1.2') and expected<version,'编队历史不匹配')
        version,prior,_=install_history(root,prior)
        need(version==expected,'编队历史版本异常')
    return roster_bytes(prior[ROSTER])

def legacy_registry_version(saved):
    return next((p['version'] for p in PRIOR if p['version'] in ('2.0.0','2.0.1','2.1.0','2.1.1','2.1.2','2.1.3') and p['package']==digest(saved[PKG])),None)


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
    for name,key in [('policy.json','policySha256'),('catalog.json','catalogSha256')]:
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
    if version not in ('2.0.0','2.0.1','2.1.0','2.1.1','2.1.2','2.1.3',VERSION) or not cfg['enabled'].get(OWNER,True):return False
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


def independent_launch(root,raw,mgr,doc,rows,*,visuals=()):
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
        if name in visuals:
            original_sources.pop(name+'.zip')
            removed[name]={}
            continue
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
        if visuals and (not manifest.get('vehicles') or not all(v['type']=='vehicle' for v in res.values())):
            return None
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
    need(before[PKG] is None and before[RECEIPT], '仅支持原生管理器已卸载的 2.3.0')
    record=strict_object(before[RECEIPT])
    need(encoded(record)==before[RECEIPT] and set(record)-{'modeProof'}=={'root','version','buildId','id','installed','before'}
         and record['version']==VERSION and record['buildId']==BUILD and same_root(record['root'],root),
         '安装记录不匹配')
    need(classify(record['before'])=='clean' and record['before'][RECEIPT] is None and
         classify(record['installed'])=='paired','只支持从干净基线安装的 2.3.0')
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
        raise PairError('env_package','主包不是受支持的 2.3.0，请核对配套版本。')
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
 'env_quarantine':'安装证据缺失。备份并移出已核实的 2.3.0 主包，恢复 0.1.8 核心并同步登记。可重新安装 AI。',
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
        if op=='rollback' and proof:
            import mod_manager as mgr
            need(proof==['emptyReplay',sha(before[REG])] and empty_return(root,before,mgr)==after,'回退前选择变化')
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
        if op=='cleanup':
            need(cleanup_plan(root,before)==(after,proof),'清理期间其他模组或设置发生变化')
        need(notice_hash(root)==notice,'提示模组在提交期间发生变化')
        release(root,marker)
    except BaseException:
        recover(root)
        raise
    return tid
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
            import mod_manager as mgr
            try:after=load_install(root,before)
            except (OtherSelection,ConfigForm) as old:
                try:after=empty_return(root,before,mgr)
                except (ValueError,KeyError,TypeError,IndexError):raise old
                proof=['emptyReplay',sha(before[REG])]
            else:check_current(root,mgr,before)
            stock_return(root,mgr,after,submitted=False)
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
        if opName=='rollback' and proof:report['historyRollback']=True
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
    if state=='registry_pending' and result.get('visualReview') is True:return 'selection'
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


# L-07-P. Read-only, separate from status, ordinary prelaunch and rollback.
def checked_sights(root,blob,mid):
    # SPDX-License-Identifier: GPL-3.0-only
    """Local data-only WT resource importer. Never extracts source paths."""
    import argparse
    import hashlib
    import io
    import json
    import os
    from pathlib import Path
    import re
    import stat
    import struct
    import sys
    import unicodedata
    import zipfile
    import zlib

    MIB = 1 << 20
    ROOTS = {"userskins": ("skin","skins","UserSkins"),
             "usersights": ("sight","sights","UserSights"),
             "usermissions": ("mission","userMissions","UserMissions"),
             "sound": ("sound","sounds","sound")}
    TEXTURES = {"dds","ddsx","tga","png","jpg","jpeg","avif"}
    SPECIAL = {"mod.json","adapter.json","patch-manifest.json","catalog.json","catalog.json.sig",
               "groundcrew-mods.json","groundcrew-mods-v2.json","fixes-catalog.json","fixes-catalog.json.sig",
               "delta.json","artifacts.json","openwtlauncher.exe","wop.fc.zip","wop.fc.adapter.zip",
               "openwtfixes.exe","groundcrew.fixes.v1_0_2.zip"}
    DOC = re.compile(r"(?:read[ _-]?me|license|credits|changelog|说明|使用说明|安装说明|必读|请先阅读|自述|更新日志)(?:[ _-](?:cn|zh|en|中文|english))?(?:\.txt|\.md)?",re.I)
    RESERVED = re.compile(r"(?:con|aux|prn|nul|conin\$|conout\$|com[1-9¹²³]|lpt[1-9¹²³])(?:\..*)?",re.I)

    class Reject(Exception): pass
    class Route(Reject): pass

    def need(ok,msg):
        if not ok:
            raise Reject(msg)

    def digest(b):
        return hashlib.sha256(b).hexdigest()

    def safe(path):
        parts=path.split("/")
        need(len(path.encode())<=220 and len(parts)<=12,"路径过长或层级过深")
        for p in parts:
            need(p and p==p.strip() and not p.endswith(".") and p.isprintable()
                 and not any(c in p for c in '\\:*?"<>|~') and not RESERVED.fullmatch(p)
                 and unicodedata.normalize("NFC",p)==p,"不安全的相对路径")
        return parts

    def local(p):
        need(all(":" not in part for part in p.parts[1:]),"不允许备用数据流")
        need(not str(p).startswith(("//","\\\\")) and ".." not in p.parts,"仅支持本地普通路径")
        for x in [*reversed(p.parents),p]:
            s=x.lstat()
            need(not stat.S_ISLNK(s.st_mode) and not getattr(s,"st_file_attributes",0)&1024,"不支持链接或重解析点")
        return s

    def read_source(p):
        st=local(p)
        need(stat.S_ISREG(st.st_mode) and st.st_nlink==1,"需要普通 ZIP 文件")
        if p.suffix.lower() in {".openwt",".wop",".openwtidx",".wopidx"} or p.name.lower() in SPECIAL:
            raise Route("使用原生或专用导入入口")
        need(p.suffix.lower()==".zip" and 22<=st.st_size<=256*MIB,"只支持不超过 256 MiB 的 ZIP")
        with p.open("rb") as f:
            need(os.path.samestat(st,os.fstat(f.fileno())),"文件已变动")
            blob=f.read(st.st_size+1)
        need(len(blob)==st.st_size and blob.startswith(b"PK\x03\x04"),"ZIP 不完整或带有前置内容")
        pos=blob.rfind(b"PK\x05\x06",max(0,len(blob)-65557))
        need(0<=pos<=len(blob)-22,"缺少 ZIP 索引")
        disk,start,num,count,size,offset,comment=struct.unpack_from("<4H2IH",blob,pos+4)
        need(not disk and not start and 0<num==count<=1024 and size<=MIB and
             offset+size==pos and pos+22+comment==len(blob),"索引异常、条目过多或不支持分卷和 ZIP64")
        return blob,count

    def inventory(z,count):
        need(len(z.infolist())==count,"索引条目数不符")
        total=0
        files={}
        seen=set()
        prefixes={}
        for i in z.infolist():
            name=i.orig_filename
            need(name==i.filename and not (i.flag_bits & ~0x80e) and
                 i.compress_type in (0,8),"非法名称、加密或不支持的压缩方式")
            if not i.flag_bits&0x800 and not name.isascii():
                name=name.encode("cp437").decode("gbk")
            parts=safe(name.removesuffix("/"))
            need(not any(re.search(r"(?i)\.(?:exe|dll|cmd|vbs|bat|js|ps1|nut|das|py|lua|sh)\.",p) for p in parts),"疑似双后缀程序")
            kind=stat.S_IFMT(i.external_attr>>16)
            need(not i.external_attr&0x400 and kind in (0,stat.S_IFDIR if i.is_dir() else stat.S_IFREG),
                 "不支持链接或特殊文件")
            key="/".join(parts).casefold()
            need(key not in seen,"重复路径")
            seen.add(key)
            for n in range(1,len(parts)+1):
                path="/".join(parts[:n])
                desc=(path,n<len(parts) or i.is_dir())
                need(prefixes.setdefault(path.casefold(),desc)==desc,"文件与目录冲突或大小写不一致")
            total+=i.file_size
            need(total<=256*MIB and i.file_size<=128*MIB and
                 i.file_size<=max(1,i.compress_size)*200,"文件大小或压缩比异常")
            if i.is_dir():
                need(i.file_size==0,"目录含数据")
            else:
                need(i.file_size>0,"存在空文件")
                files["/".join(parts)]=i
        if any(p.split("/")[-1].lower() in SPECIAL or p.lower().endswith((".openwt",".wop",".openwtidx",".wopidx")) for p in files):
            raise Route("检测到原生清单或特殊包，请使用原导入流程")
        return files

    def text(raw):
        need(b"\x00" not in raw,"需要文本文件")
        try:
            return raw.decode("utf-8-sig")
        except UnicodeDecodeError:
            return raw.decode("gbk")

    def blk(raw):
        need(len(raw)<=4*MIB,"BLK 过大")
        s=text(raw)
        need(not re.search(r'(?i)\b(?:dofile|loadfile|scripting|scripts|scriptPath|import|require|dependencies|external|extends|include_once)\b|[a-z]:[/\\]|\.(?:lua|xml|json|csv|vromfs|dxp|fsb|webp|mp3|ogg|wav)\b',s),"存在未核实的外部依赖")
        need(not re.search(r'(?i)(?:\binclude\b|#include|import\s+|require\s*\(|\b(?:script|scriptfile|dependency|dependencies|preset|texturefile)\b|https?://|\.\.[/\\]|\.(?:nut|das|py|js|dll|exe|blk|bank|vromfs|grp|bin)\b)',s),
             "BLK 含外部引用、预设或脚本，需人工核对")
        return s

    # Sights use the original ZIP inventory guard. Never execute or import code from an input.
    class SightError(Reject):
        def __init__(self,code,reason,**meta):
            self.meta=meta
            self.code=code
            super().__init__(reason)

    def reject_preset():
        raise SightError("preset","这是新版炮镜预设。当前 OpenWT 无法把预设完整写入瞄具表，请选择传统分划 BLK。")

    PRESET_DIRS={"tank_sight_presets","tanksightpresets","tank_sight_preset","tanksightpreset","presets","preset","炮镜预设","瞄具预设"}
    NON_RESOURCE={"offline_tank_sights.blk","config.blk","profile.blk","tanksights.blk","settings.blk","controls.blk","user.blk","system.blk","hangar.blk","localization.blk","mission.blk"}
    NOT_SIGHT={"offline","clientdata","win32","win64","server","scripts","script","save","saves","vromfs","gamedata","custom_units","hooks","config","missions","content","levels","hangars","lang","mods-runtime","units","vehicles"}
    EXTRA_DOC=re.compile(r"(?:read[ _-]?me|说明|必读|说明书|安装|使用|安装方法|安装教程|使用方法|使用教程|如何安装|安装须知|注意事项|更新说明|安装说明|使用说明|瞄具说明|鸣谢|read this|info|install(?:ation)?|instructions|how to install|how to use|license|licence|credits|changelog)(?:[ _.()-][\w() .-]{0,48})?\.(?:txt|md)",re.I)
    PREVIEW=re.compile(r"(?:preview|cover|screenshot|sample|thumbnail|thumb|showcase|example|效果|效果图|封面|示意图|截图|预览|预览图|展示图|样例|演示)(?:[-_ ()0-9.]{0,16})\.(?:png|jpe?g|webp)",re.I)
    PRESET_KEYS={"tanksightpresets","tanksightpreset","crosshair","sightpreset","customsight","reticleoverride","turret","gunready","fov","rangefinder","crosshairnvcolor","crosshairthermalcolor","crosshairname","crosshairfile","sightname","preset","bullettypepreset"}
    DRAW_BLOCKS={"drawlines","drawtexts","drawcircles","drawquads","drawtriangles","crosshair_distances","crosshair_hor_ranges","ballistics"}
    BLOCKS=DRAW_BLOCKS|{"matchexpclass","matchunit","matchunittype"}
    PARAMS={
        "b":set("drawcentrallinevert drawcentrallinehorz drawadditionalLines drawdistancecorrection drawsightmask applycorrectiontogun rangefinderusethousandth usesmoothedge drawupward".lower().split()),
        "r":set("fontsizemult linesizemult rangefindertextscale rangefinderverticaloffset rangefinderhorizontaloffset detectallytextscale textshift".split()),
        "c":set("crosshaircolor crosshairlightcolor rangefinderprogressbarcolor1 rangefinderprogressbarcolor2".split()),
        "p2":set("crosshairhorvertsize crosshairdisthorsizemain crosshairdisthorsizeadditional distancecorrectionpos detectallyoffset distancepos textpos".split()),
        "t":{"thousandth"},"i":{"textalign"}
    }
    MISC={"textalign","fontsizemult","linesizemult","usesmoothedge","textpos","textshift","drawupward","crosshaircolor","crosshairlightcolor"}
    BARE_KEY=re.compile(r"[A-Za-z0-9_+.-]+")
    NUMBER=re.compile(r"[+-]?(?:0[xX][0-9a-fA-F]+|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[Ee][+-]?[0-9]+)?[fF]?)")
    HEXCOLOR=re.compile(r"#[0-9a-fA-F]{6}(?:[0-9a-fA-F]{2})?")
    DENY=re.compile(r"(?i)(?:\b(?:include(?:_once)?|import|require|script(?:ing|file|path|s)?|external|extends|dependency|dependencies|loadfile|dofile|texturefile|url)\b|[a-z]+://|\.\.[/\\]|[a-z]:[/\\]|\.(?:blk|dds[x]?|png|jpe?g|tga|avif|webp|pyc?|nut|das|js|lua|exe|dll|cmd|ps1|bat|xml|json|csv|vromfs|dxp|bank|fsb|mp3|ogg|wav|grp|bin|zip)\b)")
    UNSAFE_BLOCKS={"mission_settings","mission","triggers","replace_tex","set_tex","config","graphics","video","network","script","hooks","preset","weapon","level","include","gamedata","units","assets","sound","controls","profile","texture","dependencies"}
    # Parse a bounded text subset here. The adapter must also work outside an installed SDK.
    def check_sight(raw):
        need(0<len(raw)<=4*MIB,"分划文件为空或超过 4 MiB")
        need(not raw.startswith((b"MZ",b"PK\x03\x04",b"\x7fELF",b"#!")) and raw[0] not in range(1,6),"仅支持文本分划 BLK")
        try:
            s=text(raw)
        except UnicodeDecodeError:
            raise Reject("请使用 UTF-8 或 GBK 文本分划")
        # Only skip comments at grammar boundaries. Never delete substrings from quoted text.
        # Dependency checks belong to decoded identifiers and string values, not the full file.
        need(not re.search(r"[\x00-\x08\x0b\x0c\x0e-\x1f]",s),"分划中存在非法控制字符")
        n=len(s)
        pos=0
        tokens=0
        features=set()
        root_keys=set()
        def skip(chars):
            nonlocal pos
            while pos<n:
                if s[pos] in chars:
                    pos+=1
                elif s.startswith("/*",pos):
                    end=s.find("*/",pos+2)
                    need(end>=0,"分划的注释没有闭合")
                    pos=end+2
                elif "\n" in chars and s.startswith("//",pos):
                    end=s.find("\n",pos+2)
                    pos=n if end<0 else end+1
                else:
                    return
        def quoted():
            nonlocal pos
            quote=s[pos]
            pos+=1
            out=[]
            while pos<n:
                c=s[pos]
                pos+=1
                if c==quote:
                    return "".join(out)
                if c=="~" and pos<n:
                    c=s[pos]
                    pos+=1
                out.append(c)
            raise Reject("分划的引号没有闭合")
        def item(pattern):
            nonlocal pos
            m=pattern.match(s,pos)
            need(m is not None,"无法解析分划字段或数值")
            pos=m.end()
            return m[0]
        def numeric(kind,t):
            need(len(t)<=64,"分划数值过长")
            if kind in ("i","i64","ip2","ip3","ip4"):
                num=int(t,0) if "0x" in t.lower() else int(float(t))
                bits=64 if kind=="i64" else 32
                need(-(1<<(bits-1))<=num<(1<<(63 if bits==64 else 32)),"分划数值越界")
            else:
                val=float(t[:-1] if t.endswith(("f","F")) and kind!="c" else t)
                need(abs(val)<=3.4028234663852886e38,"分划数值越界")
        def value(kind,key,section):
            nonlocal pos
            while pos<n and s[pos] in " \t":
                pos+=1
            need(pos<n,"分划字段缺少内容")
            if kind=="t":
                need(key in {"text","thousandth","bullettype","triggergroup","bulletname"},"分划引用无法确认")
                v=quoted() if s[pos] in "\"'" else item(BARE_KEY)
                # A short display-only marking (e.g. 1/2) is valid in a text primitive.
                marking=section=="text" and key=="text" and re.fullmatch(r"[A-Z0-9]{1,6}/[0-9][A-Z0-9]{0,5}",v)
                need(len(v)<=2048 and not DENY.search(v) and
                     (marking or not re.search(r"[/\\]|::|\$\(|[\x00-\x08]",v)),"分划文本包含路径或外部引用")
            elif kind=="b":
                v=quoted() if s[pos] in "\"'" else item(BARE_KEY)
                need(v.lower() in {"yes","no","true","false","on","off","0","1"},"分划布尔值无效")
            elif kind=="c" and s[pos]=="#":
                item(HEXCOLOR)
            elif kind=="c" and s[pos:pos+2].lower()=="0x":
                need(0<=int(item(NUMBER),16)<=0xffffffff,"颜色超出范围")
            else:
                arity={"r":1,"i":1,"i64":1,"p2":2,"p3":3,"p4":4,"ip2":2,"ip3":3,"ip4":4,"c":3,"m":12}
                need(kind in arity,"无法解析分划参数类型")
                for _ in range(arity[kind]):
                    skip(" \t,[]()")
                    numeric(kind,item(NUMBER))
                if kind=="c":
                    keep=pos
                    skip(" \t,[]()")
                    if NUMBER.match(s,pos):
                        numeric(kind,item(NUMBER))
                    else:
                        pos=keep
                while pos<n and s[pos] in " \t])":
                    pos+=1
        def body(depth,section):
            nonlocal pos,tokens
            need(depth<=24,"分划嵌套过深")
            count=0
            while True:
                skip(" \t\r\n;")
                if pos==n:
                    need(depth==0,"分划区块未闭合")
                    return count
                if s[pos]=="}":
                    need(depth>0,"分划区块不匹配")
                    pos+=1
                    return count
                key=quoted() if s[pos] in "\"'" else item(BARE_KEY)
                need(BARE_KEY.fullmatch(key) and len(key)<=128,"非法分划字段名")
                key=key.lower()
                tokens+=1
                need(tokens<=65536,"分划字段过多")
                skip(" \t\r\n;")
                need(pos<n,"分划字段不完整")
                if key.replace("_","") in PRESET_KEYS or key=="bullettype" and depth==0:
                    reject_preset()
                need(key not in UNSAFE_BLOCKS and not DENY.search(key),"含非分划内容或外部依赖")
                if depth==0:
                    root_keys.add(key)
                if s[pos]=="{":
                    if section in DRAW_BLOCKS:
                        children_for={"drawlines":{"line"},"drawtexts":{"text"},"drawcircles":{"circle"},
                            "drawquads":{"quad"},"drawtriangles":{"triangle"},"ballistics":{"bullet"},
                            "crosshair_distances":{"distance"},"crosshair_hor_ranges":{"range"}}
                        need(key in children_for[section],"分划绘图区块与元素不匹配")
                    if depth==0:
                        need(key in BLOCKS,"含未知顶层区块，无法确认为传统分划")
                    else:
                        need(key in {"line","text","quad","triangle","circle","distance","bullet","range","crosshair_distances","crosshair_hor_ranges","ballistics","point"},"无法确认嵌套的分划区块")
                    pos+=1
                    children=body(depth+1,key)
                    count+=int(children>0)
                    continue
                need(s[pos]==":","分划字段缺少类型")
                pos+=1
                skip(" \t\r\n;")
                kind=item(BARE_KEY)
                skip(" \t\r\n;")
                need(pos<n and s[pos]=="=","分划字段缺少等号")
                pos+=1
                if depth==0:
                    need(key in PARAMS.get(kind,set()),"不是支持的传统分划参数或参数类型不匹配")
                    if key not in MISC:
                        features.add(key)
                if depth>0:
                    shapes={"line":("line","p4"),"circle":("diameter","r"),"text":("text","t"),
                            "quad":("tl","p2"),"triangle":("a","p2"),"bullet":("bullettype","t"),
                            "distance":("distance","p3"),"crosshair_distances":("distance","p3"),
                            "crosshair_hor_ranges":("range","p2"),"drawlines":("line","p4")}
                    if shapes.get(section)==(key,kind):
                        features.add(section)
                if key=="line":
                    need(kind=="p4","线段坐标须为四个数值")
                value(kind,key,section)
                count+=1
        body(0,"")
        if not features and root_keys.intersection({"crosshaircolor","crosshairlightcolor"}):
            raise SightError("ambiguous","只有颜色或样式设置，不能确认是独立分划。请选择包含分划内容的 BLK。")
        need(features,"未识别到传统瞄具分划，请检查 BLK 内容")

        return sorted(root_keys & {"matchexpclass","matchunit","matchunittype"})

    def read_units(catalog):
        p=Path(catalog) if catalog else Path.cwd()/"data"/"unit-catalog-263.json"
        if not p.exists() and catalog is None:
            return set(),set()
        st=local(p.absolute())
        need(stat.S_ISREG(st.st_mode) and st.st_size<=16*MIB,"不能核实本地载具表")
        with p.open('rb') as stream:
            raw=stream.read(16*MIB+1)
        need(len(raw)==st.st_size,"载具表读取期间发生变化")
        need(digest(raw)=="349290c8aa42c3264bd0e0ad5cdc5be68766c561ecac0a98afc20d4327da6126","陆战载具表与 OpenWT 1.0.2 不匹配")
        rows=json.loads(raw)["units"]
        need(isinstance(rows,dict),"无法读取载具表")
        all_ids={key.lower() for key in rows}
        ground={key.lower() for key,row in rows.items() if row.get("shopGroup")=="army" and re.fullmatch(r"[a-zA-Z0-9_+-]{1,128}",key)}
        return all_ids,ground

    def suggest(parts,all_ids,ground,loose):
        folders=[p.casefold() for p in parts[:-1]]
        if set(folders)&PRESET_DIRS:
            reject_preset()
        need(not set(folders)&NOT_SIGHT,"该目录属于配置或其他游戏资源，不能作为分划导入")
        need(folders.count("usersights")<=1,"出现多层 UserSights，请先确认目录范围")
        explicit="usersights" in folders
        below=folders[folders.index("usersights")+1:] if explicit else folders
        matches=[p for p in below if p=="all_tanks" or p in all_ids]
        need(len(set(matches))<=1,"同一路径声明了多个车辆范围，请拆分后导入")
        if matches:
            return matches[0],matches[0]!="all_tanks" and matches[0] not in ground
        if below:
            possible=below[0] if explicit else below[-1]
            if possible not in {"sights","all","common","通用","全部","全车通用","通用瞄具"} and (
                    explicit or not loose and re.fullmatch("[a-z][a-z0-9_+-]*_[a-z0-9_+-]+",possible)):
                return possible,True
        return "",False

    def sight_group(items,scope,catalog,loose=False,override=None):
        known,ground=read_units(catalog)
        force=override is not None
        need(not force or scope=="auto","整包改范围与补齐默认范围不能同时使用")
        requested=(override if force else scope).lower()
        need(not force or requested!="auto","请明确选择整包的新范围")
        if requested not in ("auto","all_tanks") and requested not in ground:
            raise SightError("scope_invalid","目标必须是通用或本机载具表中存在的陆战载具。")
        data={}
        details=[]
        pending=[]
        warnings=[]
        unresolved=[]
        original=set()
        for parts,raw in items:
            leaf=parts[-1]
            need(leaf.lower().endswith(".blk") and len(leaf)>4 and leaf.lower() not in NON_RESOURCE,"请使用独立分划 BLK，不能导入系统配置或整张瞄具表")
            name=leaf if loose else "/".join(parts)
            selected,unknown=suggest(parts,known,ground,loose)
            try:
                filters=check_sight(raw)
            except SightError:
                raise
            except Reject as exc:
                raise Reject(leaf+"："+str(exc)) from exc
            except (ValueError,OverflowError,struct.error):
                raise Reject(leaf+"：分划字段或数值无法解析")
            if unknown:
                unresolved.append(selected)
                selected=""
            if selected:
                original.add(selected)
            pending.append((name,leaf,selected,raw,filters,unknown))
        all_filters=sorted({k for row in pending for k in row[4]})
        missing=sum(not row[2] for row in pending)
        meta=dict(originalScopes=sorted(original),scopeOverridden=force,
                  hasFilters=bool(all_filters),filterKeys=all_filters,hasUnassigned=bool(missing),requiresScope=bool(unresolved and requested=="auto"),unknownCount=len(unresolved),
                  unassignedCount=missing,sightCount=len(pending))
        if requested=="auto" and unresolved:
            provisional=[dict(source=name,scope=selected or ("" if unknown else "all_tanks"),originalScope=selected,explicit=bool(selected),
                              unknown=unknown,needsScope=unknown,
                              defaulted=not selected,overridden=False,hasFilters=bool(keys),filterKeys=keys)
                         for name,leaf,selected,raw,keys,unknown in pending]
            raise SightError("scope_required","无法识别目录中的陆战车型，请选择有效车型或通用范围。已有合法范围将保留。",
                             kind="sight",sights=provisional,scopes=sorted(original),scopeDefaulted=True,**meta)
        if force:
            warnings.append("已按选择设置整包适用范围，原文件内的车型限制不会改变。")
        elif unresolved:
            warnings.append("已将无法识别的范围改为所选范围。")
        if all_filters:
            warnings.append("分划含车型筛选，通用范围也会保留原有筛选。")
        seen=set()
        symbols=set()
        for name,leaf,selected,raw,filters,unknown in pending:
            target=requested if force or unknown else selected or "all_tanks"
            need(target=="all_tanks" or target in ground,"目标车辆范围不受支持")
            safe(target)
            key=(target,leaf.casefold())
            need(key not in seen,"同一车辆范围存在同名分划，请重命名后再导入")
            seen.add(key)
            # OpenWT sanitizes the *entire* mod-prefixed stem. Chinese stems can collapse.
            stem=leaf[:-4]
            symbol=re.sub("[^a-zA-Z0-9_]+","_",stem).rstrip("_").lower()
            if (target,symbol) in symbols:
                suffix="_s"+digest(leaf.encode())[:12]
                leaf=stem+suffix+leaf[-4:]
                symbol=re.sub("[^a-zA-Z0-9_]+","_",leaf[:-4]).rstrip("_").lower()
                if "已区分游戏内名称相同的分划。" not in warnings:
                    warnings.append("已区分游戏内名称相同的分划。")
            need((target,symbol) not in symbols,"分划名称规范化后冲突，请重命名")
            symbols.add((target,symbol))
            path=f"UserSights/{target}/{leaf}"
            safe(path)
            need(path.casefold() not in {p.casefold() for p in data},"目标路径重复")
            data[path]=raw
            details.append(dict(source=name,path=path,scope=target,originalScope=selected,explicit=bool(selected),
                                unknown=unknown,needsScope=unknown,overridden=force,defaulted=not force and not selected,hasFilters=bool(filters),filterKeys=filters))
        details.sort(key=lambda row:row["path"])
        scopes=sorted({d['scope'] for d in details})
        meta.update(sights=details,scope=scopes[0] if len(scopes)==1 else "mixed",scopes=scopes,sightCount=len(details),
                  scopeDefaulted=any(d['defaulted'] for d in details),warnings=warnings)
        return dict(sorted(data.items())),meta


    need(len(blob)<=16*MIB,'分划包过大')
    with zipfile.ZipFile(io.BytesIO(blob)) as z:
        entries=z.infolist()
        need(2<=len(entries)<=33 and entries[0].filename=='mod.json','分划清单不匹配')
        items=[]
        for item in entries[1:]:
            path=safe(item.filename)
            need(len(path)==3 and path[0]=='UserSights' and item.compress_type==0 and
                 item.file_size<=4*MIB and item.file_size==item.compress_size,'分划路径不符')
            items.append((path,z.read(item)))
    data,meta=sight_group(items,'auto',root/'data/unit-catalog-263.json')
    need(not meta['unknownCount'] and not meta['hasUnassigned'],'分划范围不明确')
    from core.user_sights import parse_sight_blk
    h=hashlib.sha256()
    for name,raw in data.items():
        parse_sight_blk(raw)
        h.update(name.encode()+b'\0'+hashlib.sha256(raw).digest())
    need(mid=='live_sight_'+h.hexdigest()[:20],'分划标识不符')
    manifest=dict(apiVersion=2,id=mid,name=('瞄具 · '+next(iter(data)).split('/')[-1])[:96],
                  version='1.0.0',defaultEnabled=False,dependencies=[],assets={'sights':list(data)})
    canonical=io.BytesIO()
    with zipfile.ZipFile(canonical,'w') as z:
        for name,raw in [('mod.json',json.dumps(manifest,ensure_ascii=False,indent=2).encode()),*data.items()]:
            z.writestr(zipfile.ZipInfo(name),raw)
    need(canonical.getvalue()==blob,'仅支持原样转换的纯分划包')
    return data

def sight_history(mgr,saved,installed,old,current,doc,mid):
    # Cold SDK previews deliberately do not read the prior registry. Reproduce
    # only inert rows proven to predate this AI installation (vehicle_mods_263).
    live=doc['missingResources']
    baseline=current['missingResources']
    if same_json(live,baseline):
        need(sha(encoded(old))==installed[REG] and same_json(current,doc),'历史或冷预演不符')
        return old
    need(saved[REG] and same_json(old['missingResources'],baseline)
         and same_json({**doc,'missingResources':baseline},current),'活动选择与冷预演不符')
    prior=strict_object(saved[REG])
    need(prior['apiVersion']==1 and not prior['loaded'] and not prior['resources'] and
         not prior['conflicts'] and not prior['reverse'],'历史不是空选择')
    history=prior['missingResources']
    extra=history.keys()-baseline.keys()
    need(0<len(extra)<=128 and live.keys()==history.keys() and same_json(live,history)
         and all(same_json(live[k],v) for k,v in baseline.items()),'历史来源或原生资源不符')
    for rid in extra:
        item=history[rid]
        owner=item['owner']
        need(mgr.loader.mod_graph.valid(owner) and owner.casefold() not in {OWNER,NOTICE,*mid,'core'}
             and item['type'] in ('vehicle','archive.override') and independent_resource(mgr,owner,rid,item),
             '历史条目类型或来源异常')
        if item['type']=='archive.override':
            data=item['data']
            need(data['source'].endswith('.csv') and not data['source'].startswith('/') and
                 all(p not in ('','.','..') for n in (data['source'],data['target']) for p in n.split('/')),
                 '历史语言路径不符')
        for view in (old,current,doc):
            need(owner not in view['loaded'] and rid not in view['resources'] and not view['reverse'].get(rid)
                 and rid not in view.get('missingOptional',{}) and item.get('nativeId') not in view['units']
                 and not any(r.get('owner')==owner or rid in r.get('required',[]) or rid in r.get('optional',[])
                             for r in view['resources'].values()),'历史条目仍有活动引用')
    # Preserve the SDK's insertion order, including the original order of
    # historic entries. No reprioritisation or removal of loaded resources.
    replay={**old,'missingResources':history|old['missingResources']}
    need(sha(encoded(replay))==installed[REG] and same_json({**current,'missingResources':history|baseline},doc),
         '重演后安装摘要或当前选择不符')
    return replay


# SPDX-License-Identifier: GPL-3.0-only
def checked_skin(blob,mid):
    # SPDX-License-Identifier: GPL-3.0-only
    """Local data-only WT resource importer. Never extracts source paths."""
    import argparse
    import hashlib
    import io
    import json
    import os
    from pathlib import Path
    import re
    import stat
    import struct
    import sys
    import unicodedata
    import zipfile
    import zlib

    MIB = 1 << 20
    ROOTS = {"userskins": ("skin","skins","UserSkins"),
             "usersights": ("sight","sights","UserSights"),
             "usermissions": ("mission","userMissions","UserMissions"),
             "sound": ("sound","sounds","sound")}
    TEXTURES = {"dds","ddsx","tga","png","jpg","jpeg","avif"}
    SPECIAL = {"mod.json","adapter.json","patch-manifest.json","catalog.json","catalog.json.sig",
               "groundcrew-mods.json","groundcrew-mods-v2.json","fixes-catalog.json","fixes-catalog.json.sig",
               "delta.json","artifacts.json","openwtlauncher.exe","wop.fc.zip","wop.fc.adapter.zip",
               "openwtfixes.exe","groundcrew.fixes.v1_0_2.zip"}
    DOC = re.compile(r"(?:read[ _-]?me|license|credits|changelog|说明|使用说明|安装说明|必读|请先阅读|自述|更新日志)(?:[ _-](?:cn|zh|en|中文|english))?(?:\.txt|\.md)?",re.I)
    RESERVED = re.compile(r"(?:con|aux|prn|nul|conin\$|conout\$|com[1-9¹²³]|lpt[1-9¹²³])(?:\..*)?",re.I)

    class Reject(Exception): pass
    class Route(Reject): pass

    def need(ok,msg):
        if not ok:
            raise Reject(msg)

    def digest(b):
        return hashlib.sha256(b).hexdigest()

    def safe(path):
        parts=path.split("/")
        need(len(path.encode())<=220 and len(parts)<=12,"路径过长或层级过深")
        for p in parts:
            need(p and p==p.strip() and not p.endswith(".") and p.isprintable()
                 and not any(c in p for c in '\\:*?"<>|~') and not RESERVED.fullmatch(p)
                 and unicodedata.normalize("NFC",p)==p,"不安全的相对路径")
        return parts

    def text(raw):
        need(b"\x00" not in raw,"需要文本文件")
        try:
            return raw.decode("utf-8-sig")
        except UnicodeDecodeError:
            return raw.decode("gbk")

    def blk(raw):
        need(len(raw)<=4*MIB,"BLK 过大")
        s=text(raw)
        need(not re.search(r'(?i)\b(?:dofile|loadfile|scripting|scripts|scriptPath|import|require|dependencies|external|extends|include_once)\b|[a-z]:[/\\]|\.(?:lua|xml|json|csv|vromfs|dxp|fsb|webp|mp3|ogg|wav)\b',s),"存在未核实的外部依赖")
        need(not re.search(r'(?i)(?:\binclude\b|#include|import\s+|require\s*\(|\b(?:script|scriptfile|dependency|dependencies|preset|texturefile)\b|https?://|\.\.[/\\]|\.(?:nut|das|py|js|dll|exe|blk|bank|vromfs|grp|bin)\b)',s),
             "BLK 含外部引用、预设或脚本，需人工核对")
        return s

    def classify(files,z):
        ignored=[]
        items=[]
        for path,i in files.items():
            parts=path.split("/")
            if DOC.fullmatch(parts[-1]):
                need(i.file_size<=256*1024,"说明文件过大")
                text(z.read(i))
                ignored.append(path)
            else:
                items.append((parts,i))
        need(items,"没有可转换资源")
        # Only remove common packaging, never a resource directory or a sibling payload.
        for _ in range(8):
            if any(len(p)<2 or p[0].casefold() in ROOTS for p,_ in items) or len({p[0] for p,_ in items})!=1:
                break
            need(items[0][0][0].casefold() not in SPECIAL,"外包装含特殊清单名")
            items=[(p[1:],i) for p,i in items]
        need(all(len(p)>=2 and p[0].lower() in ROOTS for p,_ in items),"未知目录、代码、裸文件或额外依赖")
        need(len({p[0].lower() for p,_ in items})==1,"请分开导入不同类型的资源")
        kind,asset,root=ROOTS[items[0][0][0].lower()]
        data={}
        for parts,i in items:
            path="/".join([root,*parts[1:]])
            suffix=path.rsplit(".",1)[-1].lower()
            if kind=="skin":
                need(len(parts)>=3 and suffix in TEXTURES|{"blk"},"涂装必须位于 UserSkins 子目录内，且仅含 BLK 和材质")
            elif kind=="sound":
                need(len(parts)==3 and parts[1].lower()=="mod" and suffix=="bank","仅支持 sound/mod/*.bank")
                path="sound/mod/"+parts[-1]
            elif kind=="sight":
                raise Reject("请使用瞄具专用识别")
            else:
                need(len(items)==1 and len(parts)==2 and suffix=="blk","只支持单个自包含 UserMissions/*.blk")
            need(suffix!="blk" or i.file_size<=4*MIB,"BLK 过大")
            raw=z.read(i)
            need(len(raw)==i.file_size and not raw.startswith((b"MZ",b"PK\x03\x04",b"\x7fELF",b"#!")),"内容异常或嵌套程序")
            data[path]=raw
        if kind=="skin":
            descriptors=[p for p in data if p.lower().endswith(".blk")]
            need(len(descriptors)==1 and len(descriptors[0].split("/"))==3,"只支持单套涂装及一个顶层 BLK")
            main=descriptors[0]
            s=blk(data[main])
            refs=re.findall(r'(?i)\bto\s*:\s*t\s*=\s*"([^"]+)"',s)
            need(refs and len(refs)==len(re.findall(r'(?i)\bto\s*:',s)) and re.search(r'(?i)\breplace_tex\s*\{',s),"无法确认涂装材质声明")
            wanted={main}
            for ref in refs:
                safe(ref)
                wanted.add(main.rsplit("/",1)[0]+"/"+ref)
            need(wanted==set(data),"材质缺失、路径不一致或存在未引用的文件")
        if kind=="mission":
            s=blk(next(iter(data.values())))
            need(not re.search(r'(?i)\.(?:dds[x]?|png|jpe?g|avif|tga)\b|tank_?sight_?presets?|customSight|sightPreset',s),"不支持预设或附属图")
            need(re.search(r'\bmission_settings\s*\{',s),"没有任务声明")
        return kind,asset,dict(sorted(data.items())),sorted(ignored)


    with zipfile.ZipFile(io.BytesIO(blob)) as z:
        rows=z.infolist()
        need(3<=len(rows)<=65 and rows[0].filename=='mod.json','涂装条目数异常')
        imgs={}
        for row in rows[1:]:
            path=safe(row.filename)
            need(len(path)>=3 and path[0]=='UserSkins' and row.compress_type==0 and
                 0<row.file_size==row.compress_size and row.file_size<=32*(1<<20),'涂装路径异常')
            imgs[row.filename]=row
        kind,_,data,ignored=classify(imgs,z)
        need(kind=='skin' and not ignored and len(rows)==len(data)+1,'涂装含额外文件')
    h=hashlib.sha256()
    for name,b in data.items():
        leaf=name.lower()
        if leaf.endswith('.dds'):need(len(b)>=128 and b[:8]==b'DDS |\0\0\0','DDS 文件头异常')
        elif leaf.endswith('.tga'):need(len(b)>=18 and b[2] in (1,2,3,9,10,11) and b[16] in (8,15,16,24,32),'TGA 文件头异常')
        elif leaf.endswith(('.jpg','.jpeg')):need(b.startswith(b'\xff\xd8\xff'),'JPG 文件头异常')
        elif leaf.endswith('.png'):need(b.startswith(b'\x89PNG\r\n\x1a\n'),'PNG 文件头异常')
        else:need(leaf.endswith('.blk'),'未核实的涂装材质')
        h.update(name.encode()+b'\0'+hashlib.sha256(b).digest())
    need(mid=='live_skin_'+h.hexdigest()[:20],'涂装标识异常')
    manifest=dict(apiVersion=2,id=mid,name=('涂装 · '+next(iter(data)).split('/')[1])[:96],
                  version='1.0.0',defaultEnabled=False,dependencies=[],assets={'skins':list(data)})
    canonical=io.BytesIO()
    with zipfile.ZipFile(canonical,'w') as z:
        for name,raw in [('mod.json',json.dumps(manifest,ensure_ascii=False,indent=2).encode()),*data.items()]:
            z.writestr(zipfile.ZipInfo(name),raw)
    need(canonical.getvalue()==blob,'仅支持原样转换的纯涂装包')
    return data

def launch_origin(root,raw,mgr,saved,installed,doc):
    # Only called by preview-launch/confirm-launch. Never used to authorize writes.
    cfg=mgr.loader.config(root)
    prior=strict_object(saved[CONFIG]) if saved[CONFIG] else {'apiVersion':1,'enabled':{}}
    flags=prior.get('enabled')
    need(type(flags)==dict and set(flags)<={OWNER,NOTICE} and all(type(v)==bool for v in flags.values())
         and flags.get(OWNER,True) is True and same_json(prior,{'apiVersion':1,'enabled':flags}),'原配置含未核实的选择')
    original={'apiVersion':1,'enabled':{**flags,OWNER:True}}
    need(sha(encoded(original))==installed[CONFIG] and cfg['enabled'].get(OWNER) is True
         and encoded(cfg)==raw[CONFIG] and same_json({**cfg,'enabled':flags},prior),'安装配置不匹配')
    # Before this install, only a clean state or the verified immediate upgrade chain is eligible.
    if flags or saved[RECEIPT]:
        kind=classify(hashes(saved))
        need(kind=='clean' or PAIRED.get(kind) in ('2.1.2','2.1.3') and saved[RECEIPT],'原配套状态不匹配')
        olddoc=strict_object(saved[REG])
        need(set(olddoc['loaded'])=={n for n,v in flags.items() if v}
             and not olddoc['conflicts'] and all(r['id'] in flags and not r.get('error') for r in olddoc['report']),
             '原登记含其他模组或错误')
    sources=mgr.sources_for(root)
    base={MOD:sources[MOD]}
    extra={}
    active={OWNER}
    if NOTICE in flags or NOTICE in cfg['enabled'] or NOTICE_ZIP in sources:
        state=cfg['enabled'].get(NOTICE)
        need(type(state)==bool and sources.get(NOTICE_ZIP)==root/NOTICE_PATH
             and (NOTICE in doc['loaded'])==state,'低清提示登记不一致')
        assert_file(root/NOTICE_PATH)
        value=notice_hash(root)
        need(value in NOTICE_PINS,'低清提示包未获核验')
        if NOTICE not in flags:proof(root,raw[RECEIPT],value)
        else:base[NOTICE_ZIP]=sources[NOTICE_ZIP]
        extra[NOTICE]=value
        if state:active.add(NOTICE)
    return original,base,extra,active

def launch_view(root,mgr,original,base,extra,installed):
    def cold(src,cfg):
        d,r,_=mgr.preview(root,sources=src,settings=cfg,isolated=True)
        verify_preview(mgr,d,r)
        need(not d['conflicts'],'存在原生冲突')
        return d
    old=cold(base,original)
    if not extra:return old
    need(sha(encoded(old))==installed[REG],'无法复核含低清提示的原始登记')
    selected={**original,'enabled':{**original['enabled'],NOTICE:mgr.loader.config(root)['enabled'][NOTICE]}}
    view=cold({**base,NOTICE_ZIP:root/NOTICE_PATH},selected)
    need(set(view['loaded'])=={n for n,on in selected['enabled'].items() if on},'低清提示冷预演不符')
    return view

def projection_selection(root,raw,mgr,doc,rows):
    need(protected(root)[0]==16 and strict_object(read(root/(FIXSTORE+'installed.json')))['version']=='0.1.8','仅支持正式 018')
    version,saved,installed=install_history(root,raw)
    need(version==VERSION and all(digest(raw[n])==installed[n] for n in PATHS if n not in (REG,CONFIG)),'配套变化')
    need(not doc['conflicts'] and (encoded(doc)==raw[REG] or inert_report(root,raw,doc,mgr)) and active(doc),'登记不符')
    original,base_src,extra_digest,base_active=launch_origin(root,raw,mgr,saved,installed,doc)
    ids=sorted(r['id'] for r in rows if r['id'] not in (OWNER,NOTICE))
    visuals=[x for x in ids if re.fullmatch('live_(sight|skin)_[a-f0-9]{20}',x)]
    vehicles=sorted(set(ids)-set(visuals))
    need(visuals and 1<=len(ids)<=48 and len(rows)==len(set(ids))+1+len(extra_digest) and len(ids)==len(set(ids))
         and len(vehicles)<=16 and all(x not in (OWNER,NOTICE,'core') and not x.startswith('live_')
             and re.fullmatch('[a-z0-9][a-z0-9_.-]{0,63}',x) for x in vehicles),'需要独立瞄具、涂装或原生载具')
    src=mgr.sources_for(root)
    keys={x+'.zip' for x in ids}
    need(set(src)-{'settings'}=={MOD}|keys|{n+'.zip' for n in extra_digest},'存在额外来源')
    cfg=mgr.loader.config(root)
    switches=cfg['enabled']
    need(set(switches)==set(ids)|{OWNER}|set(extra_digest),'配置不匹配')
    need(all(not r.get('error') and not r.get('missing') and r['enabled'] is switches[r['id']]
             and type(r['enabled'])==bool and r['source']==r['id']+'.zip' for r in rows),'来源或开关不符')
    enabled=[x for x in ids if switches[x]]
    need(enabled and set(doc['loaded'])==set(enabled)|base_active and len(doc['loaded'])==len(enabled)+len(base_active),'加载集合异常')
    def cold(s,c):
        d,r,_=mgr.preview(root,sources=s,settings=c,isolated=True)
        verify_preview(mgr,d,r)
        return d
    old=launch_view(root,mgr,original,base_src,extra_digest,installed)
    current=cold(src,cfg)
    # The SDK remembers unmounted vehicles. Only exact inert rows may be
    # removed in the comparison copy; they remain bound in the raw digest.
    live=doc['missingResources']
    absent=live.keys()-current['missingResources'].keys()
    prior_missing=strict_object(saved[REG])['missingResources'] if saved[REG] else {}
    extra=absent-prior_missing.keys()
    need(len(extra)<=128,'卸载记录过多')
    for rid in extra:
        item=live[rid]
        owner=item['owner']
        need(mgr.loader.mod_graph.valid(owner) and (owner not in switches or (owner in vehicles and not switches[owner])) and owner not in ('core',NOTICE)
             and item['type']=='vehicle' and independent_resource(mgr,owner,rid,item)
             and rid not in doc['resources'] and not doc['reverse'].get(rid) and not doc.get('missingOptional',{}).get(rid)
             and item['nativeId'] not in doc['units'] and not any(x.get('owner')==owner or rid in x.get('required',[])
                 or rid in x.get('optional',[]) for x in doc['resources'].values()),'卸载历史仍有引用或来源异常')
    compared={**doc,'missingResources':{k:v for k,v in live.items() if k not in extra}}
    if extra_digest:need(same_json(current,compared),'含低清提示的当前冷预演不符')
    else:old=sight_history(mgr,saved,installed,old,current,compared,ids)
    if vehicles or extra or encoded(doc)!=raw[REG]:
        need(independent_launch(root,raw,mgr,doc,rows,visuals=visuals),'不能核实载具或卸载历史的独立性')
    doc=compared
    if vehicles:
        old=cold({k:v for k,v in src.items() if k not in {x+'.zip' for x in visuals}},
                 {**cfg,'enabled':{k:v for k,v in switches.items() if k not in visuals}})
        doc=current
    picks=[x for x in enabled if x in visuals]
    tanks=[x for x in enabled if x in vehicles]
    delta={k for k in set(doc)|set(old) if not same_json(doc.get(k),old.get(k))}
    need(delta<={'loaded','assets','fingerprint','report'} and
         set(doc.get('assets',{}))==set(old.get('assets',{}))|set(picks) and
         all(doc['assets'][k]==v for k,v in old.get('assets',{}).items()) and
         [x for x in doc['loaded'] if x not in visuals]==old['loaded'] and
         [r for r in doc['report'] if r['id'] not in visuals]==old['report'],'存在资源以外的变化')
    from core import asset_projector
    full=asset_projector.inputs(root,doc,[])
    base=asset_projector.inputs(root,old,[])
    projected=[a for a in full['assets'] if a['owner'] in visuals]
    native=[a for a in full['assets'] if a['owner'] not in visuals]
    need(same_json({**full,'assets':native},base) and all(a['owner'] in tanks and
         a['kind'] in ('models','textures','dynModelDesc') and not a['native']
         for a in native+full['fragments']),'载具资源投影不独立')
    expected={}
    digests={}
    size=0
    for mid in ids:
        key=mid+'.zip'
        need(src[key]==root/'Mod'/key,'非标准路径')
        if mid in vehicles:
            assert_file(src[key])
            with src[key].open('rb') as f:digests[mid]=hashlib.file_digest(f,'sha256').hexdigest()
            continue
        skin=mid.startswith('live_skin_')
        limit=(64 if skin else 16)*(1<<20)
        blob=guarded_bytes(src[key],limit)
        size+=len(blob)
        need(size<=256*(1<<20),'单次资源复核超过 256 MiB')
        digests[mid]=sha(blob)
        data=checked_skin(blob,mid) if skin else checked_sights(root,blob,mid)
        if switches[mid]:
            for name,b in data.items():
                _,scope,leaf=name.split('/',2)
                target=('UserSkins/mod_'+mid+'_'+scope+'/'+leaf if skin else 'UserSights/'+scope+'/mod_'+mid+'_'+leaf)
                need(target.casefold() not in expected and not os.path.lexists(check_path(root/'client'/target)),'投影冲突')
                expected[target.casefold()]=(mid,key,'skins' if skin else 'sights',name,target,sha(b),digests[mid])
        del data,blob
    for a in projected:
        need(not a['native'] and a['owners']==[a['owner']] and
             expected.pop(a['target'].casefold(),None)==tuple(a[k] for k in ('owner','package','kind','source','target','sha256','archive')),'投影不符')
    need(not expected,'缺少投影')
    return picks,tanks,{**digests,**extra_digest}

def sight_gate(root,raw,mgr,doc,rows,status,out,request):
    import time
    op,token=request
    ids=[];tanks=[];native=[];waiting=[]
    if any(row['id'].startswith('live_') for row in rows):
        ids,tanks,digests=projection_selection(root,raw,mgr,doc,rows)
    else:
        native,waiting,digests=native_data_selection(root,raw,mgr,doc,rows)
    idle(root)
    inventory=mgr.sources_for(root)
    need(local_files(root)==raw and not os.path.lexists(root/LOCK) and same_json(mgr.preview(root)[0],doc)
         and {k:v for k,v in inventory.items() if k!='settings'}=={**{mid+'.zip':root/'Mod'/(mid+'.zip') for mid in digests},MOD:root/'Mod'/MOD},'选择变化')
    for mid,val in digests.items():fixed(root,'Mod/'+mid+'.zip',val)
    tick=int(time.monotonic())
    preview=op=='preview-launch'
    if not preview:need(re.fullmatch('[a-f0-9]{64}',token or ''),'确认无效')
    stamp=f'{tick:016x}' if preview else token[:16]
    proof=stamp+sha(encoded(['084r4',native,waiting,tanks,stamp,os.getppid(),str(root),protected(root),mode_proof(),hashes(raw),ids,digests,
                             status['combo_sha256'],status['state'],validate_options(root)]))[:48]
    out.update(nativeIds=native,waitingIds=waiting,resourceIds=ids,vehicleIds=tanks,reasonCode='independent_visuals',launchProof='independent_visuals')
    if NOTICE in digests:
        need(digests[NOTICE] in NOTICE_PINS,'低清提示未核实')
        out.update(noticeVerified=True,noticeEnabled=NOTICE in doc['loaded'])
    if preview:
        need(token is None,'预览参数无效')
        return finish(out,op,'仅本次继续启动？',token=proof,selectionVerified=False)
    need(op=='confirm-launch' and token==proof and 0<=tick-int(stamp,16)<=180,'选择已变化或预览过期')
    return finish(out,status['state'],'已复核本次独立资源。',selectionVerified=True)


# SPDX-License-Identifier: GPL-3.0-only
# Exact native inactive rows from the independent vehicle fixtures. No package
# execution, no owner-only allowance and no changes to the persisted registry.
INERT_PINS={
    'b9e4e3f0c423fa0f20869210be6cc17fb76eb0392a28704d764782706b9487df',
    '461d5cbac6383fd1e0705d2be7bda2608aafb997623adff38a8b616096c0ff26'
}

# SPDX-License-Identifier: GPL-3.0-only
# Digests only authorize comparison of complete inactive SDK history groups,
# never activation of an archive. The active selection uses protocol checks.
INERT_GROUPS={
    '99d3bea64f98e8b8da92cbf368fd64c158ffa28792df04aaa6bc9670332826db',
    '97cc79537eddbd10a44d93bfc978cda0ef7539b8e2e636fd6032fab432b26fe2',
    'c1380c7fb5d6459c95bd12b173b3047d1de2609c87fc340e253934c9690edd62',
    '1b9c241605ba382efa3558a4c1809e1b6a695373d7f2d307badcf96e0d14ece6',
    '460915fe1a8672145797eb652875153ed72d9c9b7f96e1347a89917ac39134a1'
}
def inert_groups(doc,cold):
    missing=doc['missingResources']
    extra=missing.keys()-cold['missingResources'].keys()
    need(len(extra)<=128,'卸载历史过多')
    groups={}
    for k in extra:
        r=missing[k]
        need(r['owner'] not in doc['loaded'] and k not in doc['resources'] and not doc.get('reverse',{}).get(k)
             and not doc.get('missingOptional',{}).get(k) and r.get('nativeId') not in doc['units']
             and not any(k in a.get('required',[]) or k in a.get('optional',[]) for a in doc['resources'].values()),
             '卸载记录仍有活动引用')
        groups.setdefault(r['owner'],{})[k]=r
    for group in groups.values():
        need(sha(json.dumps(group,sort_keys=True,separators=(',',':'),ensure_ascii=False).encode()) in INERT_GROUPS,
             '卸载历史未核实，请先检查模组')
    normalized={**doc,'missingResources':{k:r for k,r in missing.items() if k not in extra}}
    if encoded(normalized)!=encoded(cold):
        # SDK reintroduces a reviewed stock vehicle at the tail after unmount.
        # Compare exactly one such move. No edits to the live document.
        original=cold['missingResources']
        rid=next(reversed(normalized['missingResources']))
        item=original.get(rid,{})
        need(item.get('type')=='vehicle' and item.get('reviewed') is True and
             item['owner'] not in doc['loaded'] and item['nativeId'] not in doc['units']
             and not doc.get('reverse',{}).get(rid) and not doc.get('missingOptional',{}).get(rid),
             '原生历史顺序异常')
        replay=dict(original)
        replay[rid]=replay.pop(rid)
        need(encoded(normalized)==encoded({**cold,'missingResources':replay}),'登记与独立原生预演不符')
    return groups

def inert_native_tail(root,raw,doc):
    disk=strict_object(raw[REG])
    if encoded(disk)!=raw[REG] or not disk['report']:return False
    mid=disk['report'][-1]['id']
    if mid in doc['loaded'] or not any(r['owner']==mid for r in doc['missingResources'].values()):return False
    group={k:v for k,v in doc['missingResources'].items() if v['owner']==mid}
    need(sha(json.dumps(group,sort_keys=True,separators=(',',':'),ensure_ascii=False).encode()) in INERT_GROUPS,'未知卸载来源')
    version=json.loads(read(root/'manifests/2.63/vehicles.json'))['packages'].get(mid,{}).get('version','')
    ghost=dict(id=mid,source=mid,enabled=False,missing=True,name=mid,version=version,error='模组文件缺失',dependencies=[])
    return encoded({**doc,'report':[*doc['report'],ghost]})==raw[REG]

def native_data_selection(root,raw,mgr,doc,rows):
    need(protected(root)[0]==16 and strict_object(read(root/(FIXSTORE+'installed.json')))['version']=='0.1.8','需要综合补丁 0.1.8')
    version,saved,installed=install_history(root,raw)
    need(version==VERSION and all(digest(raw[k])==installed[k] for k in PATHS if k not in (REG,CONFIG)),'配套文件变化')
    cfg=mgr.loader.config(root)
    switches=cfg['enabled']
    original,base_src,extra_digest,base_active=launch_origin(root,raw,mgr,saved,installed,doc)
    ids=set(switches)-{OWNER,NOTICE}
    sources=mgr.sources_for(root)
    need(0<len(ids)<=32 and len(rows)==len(ids)+1+len(extra_digest) and {r['id'] for r in rows}==set(switches)
         and set(sources)=={n+'.zip' for n in switches} and all(sources[n+'.zip']==root/'Mod'/(n+'.zip') for n in switches)
         and all(re.fullmatch('[a-z0-9][a-z0-9_.-]{0,63}',n) and n not in ('core',NOTICE)
                 and not n.startswith(('live_','wop.fc.')) for n in ids),'无法核实模组来源或组合')
    def cold(s,c):
        d,r,_=mgr.preview(root,sources=s,settings=c,isolated=True)
        verify_preview(mgr,d,r)
        return d
    old=launch_view(root,mgr,original,base_src,extra_digest,installed)
    need(bool(extra_digest) or sha(encoded(old))==installed[REG],'无法复核原始安装状态')
    fresh=cold(sources,cfg)
    inert_groups(doc,fresh)
    need(raw[REG]==encoded(doc) or inert_native_tail(root,raw,doc),'登记变动无法确认')
    for k in ('apiVersion','mechanics','aiDoctrine','patches','loadOrder','conflictResolutions','conflicts','compatMode','modSettings'):
        need(same_json(old.get(k),doc.get(k)),'发现脚本、设置或冲突变化')
    need(not doc['conflicts'] and [r for r in doc['report'] if r['id'] in (OWNER,NOTICE)]==old['report'] and
         all(doc['resources'].get(k)==v for k,v in old['resources'].items()),'原 AI 声明变化')
    for rid,item in doc['resources'].items():
        name=item['owner']
        if name in (OWNER,NOTICE,'core'):
            need(name=='core' or old['resources'].get(rid)==item,'额外 AI 声明')
            continue
        need(name in ids and name in doc['loaded'] and rid.startswith(name+'.') and rid==item['id']
             and item['type'] in ('vehicle','weapon.aam','weapon.agm','mount.variant') and not item.get('optional')
             and all(x.startswith(('core.',name+'.')) and x in doc['resources'] for x in item['required']),
             '存在未核实的资源依赖或覆盖')
        if item['type']=='vehicle':
            n=item['nativeId']
            need(mgr.loader.owns_vehicle(name,n) and doc['units'][n]['modId']==name,'载具归属不符')
    digests={}
    live=[];pending=[];targets=set()
    for r in rows:
        n=r['id']
        if n in (OWNER,NOTICE):continue
        m=r['manifest']
        key=n+'.zip'
        need(r['source']==key and r['enabled'] is switches[n] and type(switches[n])==bool and
             not r.get('error') and not r.get('missing') and not r.get('_backendScripts')
             and not m.get('dependencies') and m.get('apiVersion') in (1,2)
             and set(m)<=set('apiVersion id name version description defaultEnabled vehicles nativeFiles assets localization compatibility dependencies provides'.split())
             and set(m.get('assets',{}))<={'models','textures','dynModelDesc'}
             and (m.get('vehicles')=='vehicles.json' or m.get('provides')),'只支持独立载具及声明式挂载包')
        for decl in m.get('provides',[]):
            need(decl['type'] in ('vehicle','weapon.aam','weapon.agm','mount.variant') and decl['id'].startswith(n+'.')
                 and set(decl)<={'id','type','source','required','nativeId','data'},'模组声明不受支持')
        for f in m.get('nativeFiles',[]):
            target=f['target']
            prefix='mod_'+n.replace('.','_')
            need(target not in targets and (target.startswith('gamedata/weapons/'+prefix+'/')
                 or target.startswith('gamedata/flightmodels/'+prefix+'_')),'原生文件目标与包不匹配或重复')
            targets.add(target)
            need(m.get('vehicles') and set(f)=={'source','target'} and '..' not in f['target']
                 and re.fullmatch('gamedata/(weapons/mod_[a-z0-9_]+/[a-zA-Z0-9_.-]+|flightmodels/mod_[a-z0-9_]+)\\.blk',f['target']),
                 '不支持的原生文件目标')
        p=sources[key]
        assert_file(p)
        with p.open('rb') as handle:
            h=hashlib.file_digest(handle,'sha256').hexdigest()
            handle.seek(0)
            with zipfile.ZipFile(handle) as z:
                need(all(re.fullmatch(r'[^\\:]+\.(?:json|blk|csv|grp|bin|avif|md|txt)',f.filename,re.I)
                         and not f.filename.startswith('/') and '..' not in f.filename.split('/')
                         for f in z.infolist()),'包中含未核实的文件')
        digests[n]=h
        if not switches[n]:
            need(n not in doc['loaded'],'停用包仍在加载')
        elif r.get('waitingFor'):
            held=doc['activation'][n]['suspended']
            need(n not in doc['loaded'] and n not in doc.get('assets',{}) and m.get('vehicles') and held
                 and all(x['code']=='shared_asset_unavailable' and x['modId']==n for x in held.values())
                 and set(r['waitingFor'])=={x['missingRef'] for x in held.values()},'等待资源状态不符')
            pending.append(n)
        else:
            need(n in doc['loaded'] and n not in doc.get('activation',{}) and r.get('_resources'),'部分资源未正常加载')
            live.append(n)
    need((live or pending) and set(doc['loaded'])==base_active|set(live) and set(doc.get('activation',{}))==set(pending)
         and all(u['modId'] in live for u in doc['units'].values()),'原生选择变化')
    from core import asset_projector
    proj=asset_projector.inputs(root,doc,[])
    for x in proj['assets']+proj['fragments']:
        need(x['owner'] in live and x['package']==x['owner']+'.zip' and not x['native']
             and x['kind'] in ('models','textures','dynModelDesc') and x['archive']==digests[x['owner']],
             '载具投影目标或摘要不符')
    return sorted(live),sorted(pending),{**digests,**extra_digest}


def empty_return(root,raw,mgr):
    # Explicit rollback only, never used to authorize toggles/updates.
    version,saved,installed=install_history(root,raw)
    need(version==VERSION and classify(hashes(saved))=='clean' and saved[RECEIPT] is None
         and strict_object(read(root/(FIXSTORE+'installed.json')))['version']=='0.1.8'
         and protected(root)[0]==16,'不符合空库回退条件')
    need(all(digest(raw[n])==installed[n] for n in PATHS if n!=REG),'安装后文件已变化')
    cfg=mgr.loader.config(root)
    need(encoded(cfg)==raw[CONFIG] and same_json(cfg,{'apiVersion':1,'enabled':{OWNER:True}}),'模组配置不符')
    if saved[CONFIG]:need(same_json(strict_object(saved[CONFIG]),{'apiVersion':1,'enabled':{}}),'原选择非空')
    src=mgr.sources_for(root)
    need({k:v for k,v in src.items() if k!='settings'}=={MOD:root/PKG},'还有其他模组')
    live,rows,_=mgr.preview(root)
    verify_preview(mgr,live,rows)
    cold,checks,_=mgr.preview(root,sources=src,settings=cfg,isolated=True)
    verify_preview(mgr,cold,checks)
    need(len(rows)==len(checks)==1 and rows[0]['id']==OWNER and rows[0]['source']==MOD
         and not live['conflicts'] and live['loaded']==[OWNER] and not rows[0].get('error')
         and rows[0].get('enabled') is True,'原生加载集合异常')
    prior=strict_object(saved[REG]) if saved[REG] else {}
    need(not any(prior.get(k) for k in ('loaded','resources','conflicts','report','reverse','units')),'原登记非空')
    history=prior.get('missingResources',{})
    base=cold['missingResources']
    if sha(encoded(cold))!=installed[REG]:
        need(history and all(same_json(history.get(k),v) for k,v in base.items()),'基础资源不符')
        cold={**cold,'missingResources':history|base}
    need(sha(encoded(cold))==installed[REG],'无法重演配套安装登记')
    base=cold['missingResources']
    missing=live['missingResources']
    additions=missing.keys()-base.keys()
    inert_groups(live,cold)
    disk=strict_object(raw[REG])
    need(encoded(disk)==raw[REG],'登记格式不符')
    if raw[REG]!=encoded(live):
        name=disk['report'][-1]['id']
        need(re.fullmatch('live_(skin|sight)_[a-f0-9]{20}',name) or inert_native_tail(root,raw,live),'未知的卸载来源')
        ghost=dict(id=name,source=name,enabled=False,missing=True,name=name,version='',error='模组文件缺失',dependencies=[])
        need(inert_native_tail(root,raw,live) or encoded({**live,'report':[*live['report'],ghost]})==raw[REG],'卸载记录异常')
    else:need(additions,'没有可核实的卸载差异')
    need(local_files(root)==raw and src==mgr.sources_for(root) and encoded(native_view(mgr,root,src,cfg))==encoded(live),
         '复核期间选择变化')
    return saved


def inspect_status(root,request=None):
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
            changed_selection=False
            if kind in PAIRED and synced:
                try:
                    load_install(root,raw)
                    out['canRollback']=True
                except (OtherSelection,ConfigForm) as e:
                    changed_selection=isinstance(e,OtherSelection)
                    out['rollbackReason']=str(e)
                    reason=independent_launch(root,raw,mgr,doc,rows) or current_only(root,raw,mgr,doc,rows)
                    if reason:
                        out['launchProof']=reason
                        out['selectionVerified']=True
                except Exception as e:out['rollbackReason']=str(e)[:300]
            if kind=='paired' and not out.get('canRollback') and raw[REG] and len(rows)==1 and active(doc):
                try:empty_return(root,raw,mgr)
                except (ValueError,KeyError,TypeError,IndexError):pass
                else:out.update(historyRollback=True,selectionVerified=True,launchProof='emptyReplay',rollbackReason='')
            if kind=='clean':
                if ours:return finish(out,'unsupported_install','检测到其他路径的同名模组。',error=True,installed=True)
                return finish(out,'not_installed','未安装火控模组。',active=False)
            if len(ours)!=1 or ours[0].get('version')!=out['version']:
                return finish(out,'conflict','无法在原生清单中唯一识别当前包。')
            if kind in NATIVE:
                return finish(out,'missing_adapter','普通包已安装，缺少匹配的核心适配器，完整火控未生效。',active=False)
            if kind in PAIRED and not raw[RECEIPT]:
                return finish(out,'missing_receipt','配套文件完整但缺少安装回执，不能自动回退。')
            visual_ghost=bool(kind=='paired' and not synced and raw[REG] and
                any(re.fullmatch('live_(sight|skin)_[a-f0-9]{20}',x) for x in doc['loaded'])
                and not out.get('selectionVerified') and inert_report(root,raw,doc,mgr))
            if kind=='paired' and not synced and raw[REG] and len(rows)>1 and not out.get('selectionVerified') and inert_native_tail(root,raw,doc):visual_ghost=True
            if visual_ghost and not request:
                return finish(out,'registry_pending','载具已移除，启动前需重新核实资源。',visualReview=True)
            if not synced and not visual_ghost and not out.get('selectionVerified'):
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
            if request and kind=='paired' and ((synced and changed_selection) or visual_ghost) and not out.get('selectionVerified') and not out['canRollback']:
                return sight_gate(root,raw,mgr,doc,rows,status,out,request)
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
        cli.add_argument('action',choices=['status','prelaunch','preflight','install','preview-rollback','rollback','recover','preview-cleanup','cleanup','preview-launch','confirm-launch',*ENV_OPS])
        cli.add_argument('--root',type=Path,required=True)
        cli.add_argument('--packages',type=Path,default=HERE.parent/'delivery')
        cli.add_argument('--token')
        args=cli.parse_args()
        with contextlib.redirect_stdout(sys.stderr):
            if args.action in ENV_OPS:result=env_dispatch(args.root,args.action,args.token)
            elif args.action in ('preview-launch','confirm-launch'):
                result=inspect_status(args.root,(args.action,args.token))
                need(result['ok'] and result.get('reasonCode')=='independent_visuals' and
                     result['launchAllowed']==(args.action=='confirm-launch'),result.get('message','无法核验'))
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
