const fs = require('node:fs'),
  path = require('node:path');
const read = (p) => fs.readFileSync('ui/' + p, 'utf8');
const data = (file, mime) => 'data:' + mime + ';base64,' + fs.readFileSync(file).toString('base64');
// Fixed allowlist of original vector resources. Never enumerate local game artwork.
const art = Object.fromEntries(
  ['groundcrew', 'hero', 'sky', 'sea', 'heli', 'tank', 'jet'].map((name) => [
    name,
    data('ui/' + name + '.svg', 'image/svg+xml'),
  ]),
);
let css = read('ui.css').replace(
  'data:font/woff2;base64,@fontNoto@',
  data('ui/fonts/NotoSansSC-UI.woff2', 'font/woff2'),
);
css = css.replace(/url\(@(\w+)@\)/g, (_, name) =>
  art[name] ? 'url("' + art[name] + '")' : 'linear-gradient(#253442,#121c28)',
);
css +=
  read('feedback.css') +
  read('center.css') +
  read('open.css') +
  read('crew.css').replaceAll('@groundcrew@', art.groundcrew);
let js =
  'const art=' +
  JSON.stringify(art) +
  ';\n' +
  read('controls.js') +
  '\n' +
  read('open.js') +
  '\n' +
  read('crew.js') +
  '\n' +
  read('center.js') +
  '\n' +
  read('feedback.js') +
  '\n' +
  read('app.js');
const html = read('ui.html')
  .replace('/*styles*/', () => css)
  .replace('/*script*/', () => js)
  .replace(' · 界面预览', '')
  .replace(
    '</body>',
    () =>
      '<template id="license">' +
      read('fonts/OFL.txt').replaceAll('&', '&amp;').replaceAll('<', '&lt;') +
      '</template></body>',
  );
if (/art-local|data:image\/(?:png|jpeg|avif|webp)|url\(@/i.test(html))
  throw Error('Unexpected image dependency');
fs.writeFileSync('ui/generated.html', html);
