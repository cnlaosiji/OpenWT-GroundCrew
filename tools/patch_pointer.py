# SPDX-License-Identifier: GPL-3.0-only
"""Offline static pointer for GroundCrew cumulative fixes. No signing or network."""
import argparse, base64, hashlib, json, os, re, subprocess, sys, tempfile
from pathlib import Path

HERE=Path(__file__).resolve().parent
ID='groundcrew.fixes.v1_0_2'
BASE='0.1.1'
INDEX='fixes-catalog.json'
SIG=INDEX+'.sig'
ZIP=ID+'.zip'
STATIC_URL='https://raw.githubusercontent.com/cnlaosiji/OpenWT-GroundCrew-Updates/main/fixes/1.0.2/latest.json'
DOWNLOAD='https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates/releases/download/'
BUILD='2.63.0.32-9501ac2dfa2269b3'
CLIENT_HASH='bcd38271b6259b2c0ee1f12a10259d64c6511ddfc7eb8e9b2f0c55a78600af8a'
PIN='718c333a968c67763d0a480ef203045b8ca676d2a374673780dd5a82de5660d0'
BUILTIN={INDEX:'afb2c06143320cf0a67f63fb1ae316f30ca4acf16859620c655e05f0345fbd6e',
         SIG:'ce5e1ca64f3b6519d1c99dfac741b24039dc6b504dbfecca9706af2789ca827c',
         ZIP:'3ceb70ecaf319303d3514634179016777a88ab0d96575a8425bdc2d35167eaf3'}
MAX_POINTER=96*1024
PS=r"""
$ErrorActionPreference='Stop'
$der=[Convert]::FromBase64String('MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAET8+AYTf5yelDuJS4ND6yRTXKlocWBuACq6/GdJ+d28l8/Fl9H7obQOvFDlfY2+x1EP8oMNAnpRjAcVjSaqXtEA==')
$k=[Security.Cryptography.ECDsa]::Create()
try{
 $used=0
 $k.ImportSubjectPublicKeyInfo($der,[ref]$used)
 if($used -ne $der.Length -or $k.ExportParameters($false).Curve.Oid.Value -cne '1.2.840.10045.3.1.7'){throw 'SPKI'}
 $raw=[Convert]::FromBase64String([Console]::ReadLine())
 $sig=[Convert]::FromBase64String([Console]::ReadLine())
 if(!$k.VerifyData($raw,$sig,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)){exit 3}
 [Console]::Write([Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($k.ExportSubjectPublicKeyInfo())))
}finally{$k.Dispose()}
"""
def require(ok,msg):
    if not ok:raise ValueError(msg)
def sha(b):return hashlib.sha256(b).hexdigest()
def version(s):
    require(type(s) is str and re.fullmatch(r'(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){2}',s),'invalid version')
    v=tuple(map(int,s.split('.')))
    require(v>=(0,1,1),'below 0.1.1')
    return v
def bounded(path,limit):
    require(path.is_file() and not path.is_symlink() and not getattr(path.lstat(),'st_file_attributes',0)&1024,'regular file required: '+path.name)
    with path.open('rb') as f:b=f.read(limit+1)
    require(0<len(b)<=limit,'size: '+path.name)
    return b
def decode(raw):
    def obj(pairs):
        require(len(pairs)==len(dict(pairs)),'duplicate JSON key')
        return dict(pairs)
    def invalid(_):raise ValueError('invalid number')
    return json.loads(raw.decode('utf8'),object_pairs_hook=obj,parse_constant=invalid,parse_float=invalid)
def fields(d,names):
    require(type(d) is dict and set(d)==set(names.split()),'unexpected JSON fields')
def b64(s):
    require(type(s) is str and s.isascii(),'Base64 text expected')
    raw=base64.b64decode(s,validate=True)
    require(s==base64.b64encode(raw).decode(),'noncanonical Base64')
    return raw
def authenticate(raw,sig):
    require(0<len(raw)<=65536 and len(sig)==88 and len(b64(sig.decode('ascii')))==64,'invalid signature or catalog length')
    proc=subprocess.run(['pwsh','-NoLogo','-NoProfile','-NonInteractive','-Command',PS],
                        input=base64.b64encode(raw)+b'\n'+sig+b'\n',capture_output=True,timeout=20)
    require(proc.returncode==0 and proc.stdout==PIN.encode(),'catalog signature or SPKI rejected')
def validate_catalog(d):
    fields(d,'schema product id version openwtVersion buildId category cumulative includes notes package members')
    v=d['version']
    version(v)
    require(type(d['schema']) is int and d['schema']==1 and d['product']=='OpenWT-GroundCrew-Fixes'
            and d['id']==ID and d['openwtVersion']=='1.0.2' and d['buildId']==BUILD and d['category']=='版本补丁'
            and d['cumulative'] is True,'invalid identity or build')
    ids=d['includes']
    require(type(ids) is list and 2<=len(ids)<=256
            and all(type(x) is str and re.fullmatch(r'GC102-[0-9]{3,5}',x) for x in ids)
            and len(set(ids))==len(ids) and {'GC102-001','GC102-002'}<=set(ids),'invalid included fixes')
    note=d['notes']
    require(type(note) is str and note.strip() and len(note.encode('utf-16-le'))<=8192
            and not re.search(r'[\x00-\x08\x0b\x0c\x0e-\x1f\x7f-\x9f]',note),'invalid notes')
    pkg=d['package']
    fields(pkg,'file url size sha256')
    fields(d['members'],'delta.json fixes.json FIXES.md')
    require(pkg['file']==ZIP and pkg['url']==DOWNLOAD+ID+'-v'+v+'/'+ZIP
            and type(pkg['size']) is int and 0<pkg['size']<=1048576,'invalid package URL or size')
    require(all(type(h) is str and re.fullmatch('[0-9a-f]{64}',h) for h in [pkg['sha256'],*d['members'].values()]),'invalid digest')
def parse_pointer(data):
    require(0<len(data)<=MAX_POINTER,'pointer size')
    e=decode(data)
    fields(e,'schema catalog signature')
    require(type(e['schema']) is int and e['schema']==1,'invalid schema')
    raw=b64(e['catalog'])
    require(type(e['signature']) is str,'signature text expected')
    sig=e['signature'].encode('ascii')
    authenticate(raw,sig)
    d=decode(raw)
    validate_catalog(d)
    if d['version']==BASE:
        require(sha(raw)==BUILTIN[INDEX] and sha(sig)==BUILTIN[SIG] and d['package']['sha256']==BUILTIN[ZIP],'0.1.1 is immutable')
    return d,raw,sig
def encode_pointer(raw,sig):
    obj=dict(schema=1,catalog=base64.b64encode(raw).decode('ascii'),signature=sig.decode('ascii'))
    return (json.dumps(obj,separators=(',',':'))+'\n').encode('ascii')
def advance(candidate,previous,expected):
    d,raw,sig=candidate
    require(version(d['version'])==version(expected),'unexpected target version')
    if previous is None:
        require(expected==BASE,'bootstrap restricted to 0.1.1')
        return 'bootstrap'
    prev,old,signature=previous
    before,after=version(prev['version']),version(expected)
    require(after>=before,'downgrade refused')
    if after==before:
        require(d['package']==prev['package'] and raw==old and sig==signature,'same version changed')
        return 'unchanged'
    require(set(prev['includes'])<=set(d['includes']),'candidate omits previous fixes')
    require(d['package']['sha256']!=prev['package']['sha256'],'same ZIP cannot be relabelled')
    return 'upgrade'
def client_path():
    exe=(HERE.parent/'rc6-client/delivery/OpenWTFixes.exe' if HERE.name=='rc7-publisher'
         else HERE.parent/'src/trusted-fixes/OpenWTFixes.exe')
    require(sha(bounded(exe,1048576))==CLIENT_HASH,'wrong check client')
    return exe
def client_check(items,d,workspace):
    # Never execute a program from a patch, its directory or the output.
    exe=client_path()
    with tempfile.TemporaryDirectory(dir=workspace,prefix='verify-') as tmp:
        for k,v in items.items():(Path(tmp)/k).write_bytes(v)
        env=dict(os.environ)
        for key in list(env):
            if key.upper() in ('DOTNET_STARTUP_HOOKS','DOTNET_ADDITIONAL_DEPS','DOTNET_SHARED_STORE',
                               'CORECLR_ENABLE_PROFILING','COR_ENABLE_PROFILING'):del env[key]
        proc=subprocess.run([str(exe),'check','--local',str(Path(tmp).resolve())],cwd=tmp,env=env,
                            capture_output=True,timeout=30)
        require(proc.returncode==0,'pinned client rejected signature, members or delta')
        r=decode(proc.stdout)
        require(r['ok'] is True and r['verified'] is True and r['version']==d['version'] and r['installedVersion']==''
                and r['buildId']==BUILD and r['id']==ID and r['sha256']==sha(items[ZIP]),'unexpected check result')
def verify_data(data,assets,zip_path,expected,previous,workspace):
    candidate=parse_pointer(data)
    d,raw,sig=candidate
    transition=advance(candidate,parse_pointer(bounded(previous,MAX_POINTER)) if previous else None,expected)
    if assets:
        require(raw==bounded(assets/INDEX,65536) and sig==bounded(assets/SIG,88),'attachment mismatch')
        zip_path=assets/ZIP
    payload=bounded(zip_path,1048576)
    pkg=d['package']
    require(len(payload)==pkg['size'] and sha(payload)==pkg['sha256'],'ZIP digest or size mismatch')
    items={INDEX:raw,SIG:sig,ZIP:payload}
    client_check(items,d,workspace)
    return dict(ok=True,version=expected,transition=transition,spki=PIN,pointerBytes=len(data),pointerSha256=sha(data),
                files={n:sha(v) for n,v in items.items()},client=CLIENT_HASH),items
def save(path,files):
    require(not os.path.lexists(path) and path.parent.is_dir(),'output exists or parent missing')
    with tempfile.TemporaryDirectory(dir=path.parent,prefix='pointer-') as tmp:
        t=Path(tmp)
        if type(files) is bytes:
            new=t/'latest.json'
            new.write_bytes(files)
            require(new.read_bytes()==files,'output mismatch')
            # Hard link fails atomically if another writer already created the target.
            os.link(new,path)
        else:
            new=t/'verified'
            new.mkdir()
            for n,b in files.items():(new/n).write_bytes(b)
            require(all((new/n).read_bytes()==b for n,b in files.items()),'restoration mismatch')
            new.rename(path)
def run(argv=None):
    args=argparse.ArgumentParser(description=__doc__)
    sub=args.add_subparsers(dest='op',required=True)
    for op in ('create','verify'):
        p=sub.add_parser(op)
        p.add_argument('--version',required=True)
        g=p.add_mutually_exclusive_group(required=True)
        g.add_argument('--bootstrap',action='store_true')
        g.add_argument('--previous',type=Path)
        if op=='create':
            p.add_argument('--assets',type=Path,required=True)
            p.add_argument('--out',type=Path,required=True)
        else:
            p.add_argument('--pointer',type=Path,required=True)
            s=p.add_mutually_exclusive_group(required=True)
            s.add_argument('--assets',type=Path)
            s.add_argument('--zip',type=Path)
            p.add_argument('--restore-to',type=Path)
    a=args.parse_args(argv)
    version(a.version)
    if a.op=='create':
        data=encode_pointer(bounded(a.assets/INDEX,65536),bounded(a.assets/SIG,88))
    else:data=bounded(a.pointer,MAX_POINTER)
    local=HERE/'.local'
    report,items=verify_data(data,a.assets,getattr(a,'zip',None),a.version,a.previous,local if local.is_dir() else None)
    if a.op=='create':save(a.out,data)
    elif a.restore_to:save(a.restore_to,items)
    return report
if __name__=='__main__':
    try:print(json.dumps(run(),ensure_ascii=True))
    except (OSError,ValueError,subprocess.SubprocessError,KeyError,TypeError,RecursionError) as exc:
        print(json.dumps({'ok':False,'error':str(exc)},ensure_ascii=True),file=sys.stderr)
        sys.exit(1)
