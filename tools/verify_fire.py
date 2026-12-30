# SPDX-License-Identifier: GPL-3.0-only
"""Check the text-only legacy packages without installing anything or accessing the network."""
import io,zipfile,hashlib,json
from pathlib import Path
root=Path(__file__).resolve().parents[1]/'src'
hashes={'wop.fc.zip':'74cf5b388e58a5cde1ec262d556e5e01f45dff297f88e0b02d9a9759eecf62fb','wop.fc.adapter.zip':'51bd84b43a98e2586d7ddd74725c3212ab8eac361f2e8c523f427ed4c4c8b215'}
for n,h in hashes.items():
    raw=(root/'trusted-fire'/n).read_bytes()
    if hashlib.sha256(raw).hexdigest()!=h:raise ValueError(n)
    result=io.BytesIO()
    with zipfile.ZipFile(io.BytesIO(raw)) as z,zipfile.ZipFile(result,'w') as out:
        for name in z.namelist():
            text=z.read(name)
            text.decode('utf-8')
            i=zipfile.ZipInfo(name,(2026,1,1,0,0,0))
            i.create_system=3
            i.external_attr=0o100644<<16
            out.writestr(i,text,zipfile.ZIP_DEFLATED,compresslevel=9)
    if result.getvalue()!=raw:raise ValueError('ZIP output differs. Check zlib version for '+n)
    print(h,n)
folder=root/'scripts/ai213'
lock=json.loads((folder/'trust.json').read_bytes())
if lock['version']!='2.1.3' or lock['id']!='wop.fc' or len(lock['files'])!=9:raise ValueError('unexpected manifest')
for name,h in lock['files'].items():
    if Path(name).name!=name or hashlib.sha256((folder/name).read_bytes()).hexdigest()!=h:raise ValueError(name)
print('Paired service snapshot checked. External trial downloads are not needed.')
