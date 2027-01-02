# SPDX-License-Identifier: GPL-3.0-only
"""Two offline display switches. Never run a client, edit an account or replace a client archive."""
import contextlib, csv, hashlib, io, json, os, stat, sys, tempfile, uuid, zipfile
from pathlib import Path

_tools=Path(__file__).resolve().parent
sys.path.insert(0,str(_tools if (_tools/'layout.py').is_file() else _tools/'pair'))
from layout import HERE, VERSION, split_composer
ROOT = Path.cwd()
BUILD = '2.63.0.32-9501ac2dfa2269b3'
PUBLISHED = '8a17b83ca0632056455f4dabd1dc57e7891f9223256349ed8d7d6adf87d44041'
VIDEO = 'client/video/gaijin_logo.ivf'
HELD = VIDEO + '.groundcrew-off'
VIDEO_SHA = '2783d581e46991231f6ba2f1d861de7ae2d507b6001077315df4103e65f3bf7f'
OWNER = 'groundcrew.hide_model_notice'
ZIP = 'Mod/' + OWNER + '.zip'
CONFIG = 'Mod/config.json'
REGISTRY = 'work/mod-runtime/registry.json'
LANG = 'lang.vromfs.bin'
TARGET = 'lang/menu.csv'
ORIGINAL = '51a7932a038bfb16e8a6a426af59af5f9538c962272a9fbcc0f2640abe7f7191'
MASKED = '041009b77eea91feda91f3680c153fe5dffaf1c55d587db453fc9ff9f7f18997'
META = '9bf769992657ead55b725edbd26aad023d4de59fcf808a5da49ccaf0cfbb1fde'
LOCK = 'work/release-263.lock'
BLOCKERS = ('work/offline263-active.request','work/update-txn','work/mod-runtime/pending-change',
            'work/mod-mount-live','work/standalone-patch-txn','work/decals-1.8.lock',
            'work/groundcrew-hq/txn','.wop-launcher/standalone/pending.json')
PAIR = {'core/session_composer.py':'a451e0dda1d6225e5c550f8f7ef98f7466305c060be04b7f841b02788588917d',
        'core/wop_firecontrol.py':'e1345d6cfc879958f4765ccd5f51098c609b859e16d7fd4093c3db627816d5c9',
        'Mod/wop.fc.zip':'74cf5b388e58a5cde1ec262d556e5e01f45dff297f88e0b02d9a9759eecf62fb'}

def require(ok, reason):
    if not ok:
        raise ValueError(reason)

def sha(data):
    return hashlib.sha256(data).hexdigest() if data is not None else None

def encoded(obj):
    return json.dumps(obj,ensure_ascii=False,separators=(',',':'),sort_keys=True).encode()

def path(name):
    p=ROOT
    for part in name.split('/'):
        require(part and part not in ('.','..') and not any(c in part for c in ':\\'), '路径异常')
        p=p/part
        if os.path.lexists(p):
            s=p.lstat()
            require(not s.st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT and
                    (stat.S_ISDIR(s.st_mode) or stat.S_ISREG(s.st_mode) and s.st_nlink==1),'发现链接或共享文件，已停止')
    return p

def read(name,limit=32<<20):
    p=path(name)
    if not p.exists():
        return None
    require(p.is_file() and p.stat().st_size<=limit,'文件类型或大小异常 '+name)
    return p.read_bytes()

def idle():
    require(not any(os.path.lexists(path(n)) for n in (LOCK,*BLOCKERS)),'游戏或其他操作正在运行，请退出后刷新')

def host():
    require(sys.platform=='win32' and ROOT.resolve()==ROOT and not str(ROOT).startswith('\\\\'),'请选择本机普通目录')
    idle()
    raw=read('manifests/published.json')
    require(sha(raw)==PUBLISHED,'仅支持已核验的 OpenWT 1.0.2 构建')
    manifest=json.loads(raw)
    client=read('manifests/client.json')
    require(sha(client)==manifest['files']['manifests/client.json'],'客户端清单已变更')
    info=json.loads(client)
    require(info.get('openwtVersion')=='1.0.2' and info.get('buildId')==manifest['buildId']==BUILD
            and info.get('clientBuild')=='2.63.0.32' and info.get('launcherInterface')=='openwt-v3','构建不匹配')
    require(path('work').is_dir(),'缺少 OpenWT 工作目录')
    for file in ('backend/mod_transaction.py','backend/mod_loader.py','runtime/python/python.exe'):
        require(sha(read(file))==manifest['files'][file],'原生组件已更改 '+file)
    return manifest

def logo_state():
    video,held=read(VIDEO,4<<20),read(HELD,4<<20)
    require((video is None)!=(held is None),'片头缺失或存在同名备份')
    require(sha(held if held is not None else video)==VIDEO_SHA,'片头不是已核验原件')
    meta=path(HELD if video is None else VIDEO).stat()
    require(not meta.st_file_attributes & stat.FILE_ATTRIBUTE_READONLY,'片头文件只读')
    return video is None,sha(encoded([video is None,meta.st_ino,meta.st_mtime_ns]))

def logo_change(on,token):
    idle()
    fd=os.open(path(LOCK),os.O_CREAT|os.O_EXCL|os.O_WRONLY|os.O_TEMPORARY)
    try:
        require(not any(os.path.lexists(path(p)) for p in BLOCKERS),'操作被占用')
        old,now=logo_state()
        require(now==token and old!=on,'片头状态已变化，请刷新')
        before,after=(path(VIDEO),path(HELD)) if on else (path(HELD),path(VIDEO))
        original=before.stat()
        before.rename(after)  # Windows fails if the destination exists.
        try:
            require(logo_state()[0]==on and os.path.samestat(original,after.stat()),'片头回读失败')
        except Exception:
            require(not os.path.lexists(before) and os.path.samestat(original,after.stat()) and
                    sha(read(HELD if on else VIDEO))==VIDEO_SHA,'片头被外部更改，已保留现场')
            after.rename(before)
            raise
    finally:
        os.close(fd)

def verify_modules(manifest):
    import engine
    engine.host(ROOT)
    live=engine.local_files(ROOT)
    kind=engine.classify(engine.hashes(live))
    if kind in engine.PAIRED:
        engine.load_install(ROOT,live)
    for file in ('backend/mod_manager.py','backend/mod_graph.py','backend/mod_import.py',
                 'backend/save_migration.py','core/mod_conflicts.py','core/mod_overrides.py','tools/wtvromfs.py'):
        require(sha(read(file))==manifest['files'][file],'原生组件已更改 '+file)
    composer='core/session_composer.py'
    physical=read(composer)
    plain,_=split_composer(physical)
    paired=sha(plain)!=manifest['files'][composer]
    if paired:
        legacy={'core/session_composer.py':'85f16c8e390af51a16a2bc26e6b386306b1603c22098a1cdac5c4b4823fd80e0',
                'core/wop_firecontrol.py':'acf6e07dba9c612f4df83448780b7128dcdd99f531e49ca4b58a5dec95d1c03d',
                'Mod/wop.fc.zip':'cebda3f752402a6fc27e11a47e88c26f5f9fbd5f2c787002c76d84f0ec82adb5'}
        actual={n:sha(plain if n==composer else read(n)) for n in PAIR}
        # QuickBundle stages these pinned resources together, outside the game.
        pins=json.loads((HERE/'pins.json').read_bytes())
        require(pins['buildId']==BUILD and pins['version']==VERSION=='2.3.0','快捷工具版本不匹配')
        previous=(pins['prior140'],pins['prior200'],pins['prior201'],pins['prior210'],pins['prior211'],pins['prior212'],pins['prior213'])
        require(tuple(p['version'] for p in previous)==('1.4.0','2.0.0','2.0.1','2.1.0','2.1.1','2.1.2','2.1.3'),'旧版快捷工具指纹不匹配')
        accepted=(PAIR,
            *({composer:p['composer'],'core/wop_firecontrol.py':p['helper'],'Mod/wop.fc.zip':p['package']} for p in previous),
            {composer:pins['composer'],'core/wop_firecontrol.py':pins['helper'],'Mod/wop.fc.zip':pins['artifacts']['wop.fc.zip']})
        require(actual in (*accepted,legacy),'当前会话合成器未适配')
        paired=actual in accepted
    require(sha(read('client/'+LANG))==manifest['core'][LANG],'语言包已变化，不修改提示')
    return paired,sha(physical)

def menu(raw):
    import wtvromfs as v
    archive=v.parse_archive_bytes(raw)
    require(not archive.warnings and not v.checksum_problems(archive),'语言包校验失败')
    entries=[e for e in archive.inner.entries if e.name==TARGET.encode()]
    require(len(entries)==1,'未找到唯一菜单文本')
    e=entries[0]
    return archive.inner_bytes[e.offset:e.offset+e.size]

def build_package(target):
    raw=menu(read('client/'+LANG))
    require(sha(raw)==ORIGINAL,'菜单文本版本不匹配')
    lines=raw.splitlines(keepends=True)
    prefix=b'"low_quality_model_in_hangar";'
    hits=[i for i,line in enumerate(lines) if line.startswith(prefix)]
    require(len(hits)==1,'低清提示键异常')
    i=hits[0]
    line=lines[i]
    cols=next(csv.reader([line.decode()],delimiter=';'))
    lines[i]=prefix+b';'.join(['"\u200b"'.encode()]*(len(cols)-1))+line[len(line.rstrip(b'\r\n')):]
    content=b''.join(lines)
    meta=encoded(dict(apiVersion=2,id=OWNER,name='地勤站 · 关闭低清模型提示',version='0.1.0',
        description='仅隐藏低清模型提示文字，不改变画质或资源。',dependencies=[],provides=[
        dict(type='archive.override',id='notice',data=dict(archive='lang',source='notice.csv',target=TARGET))]))
    require(sha(content)==MASKED and sha(meta)==META,'提示补丁自检失败')
    with zipfile.ZipFile(target,'x') as z:
        for name,data in [('mod.json',meta),('notice.csv',content)]:
            z.writestr(zipfile.ZipInfo(name),data,compress_type=zipfile.ZIP_DEFLATED)

def check_package(raw):
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        require(sorted(z.namelist())==['mod.json','notice.csv'] and not z.comment,'同名模组内容异常')
        for n,h,size in [('mod.json',META,343),('notice.csv',MASKED,6483494)]:
            i=z.getinfo(n)
            require(i.file_size==size and not i.flag_bits&1 and sha(z.read(n))==h,'同名模组已被修改')

def snapshot():
    return {k:read(k) for k in (CONFIG,REGISTRY,ZIP)}

def guard_doc(doc,on):
    entries=[x for x in doc.get('archiveOverrides',[]) if x.get('archive')==LANG and x.get('target')==TARGET]
    require((OWNER in doc.get('loaded',[]))==on,'提示包未实际加载')
    if on:
        require(len(entries)==1 and entries[0].get('owner')==OWNER and entries[0].get('sha256')==MASKED,'菜单语言覆盖冲突')
    else:
        require(not entries,'已有其他模组修改菜单语言')

def notice_state(manifest):
    paired,identity=verify_modules(manifest)
    import mod_manager as mgr
    snap=snapshot()
    if snap[ZIP] is not None:
        check_package(snap[ZIP])
    doc,rows,_=mgr.preview(ROOT)
    matches=[r for r in rows if r.get('id')==OWNER or str(r.get('source','')).casefold()==Path(ZIP).name.casefold()]
    require(not mgr.mc.blocked(doc.get('conflicts',[])),'请先处理模组冲突')
    if snap[ZIP] is None:
        require(not matches and OWNER not in mgr.loader.config(ROOT)['enabled'],'同名模组残留，请先处理')
        active=False
    else:
        require(len(matches)==1 and matches[0].get('source')==Path(ZIP).name and matches[0]['id']==OWNER
                and not matches[0].get('error'),'提示包来源或状态异常')
        active=bool(matches[0]['enabled'])
    guard_doc(doc,active)
    if snap[REGISTRY] is not None:
        prior=mgr.loader.registry(ROOT)
        guard_doc(prior,active)
        require(prior.get('fingerprint')==doc.get('fingerprint'),'模组索引已变化，请通过原生管理器重新检查')
    else:
        require(not active,'未找到有效的已加载记录')
    receipt=read('work/groundcrew-wop.fc/installed.json',65536)
    token=sha(encoded([[k,sha(v)] for k,v in snap.items()]+[sha(encoded(doc)),paired,sha(receipt),identity]))
    require(identity==sha(read("core/session_composer.py")),"合成器状态变化，请刷新")
    return active,token,paired,identity

def restore(old,after,folder):
    # Never overwrite a concurrent change or interfere with a pending native transaction.
    idle()
    now=snapshot()
    require(all(now[k] in (old[k],after[k]) for k in old),'检测到外部改动，保留备份')
    for name in (ZIP,CONFIG,REGISTRY):
        if now[name]==old[name]:
            continue
        p=path(name)
        require(read(name)==after[name],'回退前文件已变化')
        if old[name] is None:
            p.rename(folder/('reverted-'+p.name))
        else:
            tmp=folder/('restore-'+p.name)
            tmp.write_bytes(old[name])
            require(read(name)==after[name],'回退时发现外部改动')
            os.replace(tmp,p)
    require(snapshot()==old,'原状态复核失败')

def verify_composition(on):
    from core.session_composer import SessionComposer
    plan=SessionComposer(ROOT).compose()
    require(plan.get('ok') and plan.get('state')=='ready','原生会话合成未完成')
    raw=plan.get('extras',{}).get(LANG)
    require(raw is not None or not on,'提示包未被原生会话采用')
    require(sha(menu(raw if raw is not None else read('client/'+LANG)))==(MASKED if on else ORIGINAL),
            '会话菜单内容未生效')

def notice_change(manifest,on,token):
    current,now,paired,identity=notice_state(manifest)
    require(now==token and current!=on,'模组或配置已变化，请刷新')
    import mod_manager as mgr
    old=snapshot()
    receipt=read('work/groundcrew-wop.fc/installed.json',65536)
    if paired or receipt is not None:
        require(paired and receipt is not None,'火控回执异常，请先检查火控')
        # Load only our staged companion. Never resolve a bridge from the game.
        import engine as bridge
        bridge.host(ROOT)
        before_pair=bridge.local_files(ROOT)
        bridge.load_install(ROOT,before_pair)
        if old[ZIP] is not None:
            require(sha(old[ZIP]) in bridge.NOTICE_PINS and type(mgr.loader.config(ROOT)['enabled'].get(OWNER)) is bool,
                    '提示模组版本不匹配，未做更改')
    with tempfile.TemporaryDirectory(dir=path('work'),prefix='quick-') as stage:
        cfg=mgr.loader.config(ROOT)
        sources=mgr.sources_for(ROOT)
        data=old[ZIP]
        action='enable' if on else 'disable'
        key=OWNER
        if data is None:
            require(on,'找不到提示包')
            src=Path(stage)/Path(ZIP).name
            build_package(src)
            data=src.read_bytes()
            check_package(data)
            action='install';key=str(src)
            sources[src.name]=src
        if paired:require(sha(data) in bridge.NOTICE_PINS,'提示包校验失败，未做更改')
        plan=mgr.manage(ROOT,action,key)
        require(plan.get('ok') and not plan.get('waiting') and not plan.get('mountChanges') and
                not (set(plan.get('removed',[])+plan.get('added',[]))-{OWNER}),plan.get('error') or '会影响其他模组，已取消')
        require(isinstance(plan.get('accounts'),dict) and plan['accounts'].get('affected')==0,'存档影响预检未通过')
        cfg['enabled'][OWNER]=on
        doc,rows,_=mgr.preview(ROOT,sources=sources,settings=cfg)
        guard_doc(doc,on)
        if paired:
            prior=json.loads(old[REGISTRY])
            require(set(prior['loaded'])-{OWNER}==set(doc['loaded'])-{OWNER},'会影响火控或其他模组，未做更改')
        native=lambda obj:(json.dumps(obj,ensure_ascii=False,indent=2)+'\n').encode()
        after={CONFIG:native(cfg),REGISTRY:native(doc),ZIP:data}
        require(snapshot()==old,'预览后配置已更改')
        folder=path('.wop-launcher/quick-backups/'+uuid.uuid4().hex)
        folder.mkdir(parents=True)
        for name,raw in old.items():
            if raw is not None:
                (folder/Path(name).name).write_bytes(raw)
        (folder/'receipt.json').write_bytes(encoded(dict(build=BUILD,pair=sha(receipt),files={k:[sha(old[k]),sha(after[k])] for k in old})))
        idle()
        require(snapshot()==old and receipt==read('work/groundcrew-wop.fc/installed.json',65536),'备份后配置已更改')
        require(sha(read('core/session_composer.py'))==identity,'合成器状态变化，请刷新')
        if paired:require(before_pair==bridge.local_files(ROOT),'火控状态已变化，请刷新')
        try:
            done=mgr.manage(ROOT,action,key,apply=True,token=plan['token'])
            require(done.get('ok') and snapshot()==after,'原生管理器提交结果与预检不符')
            require(not any(m.get('error') for m in done['mods'] if m['id']==OWNER),'原生管理器未确认提示包')
            if paired:
                live=bridge.local_files(ROOT)
                require(live=={**before_pair,CONFIG:after[CONFIG],REGISTRY:after[REGISTRY]},'火控文件发生变化')
                bridge.load_install(ROOT,live)
            verify_composition(on)
            checked=notice_state(manifest)
            require(checked[0]==on and checked[3]==identity,'开关状态复核失败')
        except Exception as exc:
            try:
                restore(old,after,folder)
            except Exception as rollback:
                raise ValueError('未自动回退：'+str(rollback)+'。备份位于 '+folder.relative_to(ROOT).as_posix()) from exc
            raise ValueError('操作未生效，已回退。'+str(exc)[:170]) from exc
    return folder.relative_to(ROOT).as_posix()

def run(req):
    op=req.get('op')
    require((op=='state' and set(req)=={'op'}) or
            (op in ('logo','notice') and set(req)=={'op','on','token'} and type(req['on'])==bool and
             isinstance(req['token'],str) and len(req['token'])==64),'无效的快捷设置请求')
    sys.path[:0]=[str(path(x)) for x in ('tools','backend')]+[str(ROOT)]
    manifest=host()
    import mod_transaction
    with mod_transaction.locked(ROOT):
        idle()
        if op=='state':
            status={}
            for key,get in [('logo',logo_state),('notice',lambda:notice_state(manifest))]:
                try:
                    value=get()
                    status[key]=dict(on=value[0],token=value[1],paired=len(value)>2 and value[2])
                except Exception as ex:
                    status[key]=dict(error=str(ex)[:180] or '无法核验')
            return status
        if op=='logo':
            logo_change(req['on'],req['token'])
            return dict(on=req['on'])
        backup=notice_change(manifest,req['on'],req['token'])
        return dict(on=req['on'],backup=backup)

if __name__=='__main__':
    try:
        result=run(json.loads(sys.stdin.buffer.read()))
        print(json.dumps(dict(ok=True,**result),ensure_ascii=False))
    except Exception as exc:
        print(json.dumps(dict(ok=False,error=str(exc)[:420]),ensure_ascii=False))
        raise SystemExit(1)
