import sys,json,hashlib,tempfile,zipfile
from pathlib import Path
from types import ModuleType


def run_checks(script,root,archive,baseline):
    module=ModuleType("data_installer")
    exec(compile(script,'standalone.py','exec'),module.__dict__)
    def exact():
        for path,h in baseline.items():
            assert module.file_hash(root/path)==h,path
    def preview():return module.run(root,'preview',archive)
    tests=[]
    def test(t):tests.append(t)
    def fail_if_valid(action):
        try:action()
        except (ValueError,OSError):return
        raise AssertionError('expected refusal')
    assert root.name=='fresh' and not any((root/'Offline263/Save').iterdir()) and archive.name=='source.zip'
    exact()
    for path in ['../Save','C:/file','a/..','a\\b','foo:bar','CON.txt',' .bad']:
        fail_if_valid(lambda:module.relative(path))
    test('traversal and reserved names')
    with tempfile.TemporaryDirectory(dir=archive.parent) as folder:
        bad=Path(folder)/"unsafe.zip"
        with zipfile.ZipFile(bad,'w') as z:
            z.writestr('patch-manifest.json',json.dumps({'kind':'openwt.standalone-patch'}))
            z.writestr('apply_standalone_patch.py','raise SystemExit("must not run")')
        fail_if_valid(lambda:module.run(root,'preview',bad))
    test('untrusted archive refused')
    first=preview()
    assert len(first['conflicts'])==2 and first['fc']=={'version':'1.2.0','enabled':True}
    test('name and composer conflicts; fc metadata')
    fail_if_valid(lambda:module.run(root,'install',archive,'bad-token'))
    exact()
    test('stale authorization rejected')
    def error(phase,i):
        if phase=='decal' and i==19:raise OSError('planned texture interruption')
    try:module.run(root,'install',archive,first['token'],error)
    except ValueError as exc: assert 'planned texture' in str(exc),str(exc)
    else:raise AssertionError
    exact()
    assert not (root/module.STORE/'pending.json').exists()
    test('automatic rollback on interrupted cache write')
    class Crash(BaseException):pass
    def interrupt(phase,i):
        if phase=='op' and i==62:raise Crash()
    try:module.run(root,'install',archive,first['token'],interrupt)
    except Crash:pass
    else:raise AssertionError
    assert (root/module.STORE/'pending.json').exists()
    fail_if_valid(preview)
    result=module.run(root,'recover')
    exact()
    assert result['restored']==63 and result['removed']==8130
    test('pending transaction blocks preview; 63 files and 8130 textures restored')
    plan=preview()
    applied=module.run(root,'install',archive,plan["token"])
    assert applied['target']==module.FINAL
    assert preview()['already']
    assert not any((root/'Offline263/Save').iterdir())
    for path in ('Mod/config.json','Mod/wop.fc.zip'):
        assert module.file_hash(root/path)==baseline[path]
    test('139 files and 8130 textures verified; mod, switches and empty save intact')
    target=root/module.COMPOSER
    saved=target.read_bytes()
    try:
        target.write_bytes(saved+b'\n# local fixture change\n')
        assert preview()['blocked']
        fail_if_valid(lambda:module.run(root,'undo'))
        assert target.read_bytes().endswith(b'# local fixture change\n')
    finally:
        target.write_bytes(saved)
    test('post-upgrade edits block reinstall and undo')
    result=module.run(root,'undo')
    assert result['restored']==139 and result['removed']==8130
    exact()
    test('manual undo restored all baseline hashes and absences')
    return tests


if __name__=='__main__':
    here=Path(__file__).resolve().parent
    game=Path.cwd().resolve()
    assert not sys.flags.optimize
    assert game.name=='fresh' and (game.parent/'isolated.fixture').is_file()
    script=(here/'standalone.py').read_text('utf-8-sig').replace(
        '@BASE_TABLE@',(here.parent/'standalone-base.json').read_text('utf-8-sig'))
    baseline=json.loads((game.parent/'fixture-base.json').read_bytes())
    assert len(baseline)==151 and not (game/'.wop-launcher').exists()
    tests=run_checks(script,game,game.parent/'source.zip',baseline)
    (game.parent/'results.json').write_text(json.dumps(tests,indent=2),encoding='utf-8')
    print(tests)
