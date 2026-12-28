function isVersionPatch(id) {
  return !!data.open.center.rows.find((r) => r.patch && r.id === id);
}
const patchRows = () =>
  data.open.center.rows
    .filter((r) => r.patch)
    .sort(
      (a, b) =>
        Number(b.state === '可更新') - Number(a.state === '可更新') ||
        Number(b.compatible) - Number(a.compatible),
    );
const patchNote = '社区维护，非上游官方升级。本体版本不变，不自动安装。';
function patchHint(h) {
  if (!h.bound) return '未绑定目录公钥，无法检查版本补丁';
  if (!h.checkedAt) return '未检查 · 可联网检查或选择已签名的离线目录';
  return '当前签名目录没有版本补丁';
}
function patchShelf() {
  const h = data.open.center,
    rows = patchRows(),
    best = rows[0],
    n = h.patchUpdates;
  const title = best ? best.name + (best.latest ? '　补丁 v' + best.latest : '') : '';
  const hint = !best
    ? patchHint(h)
    : !h.checkedAt
      ? '离线记录 · 请重新检查'
      : !best.compatible
        ? '构建不匹配'
        : best.state === '可安装'
          ? '未安装'
          : best.state;
  return btn(
    '<i>' +
      ic('patch') +
      '</i><div><strong>地勤站 · 游戏版本补丁</strong>' +
      (n ? '<em>' + n + ' 项可更新</em>' : '') +
      '<small>' +
      esc(title + (title ? '　·　' : '') + hint) +
      '</small></div><span>查看补丁 ' +
      ic('right') +
      '</span>',
    'patches',
    'patch-shelf' + (n ? ' incoming' : ''),
  );
}
function patchPageBody() {
  const h = data.open.center,
    rows = patchRows(),
    n = h.patchUpdates;
  const source = !h.checkedAt ? '未联网核对' : (h.offline ? '离线目录' : '社区目录') + '已验签　' + h.checkedAt;
  const cards = rows
    .map((r) => {
      const i = h.rows.indexOf(r),
        can = !locked(),
        b = (name, cmd, disabled = false, cls = 'btn') => action(name, cmd + ':' + i, disabled || !can, cls);
      const status = r.state === '可安装' ? '未安装' : r.state;
      const tag = (text, cls = '') => '<span class="patch-tag ' + cls + '">' + esc(text) + '</span>';
      return (
        '<article class="version-card"><div class="vp-title">' +
        ic('patch') +
        '<h3>' +
        esc(r.name) +
        '</h3>' +
        tag(status, r.state === '可更新' ? 'upgrade' : !r.compatible ? 'bad' : '') +
        '</div>' +
        '<div class="vp-tags">' +
        tag(r.compatible ? '构建兼容' : '构建不匹配', r.compatible ? 'good' : 'bad') +
        (r.installed ? tag(hubActive(r, h)) : '') +
        tag(r.kind === 'paired' ? '配套双包' : '原生包') +
        '</div>' +
        '<div class="vp-versions"><div><small>独立补丁版本</small><b>' +
        esc(
          (r.version ? 'v' + r.version : '未安装') +
            (r.latest && r.latest !== r.version ? ' → v' + r.latest : ''),
        ) +
        '</b></div>' +
        '<div><small>适用构建</small><b>' +
        esc(r.build) +
        '</b></div></div>' +
        '<h4>' +
        (h.checkedAt ? '修复说明' : '上次验签的修复说明') +
        '</h4><p>' +
        esc(r.notes || r.description || '此版本未附修复说明。') +
        '</p>' +
        (r.diagnostic ? '<p class="hub-diag">' + esc(r.diagnostic) + '</p>' : '') +
        '<small>' +
        esc(
          [
            r.author,
            r.id,
            r.latest ? hubBytes(r.bytes) : '',
            r.dependencies?.length ? '依赖 ' + r.dependencies.join('、') : '',
          ]
            .filter(Boolean)
            .join('　·　'),
        ) +
        '</small>' +
        '<div class="actions">' +
        (r.canInstall
          ? b(r.state === '可更新' ? '预览补丁更新' : '预览安装补丁', 'hubPatchInstall', false, 'btn red')
          : '') +
        (r.patchToggle
          ? b(r.enabled ? '停用补丁' : '启用补丁', 'hubPatchToggle', !r.enabled && !r.compatible)
          : '') +
        (r.canUndo ? b('回退补丁', 'hubUndo', !!r.rule.pin) : '') +
        (r.installed ? b('状态诊断', 'hubExplain') : '') +
        action('反馈问题', 'report-row:' + i) +
        (r.installed || r.rule.pin ? b(r.rule.pin ? '解除锁定' : '锁定版本', 'hubPin') : '') +
        (r.latest && (r.state === '可更新' || r.state === '已忽略')
          ? b(r.rule.skip === r.latest ? '取消忽略' : '忽略此版', 'hubIgnore')
          : '') +
        '</div></article>'
      );
    })
    .join('');
  return (
    '<section class="patch-view"><div class="vp-intro"><div><b>地勤站 · 游戏版本补丁</b>' +
    (n ? '<em>' + n + ' 项可更新</em>' : '') +
    '</div><p>' +
    patchNote +
    '</p><small>当前本体 OpenWT ' +
    esc(data.state.baseVersion) +
    '　·　' +
    esc(data.open.buildId) +
    '</small></div>' +
    '<div class="vp-source"><span>' +
    esc(source) +
    '</span>' +
    action('返回更新中心', 'center', false, 'link') +
    '</div>' +
    (!h.checkedAt && rows.length
      ? '<p class="vp-offline">已离线，仅识别上次验签的已安装补丁。请重新读取签名目录核对版本。</p>'
      : '') +
    (cards ||
      '<div class="hub-empty">' +
        ic('patch') +
        '<b>' +
        esc(patchHint(h)) +
        '</b><p>只有地勤站签名目录中明确标记的版本补丁会在这里显示。</p></div>') +
    '</section>'
  );
}

let hubFilter = '全部',
  hubQuery = '',
  hubFocus = '',
  hubSelected = new Set(),
  hubStamp = '';
function resetCenter() {
  hubFilter = '全部';
  hubQuery = hubFocus = hubStamp = '';
  hubSelected.clear();
}
const hubFault = (r) =>
  r.alert ||
  r.state === '需适配新版地勤站' ||
  r.conflicts?.length ||
  r.waiting?.length ||
  (r.enabled && r.active === false) ||
  r.state === '需诊断' ||
  r.state === '构建不匹配' ||
  r.state === '补齐配套';
const hubUpdates = (r) => ['可更新', '补齐配套'].includes(r.state);
const hubBytes = (n) => (n < 1048576 ? (n / 1024).toFixed(1) + ' KB' : (n / 1048576).toFixed(1) + ' MB');
function hubRows(filter = hubFilter) {
  const match = hubQuery.trim().toLowerCase();
  return data.open.center.rows
    .filter((r) => !r.patch)
    .filter(
      (r) =>
        (filter === '全部' ||
          (filter === '已安装' && r.installed) ||
          (filter === '可更新' && hubUpdates(r)) ||
          (filter === '需处理' && hubFault(r))) &&
        (!match || [r.name, r.id, r.category, r.author, r.description].join(' ').toLowerCase().includes(match)),
    );
}
function centerPage() {
  const h = data.open.center;
  const stamp = [
    data.state.root,
    h.checkedAt,
    h.offline,
    h.rows.map((r) => r.id + r.latest + r.state).join('|'),
  ].join('/');
  if (stamp !== hubStamp) {
    hubSelected.clear();
    hubStamp = stamp;
  }
  const source = h.checkedAt
    ? (h.offline ? '离线目录' : '社区目录') + '　·　v' + h.schema + '　·　签名已验证　' + h.checkedAt
    : h.bound
      ? '选择离线目录或检查社区更新。'
      : '未绑定目录公钥，当前只显示本地模组和配套诊断。';
  return (
    '<section class="market"><div class="hub-source">' +
    ic(h.checkedAt ? 'shield' : 'info') +
    '<span>' +
    esc(source) +
    '</span>' +
    action('刷新状态', 'hubStatus', locked(), 'link') +
    '</div>' +
    patchShelf() +
    '<div class="hub-bar"><div id="hub-tabs"></div><input type="search" id="hub-find" placeholder="搜索名称、作者或 ID" value="' +
    esc(hubQuery) +
    '" maxlength="100"></div>' +
    '<div id="hub-list"></div><div id="hub-batch"></div></section>'
  );
}
function hubActive(r, h) {
  if (!r.installed) return '未安装';
  if (r.enabled === false) return '已停用';
  if (r.enabled == null) return '状态未知';
  if (r.active == null) return '已启用 · 生效待核对';
  if (!r.active) return '已启用 · 未加载';
  if (r.id === 'wop.fc' && h.pair?.composition === 'pending') return '已加载 · 待合成';
  return '已启用 · 已加载';
}
function hubDetails(r, i, h) {
  const facts = [];
  if (r.description) facts.push('<p>' + esc(r.description) + '</p>');
  if (r.notes) facts.push('<b>更新说明</b><p>' + esc(r.notes) + '</p>');
  if (r.diagnostic) facts.push('<p class="hub-diag">' + esc(r.diagnostic) + '</p>');
  const lines = [
    ['模组 ID', r.id],
    ['下载大小', r.bytes ? hubBytes(r.bytes) : ''],
    ['作者', r.author],
    ['目标构建', r.build],
    ['依赖', r.dependencies?.join('、') || '无'],
    ['等待', r.waiting?.join('、')],
    ['冲突', r.conflicts?.join('、')],
    ['版本锁定', r.rule.pin],
    ['已忽略', r.rule.skip],
  ];
  if (r.kind === 'paired')
    lines.push(['核心适配器', h.pair?.paired ? '已配套' : r.installed ? '待核验' : '随模组安装']);
  const ctl = (text, command, disable = false) => action(text, command + ':' + i, locked() || disable);
  return (
    '<div class="hub-detail">' +
    facts.join('') +
    '<div class="hub-facts">' +
    lines
      .filter((x) => x[1])
      .map(([k, v]) => '<span>' + k + '</span><span>' + esc(v) + '</span>')
      .join('') +
    '</div><div class="actions">' +
    ctl('状态诊断', 'hubExplain') +
    action('反馈问题', 'report-row:' + i) +
    (r.installed || r.rule.pin ? ctl(r.rule.pin ? '解除锁定' : '锁定版本', 'hubPin') : '') +
    (r.latest && (r.latest !== r.version || r.rule.skip)
      ? ctl(r.latest === r.rule.skip ? '取消忽略' : '忽略此版', 'hubIgnore')
      : '') +
    (r.canUndo ? ctl(r.kind === 'paired' ? '配套回退' : '回退', 'hubUndo', !!r.rule.pin) : '') +
    (r.canInstall ? ctl('预览安装', 'hubSingle') : '') +
    '</div></div>'
  );
}
function drawHub() {
  const h = data.open.center,
    rows = hubRows();
  $('#hub-tabs').innerHTML = ['全部', '已安装', '可更新', '需处理']
    .map((t, i) => btn(t + ' ' + hubRows(t).length, 'hubTab:' + i, t === hubFilter ? 'selected' : ''))
    .join('');
  const focused = rows.some((r) => r.id === hubFocus) ? hubFocus : rows[0]?.id;
  $('#hub-list').innerHTML =
    (h.last ? '<div class="hub-last">' + esc(h.last) + '</div>' : '') +
    (rows
      .map((r) => {
        const i = h.rows.indexOf(r),
          open = focused === r.id && hubFocus !== '-';
        return (
          '<article class="hub-card ' +
          (open ? 'current' : '') +
          '"><div class="hub-line">' +
          '<input aria-label="选择 ' +
          esc(r.name) +
          '" type="checkbox" data-hub="' +
          i +
          '" ' +
          (hubSelected.has(r.id) ? 'checked ' : '') +
          off(!r.canInstall || locked()) +
          '>' +
          btn(
            '<i>' +
              ic(r.kind === 'paired' ? 'shield' : 'box') +
              '</i><div><strong>' +
              esc(r.name) +
              '</strong><small>' +
              esc(
                [r.kind === 'paired' ? '配套双包' : '原生模组', r.category, hubActive(r, h)]
                  .filter(Boolean)
                  .join('　·　'),
              ) +
              '</small></div>' +
              '<div><b class="' +
              (r.canInstall ? 'offer' : hubFault(r) ? 'warn' : '') +
              '">' +
              esc(r.state) +
              '</b><small>' +
              esc(
                (r.version ? 'v' + r.version : '') +
                  (r.latest && r.version !== r.latest ? (r.version ? ' → ' : '') + 'v' + r.latest : ''),
              ) +
              '</small></div>' +
              ic('right'),
            'hubFocus:' + i,
            'hub-row',
          ) +
          '</div>' +
          (open ? hubDetails(r, i, h) : '') +
          '</article>'
        );
      })
      .join('') ||
      '<div class="hub-empty">' +
        ic('box') +
        '<b>' +
        (h.rows.length ? '没有匹配的模组' : '暂无本地模组') +
        '</b><p>' +
        (h.rows.length ? '可调整分类或搜索条件。' : '社区目录需要签名。第三方模组仍可从模组管理页导入。') +
        '</p>' +
        action('模组管理', 'mods') +
        '</div>');
  hubTotal();
}
function hubTotal() {
  const selected = hubRows().filter((r) => hubSelected.has(r.id) && r.canInstall),
    eligible = hubRows().filter((r) => r.canInstall);
  $('#hub-batch').innerHTML =
    action('选择可更新项', 'hubAll', locked() || !eligible.some(hubUpdates), 'link') +
    '<span>已选 ' +
    selected.length +
    ' 项　' +
    hubBytes(selected.reduce((s, r) => s + r.bytes, 0)) +
    '</span>' +
    action('批量预览', 'hubGo', !selected.length || locked(), 'btn red');
}
function handleCenter(cmd, id) {
  if (!cmd.startsWith('hub')) return false;
  const h = data.open.center,
    r = h.rows[Number(id)];
  if (cmd === 'hubPatchInstall') {
    post(cmd, { value: r.id });
    return true;
  }
  if (cmd === 'hubTab') {
    hubFilter = ['全部', '已安装', '可更新', '需处理'][id];
    hubSelected.clear();
    hubFocus = '';
    drawHub();
    $('#hub-list').scrollTop = 0;
  } else if (cmd === 'hubFocus') {
    hubFocus = hubFocus === r.id || (!hubFocus && hubRows()[0] === r) ? '-' : r.id;
    drawHub();
  } else if (cmd === 'hubAll') {
    hubSelected = new Set(
      hubRows()
        .filter((x) => x.canInstall && hubUpdates(x))
        .map((x) => x.id),
    );
    drawHub();
  } else if (cmd === 'hubSingle' || cmd === 'hubGo')
    post('hubInstall', {
      value:
        cmd === 'hubSingle'
          ? r.id
          : hubRows()
              .filter((x) => x.canInstall && hubSelected.has(x.id))
              .map((x) => x.id)
              .join(','),
    });
  else post(cmd, { id: r?.id });
  return true;
}
document.addEventListener('input', (e) => {
  if (e.target.id !== 'hub-find') return;
  hubQuery = e.target.value;
  hubSelected.clear();
  hubFocus = '';
  drawHub();
});
document.addEventListener('change', (e) => {
  if (e.target.dataset.hub == null) return;
  const r = data.open.center.rows[Number(e.target.dataset.hub)];
  if (e.target.checked) hubSelected.add(r.id);
  else hubSelected.delete(r.id);
  hubTotal();
});
