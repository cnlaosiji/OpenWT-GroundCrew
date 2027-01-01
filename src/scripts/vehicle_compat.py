# SPDX-License-Identifier: GPL-3.0-only
"""Offline, data-only OpenWT vehicle ZIP layout adapter. No SDK imports or extraction."""
import argparse
import hashlib
import io
import json
import math
import os
from pathlib import Path
import re
import stat
import struct
import sys
import unicodedata
import zipfile
import zlib

MiB = 1 << 20
LIMIT = 256 * MiB
PROTECTED = set("""
adapter.json patch-manifest.json delta.json fixes.json release.json catalog.json
catalog.json.sig groundcrew-mods.json groundcrew-mods-v2.json artifacts.json
fixes-catalog.json fixes-catalog.json.sig openwtlauncher.exe openwtfixes.exe
wop.fc.zip wop.fc.adapter.zip groundcrew.fixes.v1_0_2.zip
content.hq hq_tex pkg_cockpits pkg_infantry_hq uhq_vehicles uhq_aircraft uhq_environment
""".split())
DANGER = re.compile(r"\.(?:exe|dll|sys|pyd|com|cmd|bat|msi|scr|lnk|url|hta|sh|ps1|vbs|js|jar|pyw?|pyc|nut|das|lua|tpl|wop|openwt|wopidx|openwtidx|sig|pfx|pem|key)(?:\.|$)", re.I)
DEVICE = re.compile(r"(?:con|prn|aux|nul|conin\$|conout\$|com[1-9¹²³]|lpt[1-9¹²³])(?:\..*)?", re.I)
DOC = re.compile(r"(?:read[ _-]?me|license|changelog|credits|说明|安装说明|使用说明|必读)(?:[ _.-](?:zh|cn|en|中文|english))?(?:\.txt|\.md)?", re.I)
ID = re.compile(r"[a-z][a-z0-9_]*(?:\.[a-z0-9_]+)*")
WTX = "检测到 WTX Link 或自定义载具。需要移植载具、挂载、经济或脚本，不能改名直装。"
ASSET_EXT = {"models":(".grp",), "textures":(".dxp.bin",), "dynModelDesc":(".bin",".json",".blk"),
             "riDesc":(".bin",".json",".blk")}
ROOT_KEYS = set("""apiVersion id name version author description github defaultEnabled dependencies
vehicles nativeFiles assets localization ui provides required optional conflicts loadAfter replaces compatibility""".split())
VEHICLE_KEYS = set("""id base displayName silver research battleRating battleRatingsByMode rank nativeFile
extraModules removeModules moduleEconomy techTreeBeside techTreeFolderWith exclusiveText previousUnit
newReleaseBadge gold ammunition aiAllowed weaponModules addModifications bulletsIconParams economySource
mainGunReloadSeconds masterUnit slaveUnits masterModifications shareAddModificationsWithMaster
supportPlaneCount autoLinkSupportPlanes ui localization""".split())
NATIVE = re.compile(r"(?:gamedata/(?:weapons|sensors|flightmodels|units|damage_model|ballistics|explosives|shells|cameras)|missions)/[a-z0-9_./+-]+\.blk")

class Reject(Exception):
    pass

def require(ok, message):
    if not ok:
        raise Reject(message)

def sha(b):
    return hashlib.sha256(b).hexdigest()

def relative(n):
    require(isinstance(n,str) and 0 < len(n.encode()) <= 220 and n.count("/") < 12, "路径过长、过深或为空")
    for part in n.split("/"):
        require(part and part.isprintable() and part.strip()==part and not part.endswith(".")
                and not any(c in part for c in '\\:*?"<>|~') and not DEVICE.fullmatch(part)
                and unicodedata.normalize("NFC",part)==part, "不安全的路径或设备名")
        require(part.casefold() not in PROTECTED and not DANGER.search(part), "含受保护组件、签名、脚本或程序，请使用原专用入口")
    return n

def physical(p):
    require(p.is_absolute() and ".." not in p.parts and not str(p).startswith(("\\\\","//")),
            "需要本地绝对路径")
    if os.name=="nt":
        import ctypes
        require(len(p.drive)==2 and ctypes.windll.kernel32.GetDriveTypeW(p.anchor) in (2,3,6), "不支持网络或特殊驱动器")
    for piece in p.parts[1:]:
        require(":" not in piece and not piece.endswith((" ",".")) and not DEVICE.fullmatch(piece), "本地路径不安全")
    for x in [*reversed(p.parents),p]:
        st=x.lstat()
        require(not stat.S_ISLNK(st.st_mode) and not getattr(st,"st_file_attributes",0)&1024, "不接受链接或重解析点")
    return st

def snapshot(p):
    require(p.suffix.casefold()==".zip", "仅检查本地 ZIP")
    relative(p.name)
    require(not re.match(r"^0?[1-4][- _.、]*(?:标准|陆战|空战|地图|环境|超)*高清",p.name), "高清资源请使用专用入口")
    st=physical(p)
    require(stat.S_ISREG(st.st_mode) and st.st_nlink==1 and 22<=st.st_size<=LIMIT, "需单链接普通 ZIP，最大 256 MiB")
    with p.open("rb") as f:
        require(os.path.samestat(st,os.fstat(f.fileno())), "来源文件已变化")
        blob=f.read(st.st_size+1)
    require(len(blob)==st.st_size,"读取期间文件大小改变")
    return blob

def check_names(entries):
    seen={}
    for name,isdir in entries:
        parts=relative(name).split("/")
        for i in range(1,len(parts)+1):
            key="/".join(parts[:i])
            entry=(key,i<len(parts) or isdir)
            require(seen.setdefault(key.casefold(),entry)==entry,"同路径大小写或文件目录冲突")

def scan(blob,budget):
    # No shell extraction. Reject concatenation, ZIP64, split archives and local name ambiguity.
    pos=blob.rfind(b"PK\x05\x06",max(0,len(blob)-65557))
    require(blob.startswith(b"PK\x03\x04") and 0<=pos<=len(blob)-22, "无有效 ZIP 目录")
    disk,start,n,count,size,offset,comment=struct.unpack_from("<4H2IH",blob,pos+4)
    require(not disk and not start and 0<n==count<=1024 and size<=MiB and offset+size==pos
            and pos+22+comment==len(blob),"分卷、ZIP64、索引异常或条目过多")
    budget[0]-=count
    require(budget[0]>=0, "累计条目数超过 1024")
    files={}
    names={}
    with zipfile.ZipFile(io.BytesIO(blob)) as z:
        require(len(z.infolist())==count and z.start_dir==offset, "ZIP 条目数或目录偏移异常")
        end=0
        for info in sorted(z.infolist(),key=lambda i:i.header_offset):
            name=info.filename.removesuffix("/")
            require(info.filename==info.orig_filename and not (info.flag_bits&~0x80e)
                    and info.compress_type in (0,8) and not info.external_attr&1024
                    and stat.S_IFMT(info.external_attr>>16) in (0,stat.S_IFDIR if info.is_dir() else stat.S_IFREG),
                    "非法成员、加密、链接或未知压缩方法")
            require(info.filename.isascii() or info.flag_bits&2048,"旧编码文件名需先确认编码，不能自动更名")
            require(name.casefold() not in names, "重复 ZIP 路径")
            names[name.casefold()]=(name,info.is_dir())
            budget[1]-=info.file_size
            require(budget[1]>=0 and info.file_size<=128*MiB and info.file_size<=max(1,info.compress_size)*200,
                    "ZIP 超出累计体积或压缩比上限")
            require(info.header_offset==end and end+30<=offset,"ZIP 存在隐藏数据或重叠成员")
            flags,method=struct.unpack_from("<HH",blob,end+6)
            crc,cs,us,nlen,xlen=struct.unpack_from("<IIIHH",blob,end+14)
            require((flags,method)==(info.flag_bits,info.compress_type),"压缩标记不一致")
            end+=30+nlen+xlen+info.compress_size
            if flags&8:
                if blob[end:end+4]==b"PK\x07\x08":
                    end+=4
                crc,cs,us=struct.unpack_from("<III",blob,end)
                end+=12
            require((crc,cs,us)==(info.CRC,info.compress_size,info.file_size) and end<=offset,"ZIP 成员声明不一致")
            require(method!=0 or cs==us,"存储成员长度异常")
            require((info.is_dir() and not us) or (not info.is_dir() and us>0),"目录含数据或空文件")
        require(end==offset,"ZIP 尾部有未登记数据")
        parts={piece.casefold() for name,_ in names.values() for piece in name.split("/")}
        if parts.intersection({"custom_units","wtx.mod.json","vromfs","wtx_link","wtx_link_v3"}):
            raise Reject(WTX)
        check_names(names.values())
        for info in z.infolist():
            with z.open(info) as f:
                raw=f.read(info.file_size+1)
            require(len(raw)==info.file_size,"解压大小与声明不一致")
            if info.is_dir():
                continue
            require(not raw.startswith((b"MZ",b"\x7fELF",b"#!")),"载荷疑似可执行文件")
            if raw.startswith((b"PK\x03\x04",b"Rar!\x1a\x07",b"7z\xbc\xaf\x27\x1c")):
                require(info.filename.lower().endswith(".zip"),"拒绝伪装压缩文件")
            files[info.filename]=raw
    return files

def unique(pairs):
    d={}
    for k,v in pairs:
        require(k not in d, "JSON 含重复键")
        d[k]=v
    return d

def number(s):
    v=float(s)
    require(math.isfinite(v),"非法数值")
    return v

def parse(b):
    require(len(b)<=4*MiB, "JSON 超过 4 MiB")
    return json.loads(b.decode("utf-8-sig"),object_pairs_hook=unique,parse_constant=number,parse_float=number)

def route(target,reason,**values):
    return dict(ok=False,status="passthrough",route=target,reason=reason,**values)

def deep_keys(o):
    if isinstance(o,dict):
        for k,v in o.items():
            yield k.casefold()
            yield from deep_keys(v)
    elif isinstance(o,list):
        for v in o:
            yield from deep_keys(v)

def analyze(files,changes):
    roots=[p for p in files if p.split("/")[-1].lower()=="mod.json"]
    if not roots:
        require(not changes,"内层没有明确的 OpenWT 载具清单")
        parts={s.lower() for p in files for s in p.split("/")[:-1]}
        require(not parts.intersection({"gamedata","server","hooks","offline"}) and
                not any(p.lower().endswith(("vehicles.json",".vromfs.bin")) for p in files),
                "缺少 OpenWT 载具清单，不推断基型、ID 或文件目标")
        if parts.intersection({"userskins","usersights","usermissions","sound"}):
            return route("live","标准用户资源，请使用 WT Live 资源检查")
        return route("other","未发现 OpenWT 载具清单")
    require(len(roots)==1,"多清单不合并，请用原生多包入口分别检查")
    root=roots[0]
    doc=parse(files[root])
    require(isinstance(doc,dict),"mod.json 应为对象")
    if set(doc).intersection({"schema","entrypoints","link_api","custom_units","script_patches","structured_patches"}):
        raise Reject(WTX)
    api=doc.get("apiVersion")
    mid=doc.get("id")
    require(type(api) is int and api in (1,2) and isinstance(mid,str) and ID.fullmatch(mid)
            and 2<=len(mid)<=(48 if api==1 else 128) and (api==2 or "." not in mid), "不支持的 API 或模组 ID")
    require(mid.split(".")[0] not in {"core","groundcrew","wop"} and mid not in {"zbd100","m1agds"}
            and not DEVICE.fullmatch(mid),"受保护 ID 不能转换")
    require(isinstance(doc.get("version"),str) and 1<=len(doc["version"])<=40 and doc["version"].isprintable()
            and type(doc.get("defaultEnabled",True)) is bool, "版本或默认启用设置不合法")
    baseinfo=dict(id=mid,apiVersion=api)
    if "vehicles" not in doc:
        require(not changes,"内层不是独立载具包")
        return route("native","OpenWT 资源包，不转换为独立载具",**baseinfo)
    require(not (set(doc)-ROOT_KEYS),"载具含未支持的扩展，请由原生入口检查")
    require(not set(deep_keys(doc)).intersection({"backend","backendscripts","ecsscripts","scripts","reactivegui","entrypoints","permissions"}),"有脚本或权限声明，不能转换")
    ancestor=root.rpartition("/")[0]
    prefix=ancestor+"/" if ancestor else ""
    depth=prefix.count("/")
    require(depth<=8, "外层包装超过八层")
    # Move no files across siblings. Root documents outside the common prefix are retained.
    inside={p[len(prefix):]:raw for p,raw in files.items() if p.startswith(prefix) and p!=root}
    outside={p:raw for p,raw in files.items() if not p.startswith(prefix)}
    require(all(DOC.fullmatch(p) for p in outside),"清单目录外存在其他载荷，请拆分后检查")
    manifest_name=root.split("/")[-1]
    if manifest_name!="mod.json":
        changes.append("统一根清单文件名为 mod.json")
    if depth>4:
        changes.append(f"移除 {depth} 层外包装")
    refs={}
    def add(path,extensions):
        p=relative(path)
        require(p.lower().endswith(extensions) and p.casefold()!="mod.json","声明引用的文件类型不受支持")
        require(refs.setdefault(p.casefold(),p)==p,"相同资源被多种大小写形式引用")
        return p
    vp=add(doc["vehicles"],(".json",))
    choices=[p for p in inside if p.casefold()==vp.casefold() or p.casefold().endswith("/"+vp.casefold())]
    require(len(choices)==1,"载具列表缺失或对应多个位置")
    extra=choices[0][:-len(vp)]
    require(extra.count("/")<=4,"清单与载荷目录相隔过深")
    if extra:
        changes.append(f"移除载荷统一多出的目录 {extra}")
    units=parse(inside[choices[0]])
    require(isinstance(units,list) and 1<=len(units)<=256,"载具列表需包含 1 至 256 项")
    unit_ids=[]
    def auxiliary(node):
        ui=node.get("ui",{})
        require(isinstance(ui,dict),"无法确定界面资源")
        for val in ui.values():
            if isinstance(val,str) and val.startswith("assets/ui/"):
                add(val,(".png",".avif",".ddsx"))
        loc=node.get("localization",{})
        if isinstance(loc,str):
            add(loc,(".json",".csv"))
        else:
            require(isinstance(loc,dict),"不支持的本地化格式")
    auxiliary(doc)
    for v in units:
        require(isinstance(v,dict) and not set(v)-VEHICLE_KEYS,"载具条目有未支持的字段")
        uid=v.get("id")
        require(isinstance(uid,str) and re.fullmatch("[a-z][a-z0-9_]{1,47}",uid)
                and uid.startswith("mod_"+mid.replace(".","_")+"_") and uid not in unit_ids,
                "载具 ID 重复或不归属于此包")
        require(isinstance(v.get("base"),str) and re.fullmatch("[A-Za-z0-9][A-Za-z0-9_+-]{0,127}",v["base"]),"缺少合法基型")
        unit_ids.append(uid)
        if "nativeFile" in v:
            add(v["nativeFile"],(".blk",))
        auxiliary(v)
    declared=doc.get("provides",[])
    require(isinstance(declared,list) and (not declared or api==2),"资源声明格式错误")
    resource_ids=set()
    for res in declared:
        require(isinstance(res,dict) and not set(res)-{"id","nativeId","type","required","optional","version","data"}
                and res.get("type")=="vehicle" and res.get("nativeId") in unit_ids
                and res.get("id")==mid+".vehicle."+res["nativeId"] and res["id"] not in resource_ids,
                "组合资源或载具声明不匹配，请使用原生链核验")
        resource_ids.add(res["id"])
    native=doc.get("nativeFiles",[])
    require(isinstance(native,list) and len(native)<=2048,"原生文件声明错误")
    targets=set()
    for row in native:
        require(isinstance(row,dict) and set(row)=={"source","target"},"原生文件缺少明确的来源或目标")
        target=relative(row["target"])
        require(NATIVE.fullmatch(target) and target not in targets,"原生文件目标重复或越界")
        targets.add(target)
        add(row["source"],(".blk",))
    assets=doc.get("assets",{})
    require(isinstance(assets,dict) and not set(assets)-ASSET_EXT.keys(),"混合资源不自动整理")
    for kind,items in assets.items():
        for obj in items if isinstance(items,list) else [items]:
            if isinstance(obj,dict):
                require(set(obj) in ({"source"},{"path"}),"资源引用不明确")
                obj=next(iter(obj.values()))
            add(obj,ASSET_EXT[kind])
    mapped={"mod.json":files[root]}
    def retain(name,raw):
        require(name not in mapped,"整理后出现重名")
        mapped[name]=raw
    for name,raw in outside.items():
        retain(name,raw)
    for name,raw in inside.items():
        if DOC.fullmatch(name) or name.lower()=="preview.png":
            retain(name,raw)
            continue
        require(name.startswith(extra),"各载荷不共享唯一的相对根目录")
        old=name[len(extra):]
        k=old.casefold()
        require(k in refs,"存在未声明的载荷，拒绝自动丢弃或猜测")
        new=refs.pop(k)
        if old!=new:
            require(old.isascii() and new.isascii(),"非 ASCII 文件名不能自动改大小写")
            changes.append(f"按清单修正 {old} → {new}")
        if new.lower().endswith(".json"):
            parse(raw)
        if new.lower().endswith(".blk"):
            require(len(raw)<=64*MiB,"BLK 超过 64 MiB")
        retain(new,raw)
    require(not refs, "缺少清单明确引用的文件")
    check_names((n,False) for n in mapped)
    require(len(mapped)==len(files),"文件数不一致")
    baseinfo.update(kind="vehicle",vehicleIds=unit_ids)
    if not changes:
        return route("native","原生载具包可直接送 OpenWT 预检，无需重新打包",**baseinfo)
    if prefix and depth<=4:
        changes.append(f"将 {depth} 层外包装内的清单置于根目录")
    return dict(ok=True,status="preview",changes=changes,files=[dict(path=n,size=len(b),sha256=sha(b)) for n,b in mapped.items()],
                **baseinfo),mapped

def convert(source,out=None,expect_sha256=None):
    blob=snapshot(Path(source))
    digest=sha(blob)
    if expect_sha256 is not None:
        require(digest==expect_sha256, "来源与预览摘要不一致，请重新检查")
    require(out is None or expect_sha256 is not None, "输出必须携带预览来源摘要")
    budget=[1024,LIMIT]
    files=scan(blob,budget)
    del blob
    changes=[]
    inner=[n for n in files if n.lower().endswith(".zip")]
    if inner:
        require(len(files)==len(inner)==1,"只接受唯一内层 ZIP，复合包需分开选择")
        changes.append("读取唯一内层 ZIP")
        files=scan(files[inner[0]],budget)
        require(not any(p.lower().endswith(".zip") for p in files),"只支持一层 ZIP 嵌套")
    result=analyze(files,changes)
    if isinstance(result,dict):
        result.update(sourceSha256=digest)
        return result
    report,normalized=result
    report.update(sourceSha256=digest)
    if out is None:
        return report
    dest=Path(out)
    relative(dest.name)
    require(stat.S_ISDIR(physical(dest.parent).st_mode) and not os.path.lexists(dest),"输出必须是已有普通目录下的新目录")
    target=dest/relative(report["id"]+".zip")
    created=[]
    dest.mkdir()
    try:
        folder_stat=physical(dest)
        with target.open("xb") as fp:
            created.append(target)
            with zipfile.ZipFile(fp,"w") as z:
                for n,content in sorted(normalized.items()):
                    z.writestr(zipfile.ZipInfo(n),content)
        require(os.path.samestat(folder_stat,physical(dest)), "输出目录发生变化")
        payload=snapshot(target)
        require(scan(payload,[1024,LIMIT])==normalized,"重新打包后逐项核对失败")
        report.update(status="converted",zip=str(target),sha256=sha(payload))
        with (dest/"preview.json").open("xb") as fp:
            created.append(dest/"preview.json")
            fp.write(json.dumps(report,ensure_ascii=False,indent=2).encode())
    except Exception:
        if "folder_stat" in locals() and os.path.samestat(folder_stat,physical(dest)):
            for p in created:
                p.unlink(missing_ok=True)
            dest.rmdir()
        raise
    return report

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("--input",required=True)
    parser.add_argument("--out")
    parser.add_argument("--expect-sha256")
    args=parser.parse_args()
    try:
        result=convert(args.input,args.out,args.expect_sha256)
        code=0 if result["ok"] else 3
    except Reject as exc:
        code=2
        result=dict(ok=False,status="rejected",reason=str(exc))
    except (ValueError,TypeError,OverflowError,OSError,RuntimeError,EOFError,KeyError,
            struct.error,zipfile.BadZipFile,zlib.error,NotImplementedError,AttributeError,MemoryError):
        code=2
        result=dict(ok=False,status="rejected",reason="无法安全读取压缩包、JSON 或输出目录")
    sys.stdout.buffer.write(json.dumps(result,ensure_ascii=False).encode()+b"\n")
    return code

if __name__=="__main__":
    sys.exit(main())
