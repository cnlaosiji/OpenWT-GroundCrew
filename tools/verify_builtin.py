# SPDX-License-Identifier: GPL-3.0-only
"""Run from the source archive. Recreate the pinned 0.1.1 ZIP in memory, no signing or installation."""
from pathlib import Path
import json, hashlib, io, zipfile
def verify(source,assets):
    expected='3ceb70ecaf319303d3514634179016777a88ab0d96575a8425bdc2d35167eaf3'
    catalog=(assets/'fixes-catalog.json').read_bytes()
    if hashlib.sha256(catalog).hexdigest()!='afb2c06143320cf0a67f63fb1ae316f30ca4acf16859620c655e05f0345fbd6e':
        raise ValueError('catalog changed')
    if hashlib.sha256((assets/'fixes-catalog.json.sig').read_bytes()).hexdigest()!='ce5e1ca64f3b6519d1c99dfac741b24039dc6b504dbfecca9706af2789ca827c':
        raise ValueError('signature changed')
    meta=json.loads(catalog)
    out=io.BytesIO()
    with zipfile.ZipFile(out,'w',allowZip64=False) as z:
        for name in ['delta.json','fixes.json','FIXES.md']:
            data=(source/name).read_bytes()
            if hashlib.sha256(data).hexdigest()!=meta['members'][name]:
                raise ValueError(name+' differs from the pinned data')
            info=zipfile.ZipInfo(name,(2026,1,1,0,0,0))
            info.create_system=0
            info.external_attr=32
            z.writestr(info,data,zipfile.ZIP_STORED)
    raw=out.getvalue()
    if hashlib.sha256(raw).hexdigest()!=expected or raw!=(assets/'groundcrew.fixes.v1_0_2.zip').read_bytes():
        raise ValueError('data ZIP differs from pinned 0.1.1')
    return expected
if __name__=='__main__':
    root=Path(__file__).resolve().parent.parent
    print(verify(root/'fixes-data',root/'src/trusted-fixes/builtin'))

