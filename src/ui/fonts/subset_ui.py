from pathlib import Path
from fontTools.ttLib import TTFont
from fontTools import subset
import sys
root=Path('ui')
font=TTFont(sys.argv[1])
chars=set(''.join((root/name).read_text(encoding='utf-8-sig') for name in ('ui.html','controls.js','app.js','ui.css','../Core.cs','../Mods.cs','../Patch.cs','../Feed.cs','../Program.cs','open.js','../OpenWt.cs','../OpenShell.cs','../OpenLaunch.cs','../Standalone.cs','../scripts/standalone.py','../OpenOptions.cs','../ModTags.cs','crew.js','../LauncherMirror.cs','../CrewShell.cs','../CrewSwap.cs','../CrewUpdate.cs','../ReleasePolicy.cs','center.js','authors.js','featured.js','handbook.js','handbook.json','../CreatorKit.cs','../AuthorShell.cs','../CatalogCenter.cs','../CatalogFormat.cs','../CatalogSource.cs','../PairBridge.cs','../CenterShell.cs','feedback.js','../Feedback.cs','station.js','../Station.cs','../Fixes.cs','../DropPlan.cs','../PatchReleases.cs','../GithubRequests.cs','../StaticPatch.cs','../PatchDownload.cs','../FixesTransport.cs','../QuickSettings.cs','../LocalArt.cs','../scripts/quick.py','../FirstTest.cs','../HqBackend.cs','../HqShell.cs','hq.js','../scripts/offline.py')))
if Path('FeaturedFeed.cs').is_file():chars.update(Path('FeaturedFeed.cs').read_text(encoding='utf-8-sig'))
if Path('AuthorFeed.cs').is_file():chars.update(Path('AuthorFeed.cs').read_text(encoding='utf-8-sig'))
chars.update(''.join(p.read_text(encoding='utf-8-sig') for p in Path('trusted-hq').glob('*.py')))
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
