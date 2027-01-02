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

# SPDX-License-Identifier: GPL-3.0-only
# Embed this function in the existing converter. It needs the converter's Reject, need, safe, text, ROOTS and SPECIAL.
def wtx_data_members(z, files):
    """Return guarded WT Live entries for an explicitly selected WTX schema 2 data package."""
    problem = "该 WTX 包需要作者移植。仅支持无代码、无依赖、无补丁的单类客户端资源。"
    manifests = [n for n in files if n.split("/")[-1].casefold() == "mod.json"]
    need(len(manifests) == 1 and manifests[0].split("/")[-1] == "mod.json", "请提供只含一份标准 WTX 清单的 ZIP")
    manifest = manifests[0]
    prefix = manifest[:-len("mod.json")]
    need(prefix.count("/") <= 6 and all(p.startswith(prefix) for p in files), "清单与资源须位于唯一共同根目录")
    need(files[manifest].file_size <= 64 * 1024, "WTX 清单过大")
    def obj(pairs):
        values = {}
        for k,v in pairs:
            need(k not in values, "WTX 清单键重复")
            values[k] = v
        return values
    def invalid(_):
        raise Reject("WTX 清单存在非法常数")
    doc = json.loads(z.read(files[manifest]).decode("utf-8-sig"), object_pairs_hook=obj, parse_constant=invalid)
    need(type(doc) is dict and "apiVersion" not in doc and type(doc.get("schema")) is int and doc["schema"] == 2, problem)
    empty_lists = {"dependencies","load_after","conflicts","replaces","overrides_id","permissions","engine_permissions",
                   "patches","structured_patches","script_patches","localization","registry","system_slots"}
    allowed = empty_lists | {"schema","id","name","version","description","author","execution","content_mode","files",
                             "link_api","engine_targets","entrypoints","settings"}
    need(set(doc) <= allowed and all(doc.get(k,[]) == [] for k in empty_lists), problem)
    need(doc.get("entrypoints",{}) == {} and doc.get("settings",{}) in ({},[]), problem)
    need(doc.get("execution","declarative") == "declarative" and doc.get("content_mode","cooperative") == "cooperative", problem)
    need(doc.get("engine_targets",[]) in ([],["*"]) and doc.get("link_api",">=1.0.0-beta <2.0.0") in
         (">=1.0.0 <2.0.0",">=1.0.0-beta <2.0.0",">=3.0.0 <4.0.0","^3.0","^3.0.0"), problem)
    mid = doc.get("id")
    need(isinstance(mid,str) and 1 <= len(mid) <= 96 and re.fullmatch(r"[a-z][a-z0-9]*(?:[._-][a-z0-9]+)*",mid)
         and not mid.startswith(("wop.","groundcrew.","core.")) and mid not in {"zbd100","m1agds"}, "WTX 标识无效或属于保留渠道")
    need(isinstance(doc.get("version"),str) and re.fullmatch(r"(?:0|[1-9][0-9]{0,8})(?:\.(?:0|[1-9][0-9]{0,8})){2}",doc["version"]), "无法确认 WTX 版本")
    need(isinstance(doc.get("name"),str) and doc["name"].isprintable() and 1 <= len(doc["name"].strip()) <= 120, "WTX 名称无效")
    need(all(isinstance(doc.get(k,""),str) for k in ("description","author")), problem)
    reserved = {"content.hq","hq_tex","pkg_cockpits","pkg_infantry_hq","uhq_vehicles","uhq_aircraft","uhq_environment",
                "custom_units","vromfs","server","hooks","gamedata","offline","save","saves","scripts","wtx.mod.json",
                "config.blk","profile.blk","settings.blk","release.json","fixes.json","config","win64","win32"}
    blocked = re.compile(r"\.(?:dll|exe|pyd|pyc?|nut|das|js|bat|cmd|msi|ps1|vbs|scr|lua|jar|lnk|com|sig|zip|rar|7z|openwt|wop|wopidx|openwtidx|sh|hta|mjs|url|reg|vbe|jse|wsf|tpl)(?:\.|$)")
    for entry in z.infolist():
        for part in entry.orig_filename.rstrip("/").casefold().split("/"):
            need(part not in reserved and not blocked.search(part), problem)
    def checked(path):
        parts = safe(path)
        need(all(p.casefold() not in reserved | SPECIAL and not blocked.search(p.casefold()) for p in parts),problem)
        return parts
    # Map only distinct, exact ZIP members. Physical and virtual paths are both untrusted.
    rows = doc.get("files",[])
    need(type(rows) is list and len(rows) < len(files), "WTX 文件清单无效或缺少对应资源")
    mapped = {}
    for row in rows:
        need(type(row) is dict and {"payload","target"} <= row.keys() <= {"payload","target","sha256","base_sha256"},problem)
        need(row.get("base_sha256") in (None,"*"),"该资源要求特定版本的原文件，请由作者适配")
        src,dst = row["payload"],row["target"]
        need(type(src) is str and type(dst) is str,problem)
        physical = checked(src)
        target = checked(dst)
        need(src not in mapped and prefix+src in files,"WTX 资源缺失、路径大小写不符或被重复分配")
        need(len(target)>=3 and target[0]=="client" and target[1].casefold() in ROOTS,problem)
        if physical[0]=="client":
            need(src==dst,"不能重定向已有客户端路径")
        else:
            need((len(physical)==1 or physical[0] in {"payload","assets","data"}) and
                 not any(p.casefold() in ROOTS or p.casefold() in {"client","docs","presets","tank_sight_presets","units","vehicles"} for p in physical),problem)
            suffix = Path(src).suffix.casefold()
            need(suffix==Path(dst).suffix.casefold() or
                 (physical[0]=="payload" and re.fullmatch(r"[0-9]+\.bin",physical[-1]) and "sha256" in row),
                 "WTX 资源与目标类型不匹配，编号二进制载荷必须带 SHA-256")
        if "sha256" in row:
            expected=row["sha256"]
            need(type(expected) is str and re.fullmatch(r"[0-9a-fA-F]{64}",expected),"WTX 资源摘要格式异常")
            with z.open(files[prefix+src]) as stream:
                actual=hashlib.file_digest(stream,"sha256").hexdigest()
            need(expected.lower()==actual,"WTX 资源 SHA-256 不符")
        mapped[src]=dst
    virtual = {}
    result = {}
    categories = set()
    ignored = []
    for name,entry in files.items():
        if name == manifest:
            continue
        rel = name[len(prefix):]
        parts = checked(rel)
        docs = len(parts)>1 and parts[0].casefold()=="docs"
        if rel.casefold() in ("readme","readme.md","readme.txt","license","license.txt","license.md","changelog.md","changelog.txt") or (
                docs and rel.casefold().endswith((".md",".txt",".rst"))):
            need(entry.file_size <= 256*1024,"WTX 说明文件过大")
            note=z.read(entry)
            need(not note.startswith((b"MZ",b"PK\x03\x04",b"\x7fELF",b"#!")),problem)
            text(note)
            ignored.append(name)
            continue
        if rel.casefold()=="icon.png" or (docs and rel.casefold().endswith((".png",".jpg",".jpeg"))):
            need(entry.file_size <= 4*MIB,"WTX 说明图片过大")
            image=z.read(entry)
            if rel.casefold().endswith(".png"):
                need(image.startswith(b"\x89PNG\r\n\x1a\n\0\0\0\rIHDR") and image.endswith(b"\0\0\0\0IEND\xaeB\x60\x82"),"WTX 说明图片格式不符")
            else:
                need(image.startswith(b"\xff\xd8\xff") and image.endswith(b"\xff\xd9"),"WTX 说明图片格式不符")
            ignored.append(name)
            continue
        if rel in mapped:
            parts=checked(mapped[rel])
        need(len(parts)>=3 and parts[0]=="client",problem)
        for i in range(1,len(parts)+1):
            path="/".join(parts[:i])
            key=path.casefold()
            if key in virtual:
                need(i<len(parts) and virtual[key]==path,"WTX 资源目标重名、目录冲突或大小写不一致")
            else:
                virtual[key]=path if i<len(parts) else None
        kind = parts[1].casefold()
        need(kind in ROOTS,problem)
        categories.add(kind)
        need(len(categories)==1 and not any(part.casefold() in ROOTS for part in parts[2:]),problem)
        if kind == "sound":
            need(len(parts)==4 and parts[2].casefold()=="mod" and parts[-1].lower().endswith(".bank"),problem)
        elif kind=="userskins":
            need(len(parts)>=4 and parts[-1].lower().endswith((".blk",".dds",".tga",".jpg")),problem)
        else:
            need(parts[-1].lower().endswith(".blk"),problem)
        with z.open(entry) as stream:
            header=stream.read(128)
        leaf=parts[-1].lower()
        if leaf.endswith(".bank"):
            need(header[:4]==b"RIFF" and header[8:12]==b"FEV " and
                 int.from_bytes(header[4:8],"little")+8==entry.file_size,"音效包头或长度异常")
        if leaf.endswith(".dds"):
            need(header[:8]==b"DDS |\0\0\0" and len(header)==128,"DDS 贴图头异常")
        if leaf.endswith(".tga"):
            need(len(header)>=18 and header[2] in (1,2,3,9,10,11) and header[16] in (8,15,16,24,32),"TGA 贴图头异常")
        if leaf.endswith(".jpg"):
            need(header.startswith(b"\xff\xd8\xff"),"JPG 贴图头异常")
        result["/".join(parts[1:])] = entry
    need(result and len(result)+len(ignored)+1 == len(files),problem)
    meta=dict(sourceProtocol="wtx-schema2-client-data",sourceModId=mid,sourceVersion=doc["version"],
              sourceManifest=manifest,sourceNotes=sorted(ignored))
    if rows:
        meta["sourceMappings"]=[dict(payload=r["payload"],target=r["target"],sha256Verified="sha256" in r) for r in rows]
    return result,meta


def inventory(z,count,wtx_data=False):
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
    if wtx_data:
        return wtx_data_members(z,files)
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

def loose_sight(p,scope,catalog,override):
    st=local(p)
    need(stat.S_ISREG(st.st_mode) and st.st_nlink==1 and 0<st.st_size<=4*MIB,"只支持普通单文件分划，最大 4 MiB")
    safe(p.name)
    need(not re.search(r"(?i)\.(?:exe|dll|cmd|vbs|bat|js|ps1|nut|das|py|lua|sh)\.",p.name),"疑似双后缀程序")
    with p.open("rb") as f:
        need(os.path.samestat(st,os.fstat(f.fileno())),"文件已变动")
        raw=f.read(st.st_size+1)
    need(len(raw)==st.st_size,"输入文件已变化")
    if any(x.lower() in PRESET_DIRS for x in p.parts[:-1]):
        reject_preset()
    parts=[p.parent.name,p.name]
    if p.parent.parent.name.casefold()=="usersights":
        parts.insert(0,"UserSights")
    data,meta=sight_group([(parts,raw)],scope,catalog,True,override)
    return raw,data,meta

def sight_zip(files,z,scope,catalog,override):
    if any(set(p.casefold().split("/")[:-1])&PRESET_DIRS for p in files):
        reject_preset()
    ignored=[]
    items=[]
    total=0
    for path,info in sorted(files.items()):
        parts=path.split("/")
        leaf=parts[-1]
        if DOC.fullmatch(leaf) or EXTRA_DOC.fullmatch(leaf):
            need(info.file_size<=256*1024,"说明文件过大")
            text(z.read(info))
            ignored.append(path)
        elif PREVIEW.fullmatch(leaf):
            need(info.file_size<=8*MIB,"预览图过大")
            img=z.read(info)
            need(not img.startswith((b"MZ",b"#!",b"PK\x03\x04",b"\x7fELF")) and not re.search(br"(?i)<(?:script|html|svg)\b",img[:1024]),"预览文件内容异常")
            ignored.append(path)
        else:
            need(leaf.lower().endswith(".blk"),"瞄具包含脚本、附图或未支持的依赖，请先拆分")
            total+=info.file_size
            need(info.file_size<=4*MIB and total<=32*MIB and len(items)<128,"分划过多或过大，每包最多 128 项、合计 32 MiB")
            raw=z.read(info)
            need(len(raw)==info.file_size,"分划长度不符")
            items.append((parts,raw))
    need(items,"未找到传统分划 BLK")
    data,meta=sight_group(items,scope,catalog,override=override)
    return data,ignored,meta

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

def convert(source,out=None,scope="auto",catalog=None,override=None,wtx_data=False):
    need(".." not in Path(source).parts,"不接受上级目录引用")
    p=Path(os.path.abspath(source))
    meta={}
    protocol={}
    need(not wtx_data or p.suffix.casefold()==".zip","WTX 纯资源输入必须为 ZIP")
    if p.suffix.casefold()==".blk":
        kind,asset,ignored="sight","sights",[]
        blob,data,meta=loose_sight(p,scope,catalog,override)
    else:
        blob,count=read_source(p)
        with zipfile.ZipFile(io.BytesIO(blob)) as z:
            if wtx_data:
                files,protocol=inventory(z,count,True)
            else:
                files=inventory(z,count)
            markers={s.casefold() for n in files for s in n.split("/")[:-1]} & ROOTS.keys()
            if "usersights" in markers or not markers and any(n.lower().endswith(".blk") for n in files):
                need(not (markers-{"usersights"}),"请分开导入不同类型的资源")
                kind,asset="sight","sights"
                data,ignored,meta=sight_zip(files,z,scope,catalog,override)
            else:
                need(scope=="auto" and override is None,"所选文件不是普通分划")
                kind,asset,data,ignored=classify(files,z)
    h=hashlib.sha256()
    for name,raw in data.items():
        h.update(name.encode()+b"\0"+hashlib.sha256(raw).digest())
    mid="live_"+kind+"_"+h.hexdigest()[:20]
    title=({"skin":"涂装","mission":"任务","sight":"瞄具","sound":"音效"}[kind]+" · "+next(iter(data)).split("/")[1 if kind=="skin" else -1])[:96]
    manifest=dict(apiVersion=2,id=mid,name=title,version="1.0.0",defaultEnabled=False,dependencies=[],assets={asset:list(data)})
    report=dict(ok=True,status="preview",kind=kind,id=mid,sourceSha256=digest(blob),manifest=manifest,
                files=[dict(path=k,size=len(v),sha256=digest(v)) for k,v in data.items()],ignored=ignored)
    report.update(meta)
    if protocol:
        report.update(protocol)
        report["ignored"]+=protocol["sourceNotes"]
        report.setdefault("warnings",[]).append("仅转换客户端资源，不继承 WTX 身份、版本与加载顺序。")
    if out is None:
        return report
    dest=Path(os.path.abspath(out))
    need(stat.S_ISDIR(local(dest.parent).st_mode) and not os.path.lexists(dest),"输出目录必须尚不存在，且父目录已存在")
    safe(dest.name)
    buf=io.BytesIO()
    with zipfile.ZipFile(buf,"w") as z:
        for n,b in [("mod.json",json.dumps(manifest,ensure_ascii=False,indent=2).encode()),*data.items()]:
            z.writestr(zipfile.ZipInfo(n),b)
    payload=buf.getvalue()
    target=dest/(mid+".zip")
    report.update(status="converted",zip=str(target),sha256=digest(payload))
    dest.mkdir()
    created=[]
    try:
        for path,content in [(target,payload),(dest/"preview.json",json.dumps(report,ensure_ascii=False,indent=2).encode())]:
            with path.open("xb") as f:
                created.append(path)
                f.write(content)
    except Exception:
        for path in created:
            path.unlink(missing_ok=True)
        dest.rmdir()
        raise
    return report

if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--input",required=True)
    parser.add_argument("--out")
    parser.add_argument("--wtx-data",action="store_true")
    parser.add_argument("--scope",default="auto")
    parser.add_argument("--default-scope")
    parser.add_argument("--override-scope")
    parser.add_argument("--catalog")
    args=parser.parse_args()
    try:
        need(args.default_scope is None or args.default_scope and args.scope in ('auto',args.default_scope),'两个默认范围不一致')
        need(args.override_scope is None or args.default_scope is None and args.scope=="auto","整包改范围与补齐默认范围不能同时使用")
        response=convert(args.input,args.out,args.default_scope or args.scope,args.catalog,args.override_scope,args.wtx_data)
        code=0
    except SightError as exc:
        code=2
        response=dict(ok=False,status="rejected",reason=str(exc),code=exc.code,**exc.meta)
    except Reject as exc:
        code=3 if isinstance(exc,Route) else 2
        response=dict(ok=False,status="passthrough" if code==3 else "rejected",reason=str(exc))
    except (KeyError,TypeError,AttributeError,OSError,ValueError,RuntimeError,EOFError,zipfile.BadZipFile,struct.error,zlib.error,NotImplementedError,OverflowError):
        response=dict(ok=False,status="rejected",reason="无法安全读取 ZIP、编码或输出目录")
        code=2
    sys.stdout.buffer.write(json.dumps(response,ensure_ascii=False).encode()+b"\n")
    sys.exit(code)
