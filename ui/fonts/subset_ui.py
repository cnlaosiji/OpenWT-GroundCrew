from pathlib import Path
from fontTools.ttLib import TTFont
from fontTools import subset
import sys
root=Path('ui')
font=TTFont(sys.argv[1])
chars=set(''.join((root/name).read_text(encoding='utf-8-sig') for name in ('ui.html','controls.js','app.js','ui.css','../Core.cs','../Mods.cs','../Patch.cs','../Feed.cs','../Program.cs','open.js','../OpenWt.cs','../OpenShell.cs','../Standalone.cs','../scripts/standalone.py','../OpenOptions.cs','../ModTags.cs','crew.js','../CrewShell.cs','../CrewSwap.cs','../CrewUpdate.cs','../ReleasePolicy.cs','center.js','../CatalogCenter.cs','../CatalogFormat.cs','../CatalogSource.cs','../PairBridge.cs','../CenterShell.cs','feedback.js','../Feedback.cs')))
chars.update(''.join(chr(u) for u in range(32,127)))
chars.update('乌与声明、表里之间无风の涟。，！？《》【】「」：；（）“”‘’…—＋－％　～·✓→×')
chosen=set(map(ord,chars))-{9,10,13}
missing=chosen-set(font.getBestCmap())
print('glyphs',len(chosen),'missing',list(map(hex,missing)))
opts=subset.Options()
opts.flavor='woff2'
opts.name_IDs=['*']
opts.name_languages=['*']
opts.hinting=True
job=subset.Subsetter(options=opts)
job.populate(unicodes=chosen)
job.subset(font)
out=root/'fonts/NotoSansSC-UI.woff2'
font.flavor='woff2'
font.save(out)
test=TTFont(out)
print(out, out.stat().st_size,[(a.axisTag,a.minValue,a.maxValue) for a in test['fvar'].axes])
assert not (chosen - missing) - set(test.getBestCmap())
