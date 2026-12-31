"""OpenWT standalone data installer. No file inside the ZIP is executed."""
import sys

# OpenWT's embedded Python also lists backend/ in its ._pth file. Only use its
# standard library for this process, including during recovery after an upgrade.
sys.path[:] = [p for p in sys.path if p.lower().rstrip("\\/").endswith(("runtime\\python","runtime\\python\\dlls","runtime\\python\\lib")) or not sys.flags.isolated]
import contextlib
import hashlib
import json
import os
import re
import shutil
import stat
import time
import uuid
import zipfile
from compression import zstd
from pathlib import Path

ZIP_SHA = "49e723ee5bd8902c2d7de08f6237ac2091f9f8dab1f2ca624ca64561e383291d"
MANIFEST_SHA = "e93aefb4b2b0f25ae7c0d0d6e39ffbae3678f826c7f1fb6370a4322f5d8c4b0e"
LANG_OLD = "1cc474d6991d2b5a0f3baffcd071c234a368b611846fa838bbdc3246b56dac94"
LANG_NEW = "be15ffaacb9e57b61870bb11f876b73ed8015ff2848d4ecd6d28c41c53dd7d39"
COMPOSER = "core/session_composer.py"
LANG = "client/lang.vromfs.bin"
CLIENT = "manifests/client.json"
PUBLISHED = "manifests/published.json"
FINAL = "2.63.0.32-9501ac2dfa2269b3"
BUILDS = {"2.63.0.32-187c05985299eb5c","2.63.0.32-550262407c1d96ad",FINAL}
STORE = ".wop-launcher/standalone"
BASE = json.loads(r'''@BASE_TABLE@''')
BLOCKERS = ("work/update-txn","work/mod-runtime/pending-change","work/mod-mount-live",
            "work/standalone-patch-txn","work/offline263-active.request","work/decals-1.8.lock")


def insist(ok, reason):
    if not ok:
        raise ValueError(reason)


def emit(**message):
    print(json.dumps(message,ensure_ascii=False),flush=True)


def progress(label, percent):
    emit(label=label,percent=percent)


def sha(blob):
    return hashlib.sha256(blob).hexdigest()


def read_json(path,limit=4194304):
    insist(path.stat().st_size<=limit,"文件超出大小限制 "+path.name)
    return json.loads(path.read_bytes())


def file_hash(p):
    if not p.exists():
        return None
    insist(p.is_file() and p.stat().st_nlink==1,"不支持文件链接或目录 "+str(p))
    with p.open("rb") as f:
        return hashlib.file_digest(f,"sha256").hexdigest()


def relative(name):
    insist(isinstance(name,str) and len(name)<=245 and not re.search(r'[\\:*?"<>|\x00-\x1f~]',name),"拒绝异常路径")
    for part in name.split("/"):
        insist(part and part==part.strip() and not part.endswith(".") and not re.match(
            r"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)",part,re.I),"拒绝异常路径 "+name)


def safe(root,name):
    relative(name)
    path=root
    for piece in name.split("/"):
        path=path/piece
        try:
            attrs=path.lstat().st_file_attributes
        except FileNotFoundError:
            continue
        insist(not attrs & stat.FILE_ATTRIBUTE_REPARSE_POINT,"不支持重解析点 "+str(path))
    return path


def atomic(path, data):
    path.parent.mkdir(parents=True,exist_ok=True)
    tmp=path.with_name(uuid.uuid4().hex+".pending")
    try:
        with tmp.open("xb") as f:
            f.write(json.dumps(data,ensure_ascii=False,sort_keys=True).encode())
            f.flush()
            os.fsync(f.fileno())
        os.replace(tmp,path)
    finally:
        tmp.unlink(missing_ok=True)


def check_idle(root):
    for block in BLOCKERS:
        insist(not safe(root,block).exists(),"请先退出游戏、还原挂载或完成原有事务："+block)


@contextlib.contextmanager
def locked(root):
    check_idle(root)
    path=safe(root,"work/release-263.lock")
    path.parent.mkdir(exist_ok=True)
    fd=os.open(path,os.O_CREAT | os.O_EXCL | os.O_TEMPORARY | os.O_WRONLY)
    try:
        check_idle(root)
        yield
    finally:
        os.close(fd)


def table(raw, index):
    insist(sha(raw)==MANIFEST_SHA,"此独立升级清单未核准，禁止写入")
    m=json.loads(raw)
    insist(m["kind"]=="openwt.standalone-patch" and m["schema"]==1 and m["toBuildId"]==FINAL,"不支持的独立升级格式")
    ops={op["path"]:op for op in m["operations"]}
    insist(set(ops)==set(BASE) and len(ops)==139 and all(op["method"]=="zstd-replace" for op in ops.values()),"文件白名单不一致")
    insist(ops[LANG]["to_sha256"]==LANG_NEW,"新版语言包与已验证版本不一致")
    spec=m["decalCache"]
    insist(sha(index)==spec["indexSha256"],"贴花索引校验失败")
    textures=json.loads(index)
    insist(len(textures)==spec["fileCount"]==8130 and sum(r[0] for r in textures.values())==spec["bytes"],"贴花索引长度不符")
    return m,ops,textures


def cache_name(key):
    insist(re.fullmatch(r"[a-z2-7]{32}-[a-z2-7]{1,8}",key),"无效贴花键")
    return "client/cache/content/"+key[:2]+"/"+key[2:]+".ddsx"


def inspect_zip(file):
    insist(os.fstat(file.fileno()).st_size==694722519,"升级 ZIP 大小不匹配。仅支持核准的 OpenWT 1.0.2 原始差分 ZIP。")
    progress("验证独立升级包 SHA-256",1)
    insist(hashlib.file_digest(file,"sha256").hexdigest()==ZIP_SHA,"来源未核准或 ZIP 已更改，拒绝安装")
    file.seek(0)
    z=zipfile.ZipFile(file)
    names=set()
    for e in z.infolist():
        relative(e.filename)
        insist(e.filename.casefold() not in names and not e.is_dir() and e.filename==e.orig_filename
               and not stat.S_ISLNK(e.external_attr>>16) and not e.flag_bits&1,"升级包路径重复、加密或含链接")
        names.add(e.filename.casefold())
    insist(len(names)==148 and sum(x.file_size for x in z.infolist())<=720000000,"升级包目录不符")
    raw=z.read("patch-manifest.json")
    index=z.read("payloads/decal-index.json")
    manifest,ops,textures=table(raw,index)
    for name,op in ops.items():
        relative(name)
        insist(z.getinfo(op["payload"]).file_size==op["payload_size"],"缺少完整数据 "+name)
    return z,raw,index,manifest,ops,textures


def fc_status(root):
    cfg=safe(root,"Mod/config.json")
    active=read_json(cfg).get("enabled",{}).get("wop.fc") if cfg.exists() else None
    src=safe(root,"Mod/wop.fc.zip")
    folder=safe(root,"Mod/wop.fc/mod.json")
    version=""
    try:
        if folder.exists():
            version=read_json(folder).get("version","")
        elif src.is_file():
            with zipfile.ZipFile(src) as z:
                if z.getinfo("mod.json").file_size<1048576:
                    version=json.loads(z.read("mod.json")).get("version","")
    except Exception:
        version="未知"
    return dict(version=version,enabled=active)


# GC102-054. This is not an alternate general installer. Never infer a
# replacement from any package other than the existing pinned standalone ZIP.
REPAIR_NAMES=frozenset(("client/win64/aces.exe","client/gui.vromfs.bin","backend/maps.py",
                        "backend/service.py","core/reactive_gui.py",PUBLISHED))
REPAIR_BLOCKS=(STORE+"/pending.json","work/groundcrew.fixes.v1_0_2/installed.json",
               "work/groundcrew-wop.fc/installed.json","core/wop_firecontrol.py",
               "work/groundcrew-hq/txn")


def repair_idle(root):
    check_idle(root)
    for n in REPAIR_BLOCKS:
        p=safe(root,n)
        try:p.lstat()
        except FileNotFoundError:continue
        raise ValueError("检测到补丁、配套或未完成的事务，不能进行单文件修复。")


def plain_path(path):
    insist(path.is_absolute() and re.fullmatch("[A-Za-z]:",path.drive)
           and ".." not in path.parts and path==path.resolve(strict=True),"修复仅支持本机原始路径")
    for p in (*reversed(path.parents),path):
        st=p.lstat()
        insist(not st.st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT,"修复路径含链接")
    return st


def repair_identity(root,name,digest):
    insist(name in REPAIR_NAMES and (digest is None or digest==BASE[name]),"修复文件不在允许范围内")
    dst=safe(root,name)
    parent=plain_path(dst.parent)
    insist(stat.S_ISDIR(parent.st_mode) and parent.st_dev==root.stat().st_dev,"修复目标目录异常")
    try:st=dst.lstat()
    except FileNotFoundError:
        insist(digest is None,"原文件已变化，请重新预览")
        return [parent.st_dev,parent.st_ino,None]
    insist(digest is not None and stat.S_ISREG(st.st_mode) and st.st_nlink==1
           and not st.st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT,
           "修复目标已变化或存在链接，请重新预览")
    return [parent.st_dev,parent.st_ino,st.st_ino,st.st_size,st.st_mtime_ns,st.st_ctime_ns]


def repair_plan(root,current,changed,verified,retained,missing,free,size):
    if verified or retained or missing or len(changed)!=1 or free<size:return None
    name=changed[0]
    if name not in REPAIR_NAMES or current[name] not in (None,BASE[name]):return None
    repair_idle(root)
    return repair_identity(root,name,current[name])


def hold(stack,path,directory=False,rename=False):
    # Use Windows handles to deny writes to verified data and prevent moving
    # parent directories. Source and destination of the atomic rename must
    # permit delete sharing. Never follow a final reparse point.
    import _winapi
    st=plain_path(path)
    if directory:insist(stat.S_ISDIR(st.st_mode),"修复目录异常")
    else:insist(stat.S_ISREG(st.st_mode) and st.st_nlink==1,"修复文件含链接或不是普通文件")
    h=_winapi.CreateFile(str(path),0 if directory else _winapi.GENERIC_READ,
                         3 if directory else (5 if rename else 1),0,3,
                         0x00200000 | (0x02000000 if directory else 0),0)
    stack.callback(_winapi.CloseHandle,h)
    insist(os.path.samestat(st,plain_path(path)),"修复路径发生变化")


def repair_commit(root,z,ops,tex,before,report,fault):
    name,=report["changed"]
    old=before[name]
    op=ops[name]
    target=op["to_sha256"]
    dst=safe(root,name)
    identity=repair_identity(root,name,old)
    binding=dict(current=before,cache=[],fc=report["fc"],build=FINAL,folder=str(root),
                 action="repair",archive=ZIP_SHA,identity=identity,name=name)
    insist(sha(json.dumps(binding,sort_keys=True).encode())==report["token"],"修复目标身份已变化")
    backup_dir=STORE+"/repairs/"+uuid.uuid4().hex
    repair_idle(root)
    with contextlib.ExitStack() as handles:
        for p in reversed(dst.parents):
            if p!=p.parent:hold(handles,p,True)
        old_handle=handles.enter_context(contextlib.ExitStack())
        if old is not None:hold(old_handle,dst)
        # Create and pin one directory at a time. No last/pending pointers,
        # no cleanup traversal and no reliance on an older backup tree.
        prefix=""
        for part in backup_dir.split("/"):
            prefix=(prefix+"/" if prefix else "")+part
            p=safe(root,prefix)
            p.mkdir(exist_ok=prefix!=backup_dir)
            hold(handles,p,True)
        stage=safe(root,backup_dir+"/payload.part")
        progress("核验单文件修复数据",55)
        total=0
        with z.open(op["payload"]) as source,zstd.ZstdFile(source,"rb") as stream,stage.open("xb") as f:
            while chunk:=stream.read(1024*1024):
                total+=len(chunk)
                insist(total<=op["to_size"],"修复文件展开长度异常")
                f.write(chunk)
            f.flush()
            os.fsync(f.fileno())
        hold(handles,stage,rename=True)
        insist(total==op["to_size"] and file_hash(stage)==target,"单文件修复数据不匹配")
        if old is not None:
            progress("备份并核对原文件",66)
            prefix=backup_dir+"/old"
            for part in ("",*name.split("/")[:-1]):
                if part:prefix+="/"+part
                p=safe(root,prefix)
                p.mkdir()
                hold(handles,p,True)
            backup=safe(root,backup_dir+"/old/"+name)
            copy_checked(dst,backup,old)
            hold(handles,backup)
            insist(file_hash(backup)==old,"旧文件备份不匹配")
        record=dict(action="repair",build=FINAL,archive=ZIP_SHA,path=name,before=old,after=target)
        receipt=safe(root,backup_dir+"/intent.json")
        with receipt.open("xb") as f:
            f.write(json.dumps(record,sort_keys=True).encode())
            f.flush()
            os.fsync(f.fileno())
        hold(handles,receipt)
        insist(read_json(receipt)==record,"修复记录核对失败")
        if fault:fault("staged",0)
        progress("提交前复核本体与贴花",79)
        repair_idle(root)
        for key,(length,h) in tex.items():
            p=safe(root,cache_name(key))
            insist(p.stat().st_size==length and file_hash(p)==h,"贴花状态已变化，请重新预览")
        for n,expected in before.items():
            if n!=name:insist(file_hash(safe(root,n))==expected,"本体已变化，请重新预览 "+n)
        insist(fc_status(root)==report["fc"],"模组状态已变化，请重新预览")
        if fault:fault("before-replace",0)
        repair_idle(root)
        insist(file_hash(safe(root,backup_dir+"/payload.part"))==target,"暂存件已变化")
        insist(file_hash(safe(root,name))==old and repair_identity(root,name,old)==identity,
               "目标文件已变化，请重新预览")
        # A missing target must never replace a newly appeared file. On Windows
        # os.rename fails if it already exists. No multi-file rollback required.
        old_handle.close()  # Windows cannot replace a destination with an open handle.
        if old is None:os.rename(stage,dst)
        else:os.replace(stage,dst)
        if fault:fault("after-replace",0)
        insist(file_hash(safe(root,name))==target,"修复后文件已变化，请保留现场并重新核对")
    progress("单文件修复完成",100)
    return dict(message="已核验并修复 "+name+"。原升级备份和撤销记录保持不变。",
                backup=backup_dir,warnings=report["warnings"],repair=True,changed=[name])


def preview(root,z,m,ops,tex,verified=None):
    check_idle(root)
    insist(not safe(root,STORE+"/pending.json").exists(),"上次更新未完成，请先恢复")
    client=read_json(safe(root,CLIENT))
    build=client["buildId"]
    insist(client.get("launcherInterface")=="openwt-v3" and client.get("clientBuild")==m["toClientBuild"]
           and client.get("openwtVersion") in ("1.0.1","1.0.2") and build in BUILDS,"当前客户端构建不在已验证范围内")
    insist((client["openwtVersion"]=="1.0.2")==(build==FINAL),"版本和构建号不匹配")
    current={}
    retained=[]
    warnings=[]
    conflicts=[]
    blocked=[]
    changed=[]
    progress("比对本地构建与 139 个目标文件",6)
    size=0
    for name,op in ops.items():
        path=safe(root,name)
        old=current[name]=file_hash(path)
        if old==op["to_sha256"]:
            continue
        if build==FINAL and verified and old is not None and verified.get(name)==old:
            retained.append(name)
            continue
        changed.append(name)
        if old is not None:
            size+=path.stat().st_size
        if old!=BASE[name] and not (build==FINAL and name in REPAIR_NAMES and old is None):
            if name==LANG and old==LANG_OLD:
                conflicts.append(name+"　旧载具名称修复会由新版内置修复接替")
            elif name==COMPOSER:
                conflicts.append(name+"　本地合成器有改动，升级将替换")
            elif name in (LANG,"client/game.vromfs.bin","client/gui.vromfs.bin"):
                blocked.append(name+"　自定义资源或个人贴花与已验证基线不同，已停止以防覆盖")
            else:
                conflicts.append(name+("　未找到旧文件" if old is None else "　有本地修改，将先备份再替换"))
        size+=op["to_size"]
    fc=fc_status(root)
    if build!=m["fromBuildId"] and build!=FINAL:
        warnings.append("当前构建不同于包内声明的来源。此兼容覆盖包已经按目标文件逐项检查。")
    if retained:warnings.append("已保留通过核验的游戏版本补丁文件。")
    if build!=FINAL and (fc["version"] or fc["enabled"] or any(COMPOSER in c for c in conflicts)):
        warnings.append("wop.fc "+str(fc["version"] or "版本未知")+("（已启用）" if fc["enabled"] else "")+
                        " 可能失效。模组和开关原样保留，升级后请使用与 1.0.2 匹配的适配版。")
    if build!=FINAL and current[LANG]==LANG_NEW:
        warnings.append("本机已经包含新版语言包，将跳过该文件。")
    missing=[]
    for i,(key,(n,h)) in enumerate(tex.items()):
        if i%1000==0:progress("检查已有贴花缓存 "+str(i)+"/8130",9+i//1000)
        path=safe(root,cache_name(key))
        if not path.exists():missing.append(key);size+=n
        elif path.stat().st_size!=n or file_hash(path)!=h:raise ValueError("同名缓存内容不同，已保留并停止 "+key)
    if build==FINAL and missing:
        blocked.append("目标版本已安装。请使用贴花管理器补齐缓存，不重复执行整包升级。")
    size+=128*1024**2
    free=shutil.disk_usage(root).free
    if free<size:blocked.append("剩余磁盘空间不足。")
    changelog=z.read("更新日志.md").decode("utf-8-sig")
    snap=dict(current=current,cache=missing,fc=fc,build=build,folder=str(root))
    repair=None
    if build==FINAL and changed:
        repair=repair_plan(root,current,changed,verified,retained,missing,free,size)
        if repair is None:
            blocked.append("当前已是目标构建，但文件不同，禁止重复覆盖后续本地修改。")
        else:
            insist(not blocked and not conflicts,"另有未解决的修复冲突")
            name=changed[0]
            warnings.append(("缺失文件，将从已核准的差分 ZIP 补齐 " if current[name] is None
                            else "检测到 1.0.1 原件，将先备份再修复 ")+name+"。仅修复此文件，原升级撤销记录保持不变。")
            snap.update(action="repair",archive=ZIP_SHA,identity=repair,name=name)
    token=sha(json.dumps(snap,sort_keys=True).encode())
    report=dict(kind=m["kind"],source=build,declared=m["fromBuildId"],target=FINAL,version=m["openwtVersion"],
                installedVersion=client["openwtVersion"],changed=changed,decals=len(missing),required=size,free=free,
                fc=fc,warnings=warnings,conflicts=conflicts,blocked=blocked,log=changelog,hash=ZIP_SHA,token=token,
                already=not changed and not missing and build==FINAL)
    if repair is not None:report.update(repair=True,repairMissing=current[name] is None)
    return report,current,set(missing)


def write_blob(dst,blob):
    dst.parent.mkdir(parents=True,exist_ok=True)
    with dst.open("xb") as f:
        f.write(blob)


def copy_checked(src,dst,digest):
    dst.parent.mkdir(parents=True,exist_ok=True)
    with src.open("rb") as inp,dst.open("xb") as out:
        shutil.copyfileobj(inp,out,1024*1024)
        out.flush()
        os.fsync(out.fileno())
    insist(file_hash(dst)==digest,"备份校验失败 "+str(src))


def stage_all(root,tid,z,m,ops,textures,before,missing):
    for i,(name,op) in enumerate(ops.items()):
        if i%8==0:progress(f"验证并暂存替换数据 {i}/139",18+i//9)
        digest=op["to_sha256"]
        dst=safe(root,tid+"/stage/"+name)
        dst.parent.mkdir(parents=True,exist_ok=True)
        total=0
        with z.open(op["payload"]) as raw,zstd.ZstdFile(raw,"rb") as stream,dst.open("xb") as out:
            while chunk:=stream.read(1024*1024):
                total+=len(chunk)
                insist(total<=op["to_size"],"展开长度异常 "+name)
                out.write(chunk)
        insist(total==op["to_size"] and file_hash(dst)==digest,"目标校验失败 "+name)
        if digest==before[name]:
            dst.unlink()
        elif before[name] is not None:
            copy_checked(safe(root,name),safe(root,tid+"/old/"+name),before[name])
    staged=lambda key: safe(root,tid+"/stage/"+key) if before[key]!=ops[key]["to_sha256"] else safe(root,key)
    for name in (CLIENT,PUBLISHED):
        insist(read_json(staged(name))["buildId"]==FINAL,"构建数据不符")
    pub=read_json(staged(PUBLISHED))
    insist(pub["core"]["lang.vromfs.bin"]==LANG_NEW,"名称修复发行凭据不符")
    combined=hashlib.sha256()
    with z.open("payloads/decal-textures.bin") as stream:
        for i,(key,(n,h)) in enumerate(textures.items()):
            if i%400==0:progress(f"核验贴花纹理 {i}/8130",35+i//405)
            insist(32<n<=16*1024**2,"纹理长度异常")
            b=stream.read(n)
            combined.update(b)
            insist(len(b)==n and b[:4]==b"DDSx" and sha(b)==h,"贴花校验失败 "+key)
            if key in missing:
                write_blob(safe(root,tid+"/textures/"+key),b)
        insist(not stream.read(1) and combined.hexdigest()==m["decalCache"]["sha256"],"贴花数据包校验失败")


def read_record(root,pointer):
    record=read_json(safe(root,STORE+"/"+pointer+".json"))
    insist(re.fullmatch("[0-9a-f]{32}",record["id"]),"恢复编号无效")
    tid=STORE+"/"+record["id"]
    raw=safe(root,tid+"/receipt.json").read_bytes()
    insist(sha(raw)==record["receipt"],"恢复记录校验失败")
    rec=json.loads(raw)
    m,ops,tex=table(safe(root,tid+"/manifest.json").read_bytes(),safe(root,tid+"/index.json").read_bytes())
    insist(set(rec["before"])==set(ops) and set(rec["missing"])<=set(tex),"恢复范围异常")
    return record,tid,rec,ops,tex


def discard_staged(root,tid,ops,missing):
    # Only disposable files belonging to this transaction. Never traverse
    # directories, touch the old/ backups, or mask a recovery failure.
    for folder,names in (("stage",ops),("textures",missing)):
        for name in names:
            with contextlib.suppress(OSError,ValueError):
                safe(root,tid+"/"+folder+"/"+name).unlink(missing_ok=True)


def restore(root,manual=False):
    pending=safe(root,STORE+"/pending.json")
    insist(not manual or not pending.exists(),"请先恢复未完成的事务")
    record,tid,rec,ops,tex=read_record(root,"last" if manual else "pending")
    paths=[]
    progress("核对备份及后续修改",8)
    for name in ops:
        old=rec["before"][name]
        new=ops[name]["to_sha256"]
        now=file_hash(safe(root,name))
        insist(now==new or (not manual and now==old),"发现升级后的额外改动，未覆盖 "+name)
        if old!=new and old is not None:
            insist(file_hash(safe(root,tid+"/old/"+name))==old,"备份缺失或已损坏 "+name)
        if now!=old:paths.append(name)
    cache=[]
    for i,key in enumerate(rec["missing"]):
        if i%800==0:progress("核对升级新增的贴花缓存",15+i//270)
        path=safe(root,cache_name(key))
        if path.exists() and (manual or not safe(root,tid+"/textures/"+key).exists()):
            insist(file_hash(path)==tex[key][1],"贴花已被外部更改，停止恢复")
            cache.append(key)
    if manual:atomic(pending,record)
    check_idle(root)
    for name in reversed(paths):
        dst=safe(root,name)
        insist(file_hash(dst)==ops[name]["to_sha256"],"文件已被修改 "+name)
        old=rec["before"][name]
        if old is None:
            if not safe(root,tid+"/stage/"+name).exists():dst.unlink()
        else:
            tmp=safe(root,tid+"/"+uuid.uuid4().hex+".restore")
            copy_checked(safe(root,tid+"/old/"+name),tmp,old)
            os.replace(tmp,dst)
        insist(file_hash(dst)==old,"文件恢复失败 "+name)
    for i,key in enumerate(cache):
        if i%800==0:progress("恢复贴花缓存",50+i//170)
        dst=safe(root,cache_name(key))
        insist(file_hash(dst)==tex[key][1],"贴花已更改，停止恢复")
        dst.unlink()
    last=safe(root,STORE+"/last.json")
    if last.exists() and read_json(last)["id"]==record["id"]:last.unlink()
    result=dict(message="已恢复升级前文件及原有语言包。存档和模组未更改。",restored=len(paths),removed=len(cache),backup=tid)
    atomic(safe(root,tid+"/restored.json"),result)
    pending.unlink()
    if not manual:
        discard_staged(root,tid,ops,rec["missing"])
    progress("恢复完成",100)
    return result


def commit(root,z,raw,index,m,ops,tex,before,missing,report,fault=None):
    tid=STORE+"/"+uuid.uuid4().hex
    check_idle(root)
    safe(root,tid).mkdir(parents=True,exist_ok=False)
    try:
        stage_all(root,tid,z,m,ops,tex,before,missing)
    except Exception:
        discard_staged(root,tid,ops,missing)
        raise
    rec=dict(before=before,missing=sorted(missing),source=report["source"],target=FINAL,created=time.time())
    write_blob(safe(root,tid+"/manifest.json"),raw)
    write_blob(safe(root,tid+"/index.json"),index)
    receipt=safe(root,tid+"/receipt.json")
    atomic(receipt,rec)
    record=dict(id=tid.split("/")[-1],receipt=file_hash(receipt),source=report["source"],target=FINAL)
    pending=safe(root,STORE+"/pending.json")
    insist(not pending.exists(),"请先恢复未完成的升级")
    try:
        check_idle(root)
        for name in ops:
            insist(file_hash(safe(root,name))==before[name],"预览后文件变化 "+name)
        insist(fc_status(root)==report["fc"],"备份期间模组状态变化，请重新预览")
    except Exception:
        discard_staged(root,tid,ops,missing)
        raise
    atomic(pending,record)
    try:
        for i,key in enumerate(sorted(missing)):
            if i%500==0:progress(f"安装贴花 {i}/{len(missing)}",56+int(20*i/len(missing)))
            dst=safe(root,cache_name(key))
            dst.parent.mkdir(parents=True,exist_ok=True)
            insist(not dst.exists(),"同名贴花已存在")
            os.rename(safe(root,tid+"/textures/"+key),dst)
            if fault:fault("decal",i)
        check_idle(root)
        order=sorted(report["changed"],key=lambda f:f in (CLIENT,PUBLISHED,"OpenWT.exe","启动器.exe"))
        for i,name in enumerate(order):
            if i%8==0:progress(f"替换并复核 {i}/{len(order)}",76+int(i*14/len(order)))
            source=safe(root,tid+"/stage/"+name)
            dst=safe(root,name)
            dst.parent.mkdir(parents=True,exist_ok=True)
            insist(file_hash(dst)==before[name],"提交期间目标变化 "+name)
            if before[name] is None:os.rename(source,dst)
            else:os.replace(source,dst)
            if fault:fault("op",i)
        progress("核对安装结果",92)
        for name,op in ops.items():
            insist(file_hash(safe(root,name))==op["to_sha256"],"安装后复核失败 "+name)
        for i,(key,(_,digest)) in enumerate(tex.items()):
            if i%1500==0:progress("复核全部贴花纹理",93+i//1400)
            insist(file_hash(safe(root,cache_name(key)))==digest,"贴花复核失败 "+key)
        result=dict(message=f"已升级至 OpenWT 1.0.2。已写入 {len(order)} 个文件，新增 {len(missing)} 份贴花缓存。已核验 139 项和 8130 份纹理。",backup=tid,source=report["source"],target=FINAL,language="内置修复",warnings=report["warnings"])
        atomic(safe(root,tid+"/installed.json"),result)
        atomic(safe(root,STORE+"/last.json"),record)
        pending.unlink()
    except Exception as error:
        try:restore(root)
        except Exception as err:raise ValueError(f"升级中断：{error}。需要手动恢复：{err}") from error
        raise ValueError(f"升级失败，已自动恢复：{error}") from error
    progress("升级完成",100)
    return result


def run(root,mode,path=None,token=None,fault=None):
    insist(sys.platform=="win32" and not root.is_symlink() and not root.is_junction(),"请使用本地 Windows 游戏目录")
    if mode in ("undo","recover"):
        with locked(root):
            return restore(root,mode=="undo")
    insist(mode in ("preview","install","repair") and path.suffix.lower()==".zip","请选择独立升级 ZIP")
    with contextlib.ExitStack() as inputs:
        if mode=="repair":
            hold(inputs,root,True)
            hold(inputs,safe(root,"work"),True)
            hold(inputs,path)
            repair_idle(root)
        file=inputs.enter_context(path.open("rb"))
        z,raw,index,m,ops,tex=inspect_zip(file)
        with z,locked(root):
            snapshot='@SIGNED_TARGETS@'
            trusted=json.loads(snapshot) if mode in ("preview","repair") and snapshot.startswith("{") else None
            report,before,missing=preview(root,z,m,ops,tex,trusted)
            if mode=="preview":return report
            insist(not report["blocked"] and not report["already"],"无法安装或已经是目标版本")
            insist(report["token"]==token,"本地文件、模组或构建发生变化，请重新预览。")
            if mode=="repair":
                insist(report.get("repair") and not trusted and not missing and report["source"]==FINAL,
                       "本次预览不允许单文件修复")
                return repair_commit(root,z,ops,tex,before,report,fault)
            insist(not report.get("repair") and report["source"]!=FINAL,"目标版本不得重复安装，请单独确认修复")
            return commit(root,z,raw,index,m,ops,tex,before,missing,report,fault)


if __name__=="__main__":
    try:
        mode,source,token=sys.argv[1:]
        result=run(Path.cwd(),mode,Path(source),token)
        emit(ok=True,result=result)
    except Exception as err:
        emit(ok=False,error=str(err)[:1500])
        raise SystemExit(1)
