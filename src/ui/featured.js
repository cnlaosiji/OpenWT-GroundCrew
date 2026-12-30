// SPDX-License-Identifier: GPL-3.0-only
paths.star = 'm12 2 3.14 6.4 7.06 1.02-5.1 4.98 1.2 7.03L12 18.1l-6.3 3.33 1.2-7.03-5.1-4.98L8.86 8.4z';
let featuredShelf, featuredQuery, featuredError;
function resetFeatured() {
  featuredShelf = null;
  featuredQuery = '';
  featuredError = '';
}
resetFeatured();
function featuredEntrance() {
  return btn(
    '<i>' + ic('star') + '</i><div><strong>社区精选</strong><small>浏览推荐模组</small></div>' + ic('right'),
    'featured',
    'au-featured',
  );
}
function featuredPage() {
  const s = featuredShelf;
  const warnings = s?.warnings || [];
  const warningRows = warnings.map((text) => '<p>' + authorText(text) + '</p>').join('');
  const warning =
    warnings.length === 1
      ? warningRows
      : warnings.length
        ? '<details><summary>' +
          warnings.length +
          ' 条来源异常，查看详情</summary>' +
          warningRows +
          '</details>'
        : '';
  const count = s?.mods.length || 0;
  return (
    '<section class="author-page au-featured-page"><div class="au-origin"><div><strong>精选模组 <span id="ft-count">' +
    count +
    '</span></strong>' +
    (s?.revision != null
      ? '<small>名单 #' + authorText(s.revision) + '　·　' + authorText(s.stamp) + '</small>'
      : '') +
    '</div>' +
    '<input type="search" id="ft-find" aria-label="搜索精选模组" placeholder="搜索名称、作者或标签" maxlength="100" value="' +
    esc(featuredQuery) +
    '"></div>' +
    (featuredError || warning
      ? '<div class="ft-alert" role="status">' +
        (featuredError ? '<p>' + authorText(featuredError) + '</p>' : '') +
        warning +
        '</div>'
      : '') +
    '<div id="au-list"></div><div class="au-footer">' +
    ic('info') +
    '<span>支持直接安装的模组会显示「安装」</span>' +
    (s?.repository
      ? '<bdi dir="ltr" title="' +
        authorText(s.repository) +
        '">' +
        authorText(s.repository.slice(19)) +
        '</bdi>'
      : '') +
    btn('模组创建贴士', 'author', 'tiplink hb-tip') +
    '</div></section>'
  );
}
function drawFeatured() {
  const list = $('#au-list');
  if (!list || page !== 'featured') return;
  const query = featuredQuery.trim().toLowerCase();
  const cards = featuredShelf?.mods || [];
  const filtered = cards.filter(
    (m) =>
      !query ||
      [m.name, m.author, m.id, ...m.tags, m.featuredSource.repository].some((value) =>
        value.toLowerCase().includes(query),
      ),
  );
  $('#ft-count').textContent = query ? filtered.length + ' / ' + cards.length : String(cards.length);
  const empty = cards.length
    ? '没有匹配的模组'
    : featuredError || featuredShelf?.warnings.length
      ? '未读取到可用模组'
      : featuredShelf
        ? '暂时没有精选模组'
        : '正在读取社区精选…';
  list.innerHTML = filtered.length
    ? filtered.map(authorCard).join('')
    : '<div class="au-empty">' +
      ic('star') +
      '<h3>' +
      empty +
      '</h3>' +
      (cards.length
        ? btn('清除搜索', 'featured-clear', 'link')
        : featuredShelf || featuredError
          ? btn('重新读取', 'featured-refresh', 'link')
          : '') +
      '</div>';
}
function receiveFeatured(d) {
  featuredShelf = d.shelf || null;
  featuredError = d.error || '';
  if (page === 'featured' && data.open) render();
}
function featuredClick(cmd, id) {
  if (!cmd.startsWith('featured-')) return false;
  if (page !== 'featured' || busy) return true;
  if (cmd === 'featured-clear') {
    featuredQuery = '';
    $('#ft-find').value = '';
    drawFeatured();
  } else if (cmd === 'featured-refresh') post(cmd);
  else if (
    ['featured-open', 'featured-profile', 'featured-download', 'featured-install'].includes(cmd) &&
    /^[a-f0-9]{32}$/.test(id)
  )
    post(cmd, { id });
  return true;
}
document.addEventListener('input', (e) => {
  if (e.target.id !== 'ft-find') return;
  featuredQuery = e.target.value;
  drawFeatured();
  $('#au-list').scrollTop = 0;
});
