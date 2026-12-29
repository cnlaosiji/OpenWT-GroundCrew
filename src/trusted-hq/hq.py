# SPDX-License-Identifier: GPL-3.0-only
"""Read-only HQ inventory. Legacy recovery requires the original pinned local catalog."""
import ctypes
import hashlib
import json
import msvcrt
import os
from pathlib import Path
import re
import shutil
import stat
import sys
import time



INDEX = "7794657d4cd8e672468561928015dae9f30a880973cfab8607cc12fa8ba333f0"
PARTS = {"hq_tex": "通用高清纹理", "pkg_cockpits": "座舱", "pkg_infantry_hq": "步兵"}
OTHER = {"02": "陆战超高清包", "03": "空战超高清包", "04": "地图环境超高清包"}
STATE = "work/groundcrew-hq/"
TXN = STATE + "txn"
RECEIPT = STATE + "installed.json"
HINTS = {"02": "uhq_vehicles", "03": "uhq_aircraft", "04": "uhq_environment"}
BLOCK = 1024 * 1024
KERNEL = ctypes.WinDLL("kernel32", use_last_error=True)


def win(name, result, *args):
    api = getattr(KERNEL, name)
    api.restype, api.argtypes = result, args
    return api


ptr, uint, wide = ctypes.c_void_p, ctypes.c_uint32, ctypes.c_wchar_p
first_stream = win("FindFirstStreamW", ptr, wide, uint, ptr, uint)
next_stream = win("FindNextStreamW", uint, ptr, ptr)
end_stream = win("FindClose", uint, ptr)
open_handle = win("CreateFileW", ptr, wide, uint, uint, ptr, uint, uint, ptr)
set_info = win("SetFileInformationByHandle", uint, ptr, uint, ptr, uint)
close_handle = win("CloseHandle", uint, ptr)
move_file = win("MoveFileExW", uint, wide, wide, uint)
INVALID = ptr(-1).value


class StreamData(ctypes.Structure):
    _fields_ = [("size", ctypes.c_int64), ("name", ctypes.c_wchar * 296)]


def plain_data(path):
    """Refuse to remove an otherwise matching file containing extra user streams."""
    stream = StreamData()
    handle = first_stream(str(path), 0, ctypes.byref(stream), 0)
    if handle == INVALID:
        return False
    try:
        return (stream.name == "::$DATA" and not next_stream(handle, ctypes.byref(stream))
                and ctypes.get_last_error() == 38)  # ERROR_HANDLE_EOF
    finally:
        end_stream(handle)


def remove_verified(path, expected, spec):
    """Verify and dispose the same handle, denying concurrent writes and replacement."""
    require(same(path, expected), "隔离文件有变更，已保留。")
    # GENERIC_READ | DELETE, share read, OPEN_EXISTING, OPEN_REPARSE_POINT
    handle = open_handle(str(path), 0x80010000, 1, None, 3, 0x00200000, None)
    if handle == INVALID:
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        fd = msvcrt.open_osfhandle(handle, os.O_BINARY | os.O_RDONLY)
    except Exception:
        close_handle(handle)
        raise
    with os.fdopen(fd, "rb") as src:
        meta = os.fstat(fd)
        require(identity(meta) == expected and meta.st_nlink == 1
                and plain_data(path) and meta.st_size == spec[0]
                and hashlib.file_digest(src, "sha1").hexdigest() == spec[1],
                "隔离文件校验未通过，已保留。")
        delete = uint(1)
        if not set_info(handle, 4, ctypes.byref(delete), ctypes.sizeof(delete)):
            raise ctypes.WinError(ctypes.get_last_error())


class Refusal(Exception):
    pass


def require(value, message):
    if not value:
        raise Refusal(message)


def emit(**data):
    sys.stdout.buffer.write(json.dumps(data, ensure_ascii=False).encode("utf-8") + b"\n")
    sys.stdout.buffer.flush()


class Progress:
    def __init__(self, message, total):
        self.message, self.total, self.done, self.last = message, total, 0, 0

    def add(self, count):
        self.done += count
        now = time.monotonic()
        if self.total and (now - self.last > .4 or self.done == self.total):
            emit(type="progress", message=self.message, done=self.done, total=self.total)
            self.last = now


def load_catalog():
    index = Path.cwd() / STATE / "hq01.json"
    info = inspect(index)
    if not info:
        return {"length":60719093251, "offset":60717380127, "files":{},
                "index":"b7acfd8edf0cd979fff46988719b23872af4dcd81b21dc20124add7d47c8b25b"}
    require(info.st_size==647116,"本地高清清单大小不符。")
    raw = index.read_bytes()
    require(hashlib.sha256(raw).hexdigest() == INDEX, "高清资源清单校验失败。")
    return json.loads(raw)


def local(value):
    require(isinstance(value, str) and re.match(r"^[a-zA-Z]:[\\/]", value)
            and ":" not in value[2:] and "\0" not in value, "请选择本地绝对路径。")
    p = Path(value)
    require(all(not x.endswith((" ", ".")) and not os.path.isreserved(x)
                for x in p.parts[1:]), "路径不安全。")
    return p


def inspect(path, directory=False, cache=None):
    """Do not follow a junction, symlink or shared file, including in ancestors."""
    if cache is not None and path in cache:
        return cache[path]
    if path.parent != path and inspect(path.parent, True, cache) is None:
        s = None
    else:
        try:
            s = path.lstat()
        except FileNotFoundError:
            s = None
        if s is not None:
            require(not s.st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT
                    and (stat.S_ISDIR(s.st_mode) if directory else
                         stat.S_ISREG(s.st_mode) and s.st_nlink == 1),
                    "发现链接、共享文件或类型冲突，已停止。")
    if cache is not None and directory:
        cache[path] = s
    return s


def identity(s):
    # NTFS tunneling can inherit an old creation time on a rapid reinstall.
    return [s.st_dev, s.st_ino, s.st_size, s.st_mtime_ns]


def verified(path, spec, progress=None):
    size, expected = spec
    h = hashlib.sha1()
    with path.open("rb") as src:
        while block := src.read(BLOCK):
            h.update(block)
            if progress:
                progress.add(len(block))
    return h.hexdigest() == expected and path.stat().st_size == size


def check_zip(file, catalog):
    require(os.fstat(file.fileno()).st_size == catalog["length"], "请选择匹配 2.63.0.32 的原版 01 ZIP。")
    file.seek(catalog["offset"])
    require(hashlib.sha256(file.read(4_000_000)).hexdigest() == catalog["index"],
            "ZIP 目录与原版 01 不符，已拒绝。")


class Session:
    def __init__(self, req, catalog):
        self.req = req
        self.root = local(req.get("root"))
        require(inspect(self.root, True) and self.root.samefile(Path.cwd()), "工作目录与游戏目录不符。")
        self.catalog = catalog
        self.files = catalog["files"]
        self.state = self.root / STATE
        self.txn = self.root / TXN
        self.receipt = self.root / RECEIPT
        self.archive = None
        self.arch_id = None
        self.pending = inspect(self.txn, True) is not None
        self.good, self.bad, self.missing = {}, {}, []
        self.managed = {}
        self.issues = []
        self.version = {}
        manifest = self.root / "manifests/client.json"
        if (inspect(self.root / "OpenWT.exe") and inspect(self.root / "client", True)
                and (meta := inspect(manifest)) and meta.st_size < 4_000_000):
            self.version = json.loads(manifest.read_bytes())
        v = self.version
        if (v.get("clientBuild") != "2.63.0.32" or v.get("launcherInterface") != "openwt-v3"
                or v.get("openwtVersion") not in ("1.0.1", "1.0.2")):
            self.issues.append("需要 OpenWT 1.0.1 或 1.0.2，客户端 2.63.0.32。")
        if self.pending:
            self.issues.append("请先恢复未完成的资源操作。")

    def source(self):
        self.archive = local(self.req["archive"])
        s = inspect(self.archive)
        require(s and self.archive.suffix.lower() == ".zip", "找不到本地 ZIP。")
        with self.archive.open("rb") as file:
            check_zip(file, self.catalog)
        self.arch_id = [str(self.archive), identity(s)]

    def inventory(self):
        if self.issues:
            return
        if record := read_record(self.receipt):
            require(record.get("schema") == 1 and isinstance(record.get("owned"), dict)
                    and record["owned"].keys() <= self.files.keys(), "资源记录异常。")
            self.managed = record["owned"]
        cache, candidates = {}, {}
        for key, (size, _) in self.files.items():
            try:
                s = inspect(self.root / key, cache=cache)
            except (OSError, Refusal):
                self.bad[key] = None
                continue
            if not s:
                self.missing.append(key)
            elif s.st_file_attributes & stat.FILE_ATTRIBUTE_READONLY or not plain_data(self.root / key):
                self.bad[key] = None
            elif s.st_size != size:
                self.bad[key] = identity(s)
            else:
                candidates[key] = identity(s)
        self.managed = {k: v for k, v in self.managed.items() if candidates.get(k) == v}
        progress = Progress("校验高清资源", sum(x[2] for x in candidates.values()))
        for key, before in candidates.items():
            path = self.root / key
            if verified(path, self.files[key], progress) and before == identity(path.lstat()):
                self.good[key] = before
            else:
                self.bad[key] = before

    def row(self, cid, name, keys):
        good = self.good.keys() & keys
        bad = self.bad.keys() & keys
        missing = len(keys) - len(good) - len(bad)
        if self.issues:
            status, reason = "unknown", self.issues[0]
        elif bad:
            status, reason = "conflict", f"{len(bad)} 项冲突，保留原文件。"
            if any(self.bad[k] is None for k in bad):
                reason = "存在链接、共享、只读或无法独立核验的文件。"
        elif not missing:
            status = "installed"
            reason = "已通过校验。" if good <= self.managed.keys() else "含手动安装的资源，已通过校验。"
        elif good:
            status, reason = "partial", f"缺少 {missing} 项，可用原包补齐。"
        else:
            status, reason = "absent", "未安装。"
        size = sum(self.files[k][0] for k in keys)
        used = (sum(self.files[k][0] for k in good) +
                sum(self.bad[k][2] for k in bad if self.bad[k]))
        return dict(id=cid, name=name, status=status, reason=reason,
                    sizeBytes=size, installedBytes=None if self.issues or any(self.bad[k] is None for k in bad) else used,
                    verifiedFiles=len(good), fileCount=len(keys))

    def extra_pack(self, cid, name):
        reason = "缺少实包清单，建议先安装 01。"
        if not self.issues:
            try:
                if any(inspect(self.root / prefix / HINTS[cid], True)
                       for prefix in ("client/content.hq", "client/patch/content.hq")):
                    reason = "发现对应目录，完整性未知。建议先安装 01。"
            except (OSError, Refusal):
                reason = "无法核对资源目录，建议先安装 01。"
        return dict(id=cid, name=name, status="unknown", reason=reason,
                    sizeBytes=None, installedBytes=None, managed=False,
                    canInstall=False, canUninstall=False, components=[])

    # Each tuple represents an entire component. No publisher file list is shipped.
    TOTALS = {
        "hq_tex":(3100,44327763425,44434194432,"7d9f9024fb88a4c60949dd8d6e78582797f2ce7b6433eec8805316985a17618c"),
        "pkg_cockpits":(1471,8929693307,8977645568,"3c159f145fe3a481161b93ed74ddc43e411cb008dc45005b4d91ef97cc9109d9"),
        "pkg_infantry_hq":(580,7909942112,7932280832,"a580c285739084e9337836aa052f750f3ae7e7ca31454e7b66295c7c93dc0a83")
    }

    def component(self, key, title):
        count,size,_,expected = self.TOTALS[key]
        row=dict(id=key,name=title,sizeBytes=size,status="unknown",installedBytes=None,reason="待核验")
        if self.issues:
            return dict(row,reason=self.issues[0])
        seen={}
        try:
            stack=[self.root/prefix/key for prefix in ("client/content.hq","client/patch/content.hq")]
            visited=0
            while stack:
                folder=stack.pop()
                if not inspect(folder,True):continue
                for p in folder.iterdir():
                    visited+=1
                    require(visited<20000 and len(p.parts)-len(self.root.parts)<24,"资源目录异常。")
                    if p.is_dir():
                        stack.append(p)
                    else:
                        meta=inspect(p)
                        require(meta and plain_data(p),"资源项异常。")
                        seen[p]=identity(meta)
            used=sum(v[2] for v in seen.values())
            row["installedBytes"]=used
            if not seen:return dict(row,status="absent",reason="未安装。")
            if len(seen)<count:return dict(row,status="partial",reason="文件数量不足。")
            if len(seen)!=count or used!=size:return dict(row,status="conflict",reason="目录与原包不符。")
            progress=Progress("核验"+title,used)
            data={}
            for p,before in seen.items():
                require(identity(inspect(p))==before,"资源已变化。")
                h=hashlib.sha1()
                with p.open("rb") as src:
                    while block:=src.read(BLOCK):
                        h.update(block)
                        progress.add(len(block))
                require(identity(inspect(p))==before,"资源已变化。")
                data[p.relative_to(self.root).as_posix()]=[before[2],h.hexdigest()]
            encoded=json.dumps(data,ensure_ascii=False,separators=(',',':'),sort_keys=True).encode()
            if hashlib.sha256(encoded).hexdigest()!=expected:
                return dict(row,status="conflict",reason="资源摘要不符。")
            return dict(row,status="installed",reason="已核验。")
        except (OSError,Refusal):
            return dict(row,status="unknown",installedBytes=None,reason="目录无法核验。")

    def compact(self):
        parts=[self.component(k,n) for k,n in PARTS.items()]
        states={p["status"] for p in parts}
        status=("unknown" if "unknown" in states else "conflict" if "conflict" in states else
                next(iter(states)) if len(states)==1 else "partial")
        used=None if any(p["installedBytes"] is None for p in parts) else sum(p["installedBytes"] for p in parts)
        pack=dict(id="01",name="标准高清包",status=status,installedBytes=used,sizeBytes=sum(p["sizeBytes"] for p in parts),
                  components=parts,managed=False,canInstall=False,canUninstall=False,
                  reason=(self.issues or [{"partial":"部分资源缺失。","unknown":"无法核验。","absent":"未安装。",
                    "conflict":"资源与原包不符。","installed":"已核验。"}[status]])[0])
        return dict(ok=True,pending=self.pending,message=(self.issues or ["扫描完成。"])[0],
                    freeBytes=shutil.disk_usage(self.root).free,packs=[pack,*[self.extra_pack(i,n) for i,n in OTHER.items()]])

    def scan(self):
        if not self.pending and self.req.get("archive"):
            self.source()
        if not self.files:return self.compact()
        self.inventory()
        pack = self.row("01", "标准高清包", set(self.files))
        pack.update(managed=bool(self.managed), canInstall=False,
                    canUninstall=False,
                    components=[self.row(c, n, {k for k in self.files if f"/{c}/" in k})
                                for c, n in PARTS.items()])
        rest = [self.extra_pack(i, n) for i, n in OTHER.items()]
        return dict(ok=True, message=(self.issues or ["扫描完成。"])[0], pending=self.pending,
                    packs=[pack, *rest], freeBytes=shutil.disk_usage(self.root).free,
                    needsPassword=bool(self.archive))

    def ready(self):
        if self.issues:
            raise Refusal(self.issues[0])
        for rel in ("work/release-263.lock", "work/offline263-active.request",
                    "work/update-txn", "work/mod-runtime/pending-change", "work/mod-mount-live",
                    "work/standalone-patch-txn", "work/decals-1.8.lock"):
            require(not os.path.lexists(self.root / rel), "请先退出游戏并完成其他事务。")

    def preview(self, action):
        self.ready()
        require(self.req.get("ids") == ["01"] and action in ("install", "uninstall"),
                "仅支持整包安装或卸载 01。")
        install = action == "install"
        require(install, "只支持安装预检。")
        if not self.files:
            self.source()
            needed=16*BLOCK+sum(v[2] for v in self.TOTALS.values())
            free=shutil.disk_usage(self.root).free
            return dict(ok=True,requiredBytes=needed,freeBytes=free,message="按完整包估算空间。")
        if install:
            require(self.req.get("archive"), "请选择 01 ZIP。")
            self.source()
        self.inventory()
        require(None not in self.bad.values(), "存在共享、只读、链接、额外数据流或无法访问的文件。")
        if install:
            require(not self.bad, "资源与清单冲突，已保留原文件。")
            require(self.missing, "01 已完整安装。")
            message = f"补入 {len(self.missing)} 项，保留已有文件。"
        else:
            require(self.good, "没有可安全移除的资源。")
            manual = len(self.good.keys() - self.managed.keys())
            message = f"移除已校验的 {len(self.good)} 项（含手装 {manual} 项），保留冲突项与清单外文件。"
        token = seal([str(self.root), identity(self.root.stat())[:2], action, self.version,
                      self.catalog["index"], self.arch_id, self.managed, self.good, self.bad, self.missing])
        # Stage only absent files, never a second full copy. Allow for metadata and clusters.
        needed = (16 if install else 4) * BLOCK
        if install:
            needed += sum((self.files[k][0] + 65535) // 65536 * 65536 for k in self.missing)
        free = shutil.disk_usage(self.root).free
        space = free >= needed
        return dict(ok=space, token=token if space else "", requiredBytes=needed, freeBytes=free,
                    reclaimBytes=0 if install else sum(self.files[k][0] for k in self.good),
                    needsPassword=install, message=message if space else
                    f"可用空间不足，需要 {needed / 2**30:.2f} GiB，剩余 {free / 2**30:.2f} GiB。")

    def slot(self, i):
        return self.txn / f"{i:05}.asset"

    def settle(self):
        if not inspect(self.txn, True):
            return
        plan = read_record(self.txn / "plan")
        prepared = read_record(self.txn / "prepared")
        commit = read_record(self.txn / "commit")
        require(not (prepared and commit), "资源事务标记冲突。")
        record = prepared or commit
        require(plan or not record, "资源事务缺少清单。")
        if plan:
            keys = plan["keys"]
            require(plan["index"] == self.catalog["index"] and plan["root"] == str(self.root)
                    and plan["action"] in ("install", "uninstall") and keys
                    and len(set(keys)) == len(keys) and set(keys) <= self.files.keys(),
                    "恢复清单不匹配。")
            install = plan["action"] == "install"
            if record:
                ids = record["ids"]
                require(ids.keys() == set(keys) and record["owned"].keys() <= self.files.keys(),
                        "恢复记录不匹配。")
                progress = Progress("清理资源" if commit else "恢复资源", len(keys))
                for i, key in enumerate(keys):
                    slot, target = self.slot(i), self.root / key
                    expected = ids[key]
                    if commit and install:
                        require(same(target, expected) and not inspect(slot), "已提交的资源有变更。")
                    elif prepared and not install:
                        if inspect(slot):
                            require(same(slot, expected) and not inspect(target),
                                    "原文件位置已被占用或隔离文件有变更。")
                            move(slot, target)
                        else:
                            require(same(target, expected), "原文件已变化，请核对后恢复。")
                    else:
                        if prepared and not inspect(slot) and same(target, expected):
                            require(verified(target, self.files[key]), "已写入的资源被修改，保留文件。")
                            move(target, slot)
                        if inspect(slot):
                            remove_verified(slot, expected, self.files[key])
                    progress.add(1)
                if commit:
                    owned = {**record["owned"], **ids} if install else {}
                    write_record(self.txn, "receipt", dict(schema=1, owned=owned),
                                 final=self.receipt)
                (self.txn / ("commit" if commit else "prepared")).unlink()
            elif install:
                # Staging was interrupted before any target could be changed.
                slots = read_record(self.txn / "slots")
                for i, key in enumerate(keys):
                    slot = self.slot(i)
                    if s := inspect(slot):
                        if slots:
                            require(identity(s)[:2] == slots["files"][i] and s.st_size <= self.files[key][0]
                                    and plain_data(slot), "暂存文件已被替换，已保留。")
                        else:
                            require(s.st_size == 0 and plain_data(slot), "暂存文件异常，已保留。")
                        slot.unlink()
            if inspect(self.txn / "slots"):
                (self.txn / "slots").unlink()
            (self.txn / "plan").unlink()
        for name in ("plan.tmp", "slots.tmp", "prepared.tmp", "receipt.tmp"):
            tmp = self.txn / name
            if inspect(tmp):
                tmp.unlink()
        self.txn.rmdir()

    def run(self):
        op = self.req["op"]
        if op == "scan":
            return self.scan()
        if op == "preview":
            return self.preview(self.req.get("action"))
        require(op=="recover" and self.pending, "仅支持检查或恢复中断事务。")
        require(self.files, "恢复需要原有的本地高清清单。")
        require(len(self.issues)==1, "请先核对游戏版本。")
        self.issues.clear()
        self.ready()
        make_directory(self.state)
        guard = self.state / "guard"
        inspect(guard)
        with guard.open("a+b") as lock:
            lock.seek(0)
            try:
                msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
            except OSError:
                raise Refusal("已有高清资源操作正在进行。") from None
            self.settle()
            return dict(ok=True,pending=False,message="恢复完成。")


def seal(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True).encode()).hexdigest()


def same(path, expected):
    s = inspect(path)
    return s is not None and identity(s) == expected


def make_directory(path):
    if not inspect(path, True):
        make_directory(path.parent)
        path.mkdir()
        inspect(path, True)


def move(src, dst, replace=False):
    require(inspect(src) and (not inspect(dst) or replace), "目标已存在。")
    if not move_file(str(src), str(dst), 8 | int(replace)):  # MOVEFILE_WRITE_THROUGH
        raise ctypes.WinError(ctypes.get_last_error())


def write_record(folder, name, value, final=None):
    tmp = folder / (name + ".tmp")
    if final and inspect(tmp):
        tmp.unlink()
    require(not inspect(tmp), "事务记录已存在。")
    raw = json.dumps({**value, "checksum": seal(value)}, separators=(",", ":")).encode()
    with tmp.open("xb") as dst:
        dst.write(raw)
        dst.flush()
        os.fsync(dst.fileno())
    move(tmp, final or folder / name, replace=bool(final))


def read_record(path):
    s = inspect(path)
    if not s:
        return None
    require(s.st_size < 4_000_000, "事务记录过大。")
    value = json.loads(path.read_bytes())
    digest = value.pop("checksum")
    require(value and digest == seal(value), "事务记录损坏。")
    return value


def main():
    session = None
    try:
        line = sys.stdin.buffer.readline(65537)
        require(len(line) <= 65536, "请求过长。")
        req = json.loads(line.decode("utf-8-sig"))
        session = Session(req, load_catalog())
        result = session.run()
    except Refusal as exc:
        result = dict(ok=False, message=str(exc))
    except OSError as exc:
        result = dict(ok=False, message=f"文件操作失败，请检查权限、占用与容量（{exc.errno}）。")
    except Exception:
        result = dict(ok=False, message="请求、清单或资源数据异常。")
    if session and not result["ok"]:
        result["pending"] = os.path.lexists(session.txn)
    emit(type="result", **result)


if __name__ == "__main__":
    main()
