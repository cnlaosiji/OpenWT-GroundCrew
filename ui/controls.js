const $ = (s) => document.querySelector(s),
  dlg = $('dialog');
const paths = {
  patch:
    'M4 15 15 4q2-2 4 0l1 1q2 2 0 4L9 20q-2 2-4 0l-1-1q-2-2 0-4Z M6.8 12.2l5 5m.4-10.4 5 5 M10 12h.1M12 10h.1M12 14h.1M14 12h.1',
  box: 'M12 2 2.8 7v10L12 22l9.2-5V7L12 2Zm0 20V12L2.8 7M12 12l9.2-5M7.3 4.5l9.4 5.1v4.1',
  info: 'M22 12A10 10 0 1 1 2 12a10 10 0 1 1 20 0ZM12 11v6M12 7v.4',
  check: 'm5 12 5 5L20 6',
  folder: 'M3 17V5h7l2 2h8v4M2 19l3-8h17l-3 8Z',
  refresh: 'M20 10a8.3 8.3 0 1 0-.5 6M20 4v6h-6',
  full: 'M4 9V4h5M15 4h5v5M20 15v5h-5M9 20H4v-5',
  exit: 'M9 4v5H4m11-5v5h5m-5 11v-5h5M9 20v-5H4',
  play: 'M5 2v20l16-10Z',
  down: 'M12 3v12M6 10l6 6 6-6M3 16v4h18v-4',
  right: 'm9 5 7 7-7 7',
  close: 'm5 5 14 14M5 19 19 5',
  shield: 'M12 2 4 5v6q0 7 8 11 8-4 8-11V5Z M8 12l3 3 5-6',
  power: 'M12 3v9M7 6a9 9 0 1 0 10 0',
};
const ic = (n) =>
  '<svg aria-hidden="true" viewBox="0 0 24 24" stroke="currentColor" stroke-width="1.85" stroke-linejoin="round" stroke-linecap="round" fill="' +
  (n === 'play' ? 'currentColor' : 'none') +
  '"><path d="' +
  paths[n] +
  '"/></svg>';
const btn = (text, action, cls = 'btn', attr = '') =>
  '<button class="' + cls + '" data-action="' + action + '" ' + attr + '>' + text + '</button>';
const icon = (key, action, t) => btn(ic(key), action, '', 'title="' + t + '" aria-label="' + t + '"');
const row = (label, v) => '<div class="row"><span>' + label + '</span>' + v + '</div>';
const tag = (v, pending = false) => '<span class="tag ' + (pending ? 'pending' : '') + '">' + v + '</span>';
const head = (key, t) => '<div class="head">' + ic(key) + '<h3>' + t + '</h3></div>';
const escapeText = (s) =>
  String(s).replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
const template = {
  apiVersion: 1,
  id: 'my_mod',
  name: '我的模组',
  version: '1.0.0',
  author: '作者昵称',
  github: 'https://github.com/owner/my_mod',
};
function authorGuide() {
  pop(
    '模组作者小贴士',
    '<div class="guide"><p>在现有 <b>mod.json</b> 中增加 <b>author</b> 和 <b>github</b>。下方可粘贴自己的配置，仅在本地检查格式。</p><textarea spellcheck="false" aria-label="模组配置示例"></textarea><div class="checks" role="status"></div><p>每个公开仓库对应一个模组。发布正式 Release 时，标签用 <b>v1.0.0</b>，附件名用 <b>my_mod.zip</b>，分别对应 version 与 id。</p><p>ZIP 顶层放 mod.json 和模组文件，可选放一张 <b>preview.png</b> 作封面。没有 github 字段也能本地使用。</p></div>',
    btn('复制示例', 'copySample') + btn('检查格式', 'validate', 'red btn'),
  );
  $('dialog textarea').value = JSON.stringify(template, null, 2);
  $('dialog textarea').oninput = () => {
    $('.checks').textContent = '';
  };
}
function verifyAuthor(text) {
  let d;
  try {
    d = JSON.parse(text);
  } catch {
    return 'JSON 无法解析，请检查引号和逗号。';
  }
  const v2 = data.open && d?.apiVersion === 2;
  const idPattern = v2 ? /^[a-z][a-z0-9_.]{1,127}$/ : /^[a-z][a-z0-9_]{1,47}$/;
  if (!d || (!v2 && d.apiVersion !== 1) || !idPattern.test(typeof d.id === 'string' ? d.id : ''))
    return data.open ? '请核对 API 1 或 API 2 的模组 ID 格式。' : '需要 apiVersion 1 和合法的模组 id。';
  if (!data.open && ['m1agds', 'zbd100'].includes(d.id)) return '该 id 属于内置模组，不能绑定外部更新。';
  if (typeof d.version !== 'string' || !/^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/.test(d.version))
    return '更新版本请使用三段数字，例如 1.0.0。';
  if (d.author != null && (typeof d.author !== 'string' || !d.author.trim())) return 'author 应为作者昵称。';
  if (d.github == null || d.github === '') return '未设置仓库，仅使用本地模组。';
  if (
    typeof d.github !== 'string' ||
    !/^https:\/\/github\.com\/[A-Za-z0-9][A-Za-z0-9-]{0,38}\/[A-Za-z0-9_.-]{1,100}\/?$/.test(d.github) ||
    /\/(?:\.|\.\.|[^/]+\.git)\/?$/i.test(d.github)
  )
    return '请填 GitHub 仓库首页，不含 .git、分支或下载路径。';
  return '格式通过 · 标签 v' + d.version + ' · 附件 ' + d.id + '.zip（未联网）';
}
async function copySample() {
  const t = JSON.stringify(template, null, 2);
  try {
    await navigator.clipboard.writeText(t);
    $('.checks').textContent = '已复制示例。';
  } catch {
    $('dialog textarea').value = t;
    $('dialog textarea').select();
    $('.checks').textContent = '请按 Ctrl+C 复制已选示例。';
  }
}
