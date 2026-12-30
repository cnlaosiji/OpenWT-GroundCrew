// SPDX-License-Identifier: GPL-3.0-only
paths.repo =
  'M5 4h13a1 1 0 0 1 1 1v15H6a3 3 0 0 1-3-3V6a2 2 0 0 1 2-2Zm-2 13a3 3 0 0 1 3-3h13M8 4v6l2-1.5 2 1.5V4';
paths.away = 'M13 4h7v7m0-7L10 14m-1-9H5v14h14v-4';
let authorShelf, authorInput, authorQuery, authorError;
function resetAuthors() {
  authorShelf = { repositories: [], mods: [] };
  authorInput = '';
  authorQuery = '';
  authorError = '';
}
resetAuthors();
// Keep catalog text isolated from labels, button actions and browser destinations.
const authorText = (value) => esc(String(value ?? '').replace(/\p{Bidi_Control}/gu, ''));
function authorPage() {
  const s = authorShelf;
  const options = s.repositories
    .map(
      (url, i) =>
        '<option value="' +
        i +
        '" ' +
        (s.selected === url ? 'selected' : '') +
        '>' +
        authorText(url.slice(19)) +
        '</option>',
    )
    .join('');
  return (
    '<section class="author-page"><div class="au-tools"><div class="au-row"><input id="au-url" type="url" aria-label="GitHub 仓库主页" maxlength="512" autocomplete="off" spellcheck="false" placeholder="https://github.com/作者/仓库" value="' +
    esc(authorInput) +
    '">' +
    action(ic('plus') + '订阅并读取', 'author-add', false, 'btn red') +
    '</div>' +
    (s.repositories.length
      ? '<div class="au-row"><label for="au-choose">订阅 (' +
        s.repositories.length +
        ')</label><select id="au-choose"><option disabled value="" ' +
        (!s.selected ? 'selected' : '') +
        '>选择已订阅的仓库</option>' +
        options +
        '</select>' +
        action(ic('refresh') + '刷新', 'author-refresh', !s.selected) +
        action('移除', 'author-remove', !s.selected) +
        '</div>'
      : '') +
    (authorError ? '<p class="au-warning" role="alert">' + authorText(authorError) + '</p>' : '') +
    '</div><div class="au-origin">' +
    (s.repository
      ? '<div><span class="au-mark">' +
        (s.offline ? '离线预览' : '作者自发布') +
        '</span><strong><bdi>' +
        authorText(s.repository.slice(8)) +
        '</bdi></strong><small>发行标签　<bdi>' +
        authorText(s.tag) +
        '</bdi>　·　' +
        s.mods.length +
        ' 个模组　·　' +
        esc(s.stamp) +
        '</small></div>' +
        '<input id="au-search" type="search" placeholder="搜索名称、作者或标签" aria-label="筛选作者模组" maxlength="100" value="' +
        esc(authorQuery) +
        '">'
      : '<span>' + ic('repo') + ' 个人仓库订阅</span>') +
    '</div><div id="au-list"></div><div class="au-footer">' +
    ic('info') +
    (s.offline ? '离线预览 · 未联网核对 · 非团队签名' : '作者目录 · 非团队签名') +
    '　·　支持直接安装的模组会显示「安装」</div></section>'
  );
}
function authorMirror({ link, provider }, prefix) {
  if (!/^[a-f0-9]{32}$/.test(link.key)) return '';
  return btn(
    '<span><strong>网盘</strong><bdi dir="ltr">' +
      authorText(link.host) +
      '</bdi></span><small><bdi>' +
      authorText(provider) +
      '</bdi></small>' +
      ic('away'),
    prefix + '-open:' + link.key,
    'au-download mirror',
    'title="在系统浏览器中打开 ' + authorText(link.host) + '"',
  );
}
function authorProfile(link, prefix) {
  if (!link || !/^[a-f0-9]{32}$/.test(link.key)) return '';
  const label = link.host === 'space.bilibili.com' ? 'B站主页' : '作者链接';
  return btn(
    label + ic('away'),
    prefix + '-profile:' + link.key,
    'au-profile',
    'title="' + authorText(link.host) + '"',
  );
}
function authorCard(m) {
  const build = data.open.buildId,
    match = build && build === m.buildId;
  const source = m.featuredSource,
    prefix = source ? 'featured' : 'author',
    offline = !source && authorShelf.offline;
  const canDownload = !offline && /^[a-f0-9]{32}$/.test(m.downloadKey);
  const direct = !offline && /^[a-f0-9]{32}$/.test(m.installKey);
  const row = direct && data.open.center?.rows?.find(r => r.id === m.id && r.installed);
  const trial = direct && m.version === '2.1.3';
  const installed = row && row.version === m.version && (data.open.center?.pair?.paired || trial);
  const needsPatch = trial && data.open.fixes?.installedVersion !== '0.1.8';
  const protectedAI = row && /^2\./.test(row.version) && !installed && !(trial && ['2.1.1','2.1.2'].includes(row.version));
  const label = protectedAI ? '保留当前版本' : installed ? (row.enabled === false ? '已停用' : '已安装') :
    !match ? '构建不匹配' : locked() ? '请先结束当前任务' : needsPatch ? '前往游戏版本补丁' :
    trial ? row ? '升级到测试版' : '安装测试版' : '安装';
  const install = direct ? action(label, needsPatch ? 'patches' : prefix + '-install:' + m.installKey,
    !!(protectedAI || installed || !match || locked()), 'btn red') : '';
  const download = btn(
    '<span><strong>' +
      (offline ? '已在本地' : direct ? '保存到文件夹' : '下载 Mod') +
      '</strong><bdi>' +
      hubBytes(m.bytes) +
      '</bdi></span>' +
      ic(offline ? 'check' : 'down'),
    canDownload ? prefix + '-download:' + m.downloadKey : prefix + '-disabled',
    'au-download au-package',
    off(!canDownload),
  );
  const mirrors = m.mirrors.map((x) => authorMirror(x, prefix)).join('');
  return (
    '<article class="au-card"><div class="au-title"><h3><bdi>' +
    authorText(m.name) +
    '</bdi></h3>' +
    (trial && m.name.includes(m.version) ? '' : '<span>v' + authorText(m.version) + '</span>') +
    '<span class="au-state ' +
    (match ? 'match' : '') +
    '">' +
    (!build ? '未识别构建' : match ? '构建匹配' : '构建不匹配') +
    '</span></div>' +
    '<div class="au-meta">作者　<bdi>' +
    authorText(m.author) +
    '</bdi>' +
    authorProfile(m.profile, prefix) +
    '<span>·</span><bdi>' +
    authorText(m.id) +
    '</bdi></div>' +
    (m.tags.length
      ? '<div class="au-tags">作者标签' +
        m.tags.map((t) => '<bdi>' + authorText(t) + '</bdi>').join('') +
        '</div>'
      : '') +
    (source
      ? '<p class="au-reason"><strong>推荐理由</strong><bdi>' + authorText(source.reason) + '</bdi></p>'
      : '') +
    '<p class="au-desc" dir="auto">' +
    authorText(trial ? '仅适用于普通陆历。请先安装综合补丁 0.1.8。可分别开启火控调优和陆历指挥与近战。' : direct ? '调整陆战 AI 的观察、遮挡判断和行进间射击。安装时自动校验并备份。' : m.description) +
    '</p>' +
    '<div class="au-meta">API ' +
    authorText(m.apiVersion) +
    '　·　适用构建　<bdi>' +
    authorText(m.buildId) +
    '</bdi></div>' +
    (source
      ? '<div class="au-meta">来源　<bdi>' +
        authorText(source.repository.slice(8)) +
        '</bdi><span>·</span><bdi>' +
        authorText(source.tag) +
        '</bdi></div>'
      : '') +
    '<div class="au-links">' +
    install +
    download +
    mirrors +
    '</div></article>'
  );
}
function drawAuthors() {
  const list = $('#au-list');
  if (!list) return;
  const q = authorQuery.trim().toLowerCase();
  const rows = authorShelf.mods.filter(
    (m) => !q || [m.id, m.name, m.author, m.description, ...m.tags].some((v) => v.toLowerCase().includes(q)),
  );
  list.innerHTML = rows.length
    ? rows.map(authorCard).join('')
    : authorShelf.mods.length
      ? '<div class="au-empty">没有匹配的模组</div>'
      : '<div class="au-empty">' +
        ic('repo') +
        '<h3>从作者仓库获取模组</h3><p>粘贴公开 GitHub 仓库主页，读取最新正式发行版中的全部模组。</p><p>本地目录需包含作者清单、release.json 和模组 ZIP。</p></div>';
}
function receiveAuthors(d) {
  if (d.linkDone) return;
  if (d.saved) {
    pop('Mod 已保存', '<div class="report" dir="ltr">' + authorText(d.saved) + '</div>');
    return;
  }
  if (d.featured) {
    receiveFeatured(d);
    return;
  }
  const before = authorShelf;
  if (d.shelf) authorShelf = d.shelf;
  authorError = d.error || '';
  if (!d.error) authorInput = '';
  if (before.repository !== authorShelf.repository || before.offline !== authorShelf.offline) authorQuery = '';
  if (data.open && page === 'authors') {
    render();
    if (d.notice) show(d.notice);
  }
}
function authorClick(cmd, id) {
  if (!cmd.startsWith('author-')) return false;
  if (page !== 'authors' || busy) return true;
  if (cmd === 'author-add') {
    const value = $('#au-url').value.trim();
    if (!value) {
      $('#au-url').focus();
      show('请粘贴 GitHub 仓库主页');
      return true;
    }
    post(cmd, { value });
  } else if (cmd === 'author-refresh' || cmd === 'author-local') post(cmd);
  else if (cmd === 'author-remove') post(cmd, { id: authorShelf.selected });
  else if (
    (cmd === 'author-open' ||
      cmd === 'author-profile' ||
      (['author-download', 'author-install'].includes(cmd) && !authorShelf.offline)) &&
    /^[a-f0-9]{32}$/.test(id)
  )
    post(cmd, { id });
  return true;
}
document.addEventListener('input', (e) => {
  if (e.target.id === 'au-url') authorInput = e.target.value;
  if (e.target.id === 'au-search') {
    authorQuery = e.target.value;
    drawAuthors();
  }
});
document.addEventListener('change', (e) => {
  if (e.target.id !== 'au-choose' || !e.target.value) return;
  const id = authorShelf.repositories[Number(e.target.value)];
  if (id) post('author-select', { id });
});
document.addEventListener('keydown', (e) => {
  if (e.target.id === 'au-url' && e.key === 'Enter' && !e.isComposing && !e.repeat) {
    e.preventDefault();
    authorClick('author-add');
  }
});
