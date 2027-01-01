const fs = require('node:fs'),
  path = require('node:path');
const read = (p) => fs.readFileSync('ui/' + p, 'utf8');
const data = (file, mime) => 'data:' + mime + ';base64,' + fs.readFileSync(file).toString('base64');
// SPDX-License-Identifier: GPL-3.0-only
const handbook = JSON.parse(read('handbook.json').replace(/^\uFEFF/, ''));
if (
  typeof handbook.version !== 'string' ||
  !Array.isArray(handbook.chapters) ||
  !handbook.chapters.length ||
  handbook.chapters.some((c) => !c || ['id', 'title', 'html', 'markdown'].some((k) => typeof c[k] !== 'string'))
)
  throw Error('Invalid built-in handbook');
// Encode JSON as a JS string and escape HTML script boundaries and line separators.
const handbookLiteral = JSON.stringify(JSON.stringify(handbook)).replace(
  /[<>&\u2028\u2029]/g,
  (c) => '\\u' + c.charCodeAt(0).toString(16).padStart(4, '0'),
);
const destination = 'ui/generated.html';
const art = { groundcrew: data('ui/groundcrew.svg', 'image/svg+xml') };
let css = read('ui.css').replace(
  'data:font/woff2;base64,@fontNoto@',
  data('ui/fonts/NotoSansSC-UI.woff2', 'font/woff2'),
);
css = css.replace(/url\(@(\w+)@\)/g, (_, name) =>
  name === 'badge' ? 'none' : 'var(--game-' + name + ',none)',
);
css +=
  read('station.css') +
  read('hq.css') +
  read('feedback.css') +
  read('center.css') +
  read('authors.css') +
  read('featured.css') +
  read('open.css') +
  read('crew.css').replaceAll('@groundcrew@', art.groundcrew) +
  read('handbook.css');
css +=
  'header { background-position:center, center,50% 32% } .hero { background-position:center,center,23% 47% } .ow .hero { background-position:center,center,35% 47% }';
let js =
  'const handbookData=JSON.parse(' +
  handbookLiteral +
  ');\n' +
  'const art=' +
  JSON.stringify(art) +
  ';\n' +
  read('controls.js') +
  '\n' +
  read('open.js') +
  '\n' +
  read('crew.js') + '\n' + read('discovery.js') +
  '\n' +
  read('center.js') +
  '\n' +
  read('authors.js') +
  '\n' +
  read('featured.js') +
  '\n' +
  read('hq.js') +
  '\n' +
  read('station.js') +
  '\n' +
  read('handbook.js') +
  '\n' +
  read('feedback.js') +
  '\n' +
  read('reports.js') + '\n' + read('app.js');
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
fs.mkdirSync(path.dirname(destination), { recursive: true });
fs.writeFileSync(destination, html);
