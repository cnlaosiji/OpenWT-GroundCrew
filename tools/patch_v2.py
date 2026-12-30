# SPDX-License-Identifier: GPL-3.0-only
"""Offline verification of already signed v2 attachments. No network or signing."""
from pathlib import Path
import argparse,json,sys,io,zipfile
import patch_pointer as p
from patch_pointer import bounded,require,sha,fields,decode,version,ZIP,INDEX,SIG

STATIC_URL=p.STATIC_URL.removesuffix('latest.json')+'latest-v2-072.json'
LOCK='74c88a132f8a3502add69143cb718b6ae63c139b8cc9c690585ea2b3ff52bb62'
def validate(d):
    fields(d,'schema id product version buildId openwtVersion category cumulative includes notes package members targets minLauncherVersion')
    require(type(d['schema'])==int and d['schema']==2 and version(d['version'])>=(0,1,3),'v2 identity')
    require(d['minLauncherVersion']=='0.7.2' and version(d['version'])>=(0,1,8),'unsupported launcher requirement')
    policy=bounded(Path(__file__).resolve().parent.parent/'fixes-client/targets.json',65536)
    require(sha(policy)==LOCK,'unexpected target policy')
    names=decode(policy)
    ref=bounded(Path(__file__).resolve().parent.parent/'fixes-client/bridge016.json',65536)
    require(sha(ref)=='b0630ecca3957e59b9db246582d704facaf0110284edf0ea432057ddf0a440a1','bridge mismatch')
    t=d['targets']
    require(type(t)==list and 1<=len(t)<=32 and all(type(k)==str and k in names for k in t) and t==sorted(set(t)),'unauthorized targets')
    require('core/mode_gui.py' not in t,'core/mode_gui.py 由火控适配器 pins.stock 锁定，完成火控共存验证前禁止发行')
    if 'core/session_composer.py' in t:
        require('core/reactive_gui.py' in t and 'GC102-014' in d['includes'],'missing bridge companion')
    require(d['package']['url']==p.DOWNLOAD+p.ID+'-p2-v'+d['version']+'/'+ZIP,'v2 URL mismatch')
    # Apply the same field and digest rules as v1, without modifying signed bytes.
    shadow={k:v for k,v in d.items() if k not in ('minLauncherVersion','targets')}
    shadow.update(schema=1,package={**d['package'],'url':p.DOWNLOAD+p.ID+'-v'+d['version']+'/'+ZIP})
    p.validate_catalog(shadow)
def reserved_guard(delta):
    for group in ('before','changes'):
        require(type(delta[group])==dict and 'core/mode_gui.py' not in delta[group],'core/mode_gui.py 保留文件不得列为依赖或修改项，火控共存验证尚未完成')
def bridge_check(d,payload):
    ref=bounded(Path(__file__).resolve().parent.parent/'fixes-client/bridge016.json',65536)
    require(sha(ref)=='b0630ecca3957e59b9db246582d704facaf0110284edf0ea432057ddf0a440a1','unknown bridge')
    with zipfile.ZipFile(io.BytesIO(payload)) as z:
        require(sorted(z.namelist())==['FIXES.md','delta.json','fixes.json'],'only three data members')
        entry=z.getinfo('delta.json')
        require(0<entry.file_size<524288 and entry.compress_type in (0,8),'invalid delta')
        raw=z.read(entry)
        require(sha(raw)==d['members']['delta.json'],'delta digest')
        delta=decode(raw)
        reserved_guard(delta)
        if 'core/session_composer.py' not in d['targets']:return
        change=delta['changes']['core/session_composer.py']
        require(change==decode(ref)['stock'],'stock session bridge required')
def parse(raw,allow_prior_v1=False):
    e=decode(raw)
    fields(e,'schema catalog signature')
    require(type(e['schema'])==int and e['schema']==1 and type(e['signature'])==str,'envelope')
    b=p.b64(e['catalog']);sig=e['signature'].encode('ascii')
    p.authenticate(b,sig)
    d=decode(b)
    if allow_prior_v1 and d.get('schema')==1:return p.parse_pointer(raw)
    validate(d)
    return d,b,sig
def run():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--assets',required=True,type=Path)
    parser.add_argument('--version',required=True)
    parser.add_argument('--previous',required=True,type=Path)
    mode=parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--out',type=Path)
    mode.add_argument('--verify',type=Path)
    a=parser.parse_args()
    items={k:bounded(a.assets/k,n) for k,n in [(INDEX,65536),(SIG,88),(ZIP,1048576)]}
    raw=bounded(a.verify,p.MAX_POINTER) if a.verify else p.encode_pointer(items[INDEX],items[SIG])
    require(len(raw)<=p.MAX_POINTER,'pointer too large')
    current=parse(raw);d,b,sig=current
    require(b==items[INDEX] and sig==items[SIG],'pointer and assets differ')
    change=p.advance(current,parse(bounded(a.previous,p.MAX_POINTER),True),a.version)
    require(d['package']['size']==len(items[ZIP]) and d['package']['sha256']==sha(items[ZIP]),'wrong ZIP')
    bridge_check(d,items[ZIP])
    p.client_check(items,d,None)
    if a.out:
        require(a.out.name=='latest-v2-072.json','separate v2 filename required')
        p.save(a.out,raw)
    print(json.dumps(dict(ok=True,version=d['version'],transition=change,sha256=sha(raw),targets=d['targets'])))
if __name__=='__main__':
    try:run()
    except (ValueError,KeyError,TypeError,OSError,RecursionError) as e:
        sys.exit('Verification failed: '+str(e))
