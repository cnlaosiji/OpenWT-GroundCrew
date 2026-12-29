# SPDX-License-Identifier: GPL-3.0-only
"""OpenWT 1.0.2 read-only local slots. JSON in/out, no client or account bridge."""
import os, sys, json, re, hashlib, sqlite3, contextlib, tempfile, uuid, stat, io, zipfile, csv
from pathlib import Path
ROOT=Path.cwd()
BUILD='2.63.0.32-9501ac2dfa2269b3'
SAVE='Offline263/Save'
STORE='.wop-launcher/local-profile'
HASHES={
    'market-native-candidates':'60706f1dace8136413955b9568f0aca91d69781c771036e182eb8a395c717ff3',
    'unit-catalog-263':'349290c8aa42c3264bd0e0ad5cdc5be68766c561ecac0a98afc20d4327da6126',
    'market-catalog':'7e2f3f73396384eeeef229c9298f8eba22451c1655c39ae0151fa5e67377f249',
    'hidden-vehicle-pool':'b85d078206607b36c36849e3d990db88219a918bd4f58c771e0ecdcdab5752f3',
    'modification-catalog':'3c3a4ca6924fc4190f8c9c2affe95e4ce76b9be9dfa3847c5de74adcba70a0b9',
}
sys.path[:0]=[str(ROOT/'tools'),str(ROOT/'backend'),str(ROOT)]
def check(ok,message):
    if not ok:raise ValueError(message)
def sha(b):return hashlib.sha256(b).hexdigest()
def encode(x):return json.dumps(x,ensure_ascii=False,sort_keys=True,allow_nan=False,separators=(',',':')).encode()
def path(name):
    p=ROOT
    for piece in name.split('/'):
        check(piece and piece not in ('.','..') and not re.search(r'[\\:~]',piece) and not os.path.isreserved(piece),'路径不合法')
        p=p/piece
        if os.path.lexists(p):
            a=p.lstat()
            check(not a.st_file_attributes&stat.FILE_ATTRIBUTE_REPARSE_POINT and
                  (p.is_dir() or a.st_nlink==1),'拒绝链接路径')
    return p
def read(p,limit=64<<20):
    check(p.is_file() and p.stat().st_size<=limit,'文件不存在或过大 '+p.name)
    return p.read_bytes()
def idle():
    for n in ['work/offline263-active.request','work/update-txn','work/mod-runtime/pending-change','work/mod-mount-live','work/standalone-patch-txn','.wop-launcher/standalone/pending.json']:
        check(not path(n).exists(),'游戏、挂载或未完成事务占用目录')
def host():
    check(ROOT.resolve()==ROOT and sys.platform=='win32','请选择本机目录')
    for f in ['client','published']:
        d=json.loads(read(path('manifests/'+f+'.json')))
        check(d.get('buildId')==BUILD,'尚未适配此构建')
        if f=='client':check(d.get('profileRoot')=='Offline263' and d.get('openwtVersion')=='1.0.2','未知存档位置或版本')
    idle()
def data(name):
    raw=read(path('data/'+name+'.json'))
    check(sha(raw)==HASHES[name],'本机构建数据不匹配 '+name)
    return json.loads(raw)
def archive(name):
    import wtvromfs as v
    a=v.load_archive(path('client/'+name+'.vromfs.bin'))
    check(not a.warnings and not v.checksum_problems(a),'资源校验失败 '+name)
    return a
def member(a,key):
    e=next(x for x in a.inner.entries if x.name==key)
    return a.inner_bytes[e.offset:e.offset+e.size]
def vehicles(allow):
    units=data('unit-catalog-263')['units']
    pool=data('hidden-vehicle-pool')
    market={x.get('unit') for x in data('market-catalog')['items'].values()}
    candidates=data('market-native-candidates')['items']
    market.update(candidates)
    market.update(x.get('unit') for x in candidates.values())
    mods=data('modification-catalog')['units']
    blocked=set(pool['excludedUnits']+pool['pendingResourceUnits'])|{'ju_88g_1_mistel'}
    aces=archive('aces')
    paths={e.name.decode('utf8','ignore').lower() for e in aces.inner.entries if e.size}
    loc=member(archive('lang'),b'lang/units.csv').decode('utf-8-sig')
    names={r[0][:-5]:r[10] or r[1] for r in csv.reader(io.StringIO(loc),delimiter=';') if len(r)>10 and r[0].endswith('_shop')}
    result={}
    for k,d in units.items():
        if not re.fullmatch(r'[A-Za-z0-9_-]+',k):continue
        if k in blocked or k not in mods or d.get('masterUnit') or not d.get('inShop') or k.startswith(('nt_','mod_')):continue
        if d.get('event')=='nuclear_thunder' and k not in ('b_52h','tu_95m'):continue
        if not any('gamedata/'+prefix+'/'+k.lower()+'.blk' in paths for prefix in (
            'flightmodels','units/tankmodels','units/shipmodels')):continue
        group=d.get('shopGroup')
        if group not in ('army','fleet','aviation','helicopters','ships','boats'):continue
        special=(allow.get('build')==BUILD and k in allow['units'] and k in pool['approvedUnits']
            and not d.get('marketplaceItemdefId') and k not in market and not d.get('normalResearch')
            and d.get('marketplaceItemdefId')==0)
        result[k]=dict(id=k,name=names.get(k,k),country=d['country'].removeprefix('country_'),group=group,
                       rank=d.get('rank'),br=d.get('battleRating'),special=bool(special))
    return units,result
DEFAULT={'rewardMultiplier':1,'airAiRealistic':False,'randomFactions':False,'allowCivilWar':False,'civilWarChance':15}
def options(profile):
    import ground_ai_difficulty as ai
    opt=profile["options"]
    cfg=ai.validate_config(opt.get('groundAiConfig',{}))
    if 'groundAiConfig' not in opt:
        counts=opt.get('groundAiCounts') or {}
        weights={k:min(127,max(0,int(counts.get(k,0)))) for k in ('standard','hard','nightmare')}
        total=sum(weights.values())
        for side in ('enemy','ally'):
            if opt.get('disableAiSpaa'):cfg[side]['spaaCap']=0
            if total:
                base=max(31,total)
                weights['basic']=base-total
                cfg[side].update(preset='custom',weights={k:(weights[k]*100+base//2)//base for k in ai.CONFIG_TIERS})
    return {**{k:opt.get(k,v) for k,v in DEFAULT.items()},'groundAiConfig':cfg}
def database(slot):
    check(isinstance(slot,str) and slot not in ('.','..') and '/' not in slot and len(slot)<=90,'无效存档名')
    folder=SAVE+'/'+slot+'/'
    check(path(folder+'account.json').is_file(),'缺少账号文件')
    p=path(folder+'profile.sqlite3')
    check(p.is_file() and p.stat().st_size>0,'存档尚未初始化')
    for ext in ('-wal','-journal','-shm'):
        other=path(folder+p.name+ext)
        check(not other.exists() or other.stat().st_size==0,'存档尚未关闭，请先通过游戏正常退出')
    return p
def load(db):
    check(not db.execute('SELECT 1 FROM combat_overlay LIMIT 1').fetchone(),'存在未合并的战斗进度')
    check(not db.execute('SELECT 1 FROM pending_battles LIMIT 1').fetchone(),'仍有战斗待结算')
    rev,value=db.execute('SELECT revision,value FROM profile WHERE id=1').fetchone()
    p=json.loads(value)
    check(p.get('schemaVersion')==1 and isinstance(p.get('options'),dict) and isinstance(p.get('ownedUnits'),list)
          and isinstance(p.get('unlockedUnits'),list) and not p.get('activeBattle'),'活动战斗或存档结构不兼容')
    return rev,p
def slots():
    root=path(SAVE)
    if not root.exists():return []
    result=[]
    for entry in sorted(root.iterdir()):
        if not entry.is_dir():continue
        try:
            p=database(entry.name)
            with contextlib.closing(sqlite3.connect(p.as_uri()+'?mode=ro&immutable=1',uri=True)) as db:
                db.execute('PRAGMA trusted_schema=OFF')
                rev,profile=load(db)
            result.append(dict(slot=entry.name,revision=rev,count=len(profile['ownedUnits']),battles=profile.get('battleCount',0)))
        except Exception as e:result.append(dict(slot=entry.name,error=str(e)[:110]))
    return result

def read_slot(slot):
    p=database(slot)
    with contextlib.closing(sqlite3.connect(p.as_uri()+"?mode=ro&immutable=1",uri=True)) as db:
        db.execute("PRAGMA trusted_schema=OFF")
        rev,profile=load(db)
        return dict(slot=slot,revision=rev,digest=sha(encode(profile)),owned=profile["ownedUnits"],canUndo=False,
            battles=profile.get("battleCount",0),wins=profile.get("wins",0),silver=profile.get("silver",0),
            gold=profile.get("gold",0),config=options(profile),customAi="groundAiConfig" in profile["options"])
def run(req,allow):
    op=req.get('op')
    check(op in ('slots','load','vehicles') and set(req)<={'op','slot'},'首测存档只读')
    host()
    check(not path('work/release-263.lock').exists(),'游戏正在运行')
    if op=='slots':return dict(slots=slots())
    if op=='vehicles':return dict(units=list(vehicles(allow)[1].values()))
    return read_slot(req['slot'])
if __name__=='__main__':
    try:
        command=json.loads(sys.stdin.buffer.read())
        result=run(command['request'],command['allow'])
        print(json.dumps(dict(ok=True,**result),ensure_ascii=False))
    except Exception as e:
        print(json.dumps(dict(ok=False,error=str(e)[:450]),ensure_ascii=False))
        raise SystemExit(1)
