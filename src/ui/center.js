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
const patchNote = '社区补丁 · 本体版本不变';
function patchHint(h) {
  if (!h.bound) return '未绑定目录公钥，无法检查版本补丁';
  if (!h.checkedAt) return h.status || '尚未检查补丁';
  return '暂无适用于当前构建的版本补丁';
}
function patchShelf() {
  const h = data.open.center,
    rows = patchRows(),
    best = rows[0],
    n = h.patchUpdates;
  if (data.open.fixes) return fixShelf(data.open.fixes, n);
  const title = best ? best.name + (best.latest ? '　补丁 v' + best.latest : '') : '';
  const hint = !best
    ? patchHint(h)
    : !h.checkedAt
      ? patchHint(h)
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
// UI only. Only the local receipt supplies the installed version.
function patchPresentation(f) {
  if (f.recovery) return { badge: '待恢复', tone: 'bad', summary: '上次操作未完成' };
  if (f.checking) return { badge: '检查中…', summary: '正在核对补丁状态' };
  const valid = (version) => typeof version === 'string' && /^\d{1,5}\.\d{1,5}\.\d{1,5}$/.test(version);
  const current = f.installed === true && valid(f.installedVersion);
  if (f.reason || (!current && f.installed !== false)) {
    return { badge: '待检查', summary: f.reason ? '无法确认本地版本' : '尚未读取本地状态' };
  }
  const next = f.verified === true && valid(f.candidateVersion) && !f.retry && !f.transferFailed &&
    (current ? f.upgrade === true : true);
  const count = next ? f.fixCount : f.installedCount;
  const available = next ? f.candidateVersion : !current && valid(f.builtinVersion) ? f.builtinVersion : '';
  const summary = !current ? (available ? '可安装 v' + available : '等待可用补丁')
    : current && f.suggested && !next ? '可更新至 v'+f.suggested
    : next ? '可更新至 v' + available
    : count > 0 ? '累计修复 ' + count + ' 项'
    : f.installedVersion === f.builtinVersion ? '累计修复 ' + fixItems.length + ' 项' : '查看补丁详情';
  return {
    badge: current ? (f.retry || f.transferFailed ? '本地 v' : '已安装 v') + f.installedVersion : '未安装',
    tone: current ? 'good' : '', current, next, available, summary, count
  };
}
function fixBadge(status) {
  return '<span class="patch-tag ' + (status.tone || '') + '">' + esc(status.badge) + '</span>';
}
function fixShelf(f,n) {
  const status = patchPresentation(f);
  return btn(
    '<i>' + ic('patch') + '</i><div><strong>综合补丁</strong>' + fixBadge(status) +
    '<small>' + esc(status.summary) + (n ? ' · 另有 ' + n + ' 项更新' : '') + '</small></div>' +
    '<span>查看补丁 ' + ic('right') + '</span>',
    'patches', 'patch-shelf fix-shelf' + (status.next || f.suggested || n ? ' incoming' : '')
  );
}
const fixItems = [
  [
    '银狮不够补满弹药时，仍可批量购买已研发配件',
    '开启自动补给后，只要银狮够买全部配件，本次就会优先购买配件、跳过补弹。自动补给设置不变。',
  ],
  [
    '普通陆战按房间最高 BR 筛选地图',
    '街机和历史模式的地图偏好分段显示可用范围，手选时排除禁用或超出范围的地图。历史模式还会调整随机选图权重。',
  ],
];
let expandedPatch = '',
  routePick = 'direct',
  patchFlow = null;
const fixKey = (f) => [data.state.root, data.open.buildId, f.installedVersion, f.candidateVersion].join('|');
const patchRoutes = () => data.crew?.patchRoutes || [];
const patchPrivacy = '仅本次下载使用。第三方可见你的 IP 和公开文件地址。';
paths.accel = 'M13 2 4 14h7l-1 8 10-13h-8z';
function signedDetails(f) {
  return patchPresentation(f).next ? f.candidateDetails : f.installedDetails;
}
function fixList(f) {
  const details = signedDetails(f);
  const all = details?.length ? details : fixItems;
  const expanded = expandedPatch === fixKey(f);
  const items = expanded ? all : all.slice(0, 2);
  const title = expanded
    ? '收起详情'
    : all.length > 2
      ? '… 展开全部 ' + all.length + ' 项'
      : '… 查看修复详情';
  return (
    '<div class="fix-log' +
    (expanded ? ' expanded' : '') +
    '"><ol>' +
    items
      .map(
        ([title, detail], i) =>
          '<li class="fix-note"><span>' +
          String(i + 1).padStart(2, '0') +
          '</span><div><b>' +
          esc(title) +
          '</b>' +
          (expanded && detail ? '<p>' + esc(detail) + '</p>' : '') +
          '</div></li>',
      )
      .join('') +
    '</ol>' +
    btn(title + ic('right'), 'fixDetails', 'fix-more', 'aria-expanded="' + expanded + '"') +
    '</div>'
  );
}
function fixCard(f) {
  const status = patchPresentation(f);
  const { current, next, available } = status;
  const main = f.recovery
    ? action('恢复中断', 'fixRecover', false, 'btn red')
    : (next ? action(current ? '预览升级' : '预览安装', 'fixInstall', locked(), 'btn red') : '') +
      (current ? action('预览回退', 'fixUndo', locked())
       : available && (!next || available !== f.builtinVersion)
         ? action(next ? '安装内置版 v' + esc(f.builtinVersion) : '安装内置补丁', 'fixBuiltin', locked(), next ? 'btn' : 'btn red')
         : '');
  const source = ({
    '已安装最新补丁': '已是最新版本',
    '该版本已安装': '版本一致',
    '已安装更高版本，不能覆盖为旧版。': '所选版本较旧，已保留当前补丁。'
  })[f.source] || f.source;
  const detail = f.reason || (f.cached ? '缓存 · ' + f.checkedAt + '　' : '') + (source || '');
  const route = f.verified && !f.offline ? f.route : 'GitHub 直连';
  const routeButton = f.transferFailed ? '换线重试' : '下载加速';
  const details = signedDetails(f);
  const shown = next ? available : current ? f.installedVersion : available;
  const list = !shown ? '' : details?.length || shown === f.builtinVersion
    ? fixList(f)
    : '<div class="fix-upgrade">' + esc(next ? f.notes : f.installedNotes) + '</div>';
  return (
    '<article class="version-card fixes"><div class="vp-title">' +
    ic('patch') + '<h3>综合补丁</h3>' + fixBadge(status) + '</div>' +
    '<div class="fix-summary">' + esc(status.summary) +
    (next && status.count > 0 ? ' · 累计修复 ' + esc(status.count) + ' 项' : '') + '</div>' +
    list +
    (!current && available && !next ? '<div class="fix-offline">可离线安装，也可拖入补丁包</div>' : '') +
    '<div class="patch-lane"><span>在线更新 · ' +
    esc(route || 'GitHub 直连') +
    '</span>' +
    action(ic('accel') + routeButton, 'fixRoute', locked() || f.recovery, 'btn patch-boost') +
    '</div>' +
    (f.baselineIssue
      ? '<div class="fix-baseline" role="alert">' + esc(detail) +
        '<details><summary>查看原始提示</summary>' + esc(f.baselineIssue) + '</details></div>'
      : detail ? '<div class="fix-result" role="status">' + esc(detail) + '</div>' : '') +
    '<div class="actions">' +
    (current && f.suggested && !next ? action('下载 v'+esc(f.suggested)+' 并校验','fixOnline',locked(),'btn red') : '') +
    main +
    (f.baselineIssue && detail.includes('使用差分 ZIP') ? action('前往差分更新', 'update', false) : '') +
    (f.needsLauncher ? action('地勤站更新', 'crew', false, 'btn patch-boost') : '') +
    (f.checkedAt && !f.recovery ? action('强制刷新', 'fixForce', locked(), 'link') : '') +
    action('刷新本地状态', 'fixStatus', false, f.baselineIssue ? 'btn red' : 'link') +
    '</div></article>'
  );
}
function showRoutePicker() {
  const routes = patchRoutes();
  const choices = [
    ['direct', 'GitHub 直连', '默认'],
    ...routes.map((r, i) => [String(i), r.host, r.custom ? '自定义' : '公共线路 ' + (i + 1)]),
  ];
  const chosen = choices.find((c) => c[0] === routePick) || choices[0];
  pop(
    '下载加速',
    '<div class="patch-choices">' +
      choices
        .map(([key, name, note]) =>
          btn(
            '<i></i><b>' + esc(name) + '</b><small>' + esc(note) + '</small>',
            'patchPick:' + key,
            'patch-option',
            'aria-pressed="' + (key === chosen[0]) + '"',
          ),
        )
        .join('') +
      '</div><div class="patch-options-foot">' +
      action('设置自定义站点', 'patchCustom', false, 'link') +
      '</div><p class="patch-privacy">' +
      esc(patchPrivacy) +
      '</p>',
    action('按此线路检查', 'patchStart', false, 'btn red') + action('取消', 'close'),
  );
}
function patchClick(k) {
  if (
    patchFlow &&
    (k === 'close' || k === 'patch-cancel' || k === 'patch-accelerate' || k === 'patch-direct')
  ) {
    const action = k === 'close' ? 'patch-cancel' : k;
    const id = patchFlow.id;
    if (action === 'patch-accelerate') {
      const value = dlg.querySelector('#patch-slow-site')?.value;
      if (!value) return true;
      bridge.postMessage({ action, id, value });
    } else bridge.postMessage({ action, id });
    const choices = dlg.querySelector('#patch-decision');
    if (choices) choices.replaceChildren();
    return true;
  }
  if (busy || !data.open?.fixes) return false;
  if (k === 'fixDetails') {
    const f = data.open.fixes;
    expandedPatch = expandedPatch === fixKey(f) ? '' : fixKey(f);
    const box = document.querySelector('.fix-log');
    if (box) {
      box.outerHTML = fixList(f);
      document.querySelector('.fix-more')?.focus({ preventScroll: true });
    }
    return true;
  }
  if (k === 'fixRoute') {
    routePick = 'direct';
    showRoutePicker();
    return true;
  }
  if (k.startsWith('patchPick:')) {
    routePick = k.split(':')[1];
    showRoutePicker();
    return true;
  }
  if (k === 'patchCustom') {
    crewOpen();
    const details = dlg.querySelector('.gc-proxy');
    details.open = true;
    details.scrollIntoView({ block: 'center' });
    details.querySelector('input').focus();
    return true;
  }
  if (k === 'patchStart' && dlg.open && dlg.querySelector('.patch-choices')) {
    const r = patchRoutes()[Number(routePick)];
    if (routePick !== 'direct' && !r) return true;
    dlg.close();
    post('fixOnline', routePick === 'direct' ? {} : { id: r.id });
    return true;
  }
  return false;
}
function endPatchFlow() {
  if (patchFlow) clearInterval(patchFlow.timer);
  patchFlow = null;
}
function patchTransfer(d) {
  if (d.type === 'busy' && /补丁|离线附件/.test(d.label) && data.open?.fixes && !data.open.fixes.recovery) {
    const pending = { checking: true };
    const card = document.querySelector('.version-card.fixes');
    if (card) card.outerHTML = fixCard(pending);
    document.querySelectorAll('.fix-shelf').forEach(el => { el.outerHTML = fixShelf(pending, 0); });
  }
  if (d.type === 'patch-transfer') {
    busy = true;
    if (patchFlow?.id !== d.id) {
      endPatchFlow();
      patchFlow = { id: d.id, start: Date.now() - 1000 * d.seconds };
      pop(
        '下载版本补丁',
        '<div class="patch-flow"><div class="between"><b id="patch-stage"></b><span id="patch-time"></span></div>' +
          '<div class="track"><div></div></div><div class="between"><span id="patch-line"></span><small id="patch-count"></small></div>' +
          '<p id="patch-back" hidden>加速失败，已切回 GitHub 直连。</p><div id="patch-decision"></div></div>',
        btn('取消', 'patch-cancel'),
      );
      const clock = () => {
        const el = dlg.querySelector('#patch-time');
        if (el && patchFlow)
          el.textContent = Math.max(0, Math.floor((Date.now() - patchFlow.start) / 1000)) + ' 秒';
      };
      clock();
      patchFlow.timer = setInterval(clock, 500);
    }
    dlg.querySelector('#patch-stage').textContent = d.stage;
    dlg.querySelector('#patch-line').textContent = d.route;
    dlg.querySelector('#patch-count').textContent = d.total
      ? hubBytes(d.received) + ' / ' + hubBytes(d.total)
      : '';
    dlg.querySelector('#patch-back').hidden = !d.fallback;
    dlg.querySelector('.patch-flow .track div').style.width =
      (d.total ? Math.min(100, (100 * d.received) / d.total) : 0) + '%';
    return true;
  }
  if (d.type === 'patch-choice' || d.type === 'patch-resume') {
    if (patchFlow?.id !== d.id) return true;
    const box = dlg.querySelector('#patch-decision');
    if (d.type === 'patch-resume') {
      box.replaceChildren();
      return true;
    }
    box.innerHTML =
      '<h4>' +
      (d.failed ? 'GitHub 直连失败' : 'GitHub 直连较慢') +
      '</h4>' +
      '<select aria-label="本次加速线路" id="patch-slow-site">' +
      d.routes
        .map(
          (r) =>
            '<option value="' + esc(r.id) + '">' + esc(r.host) + (r.custom ? ' · 自定义' : '') + '</option>',
        )
        .join('') +
      '</select>' +
      '<p class="patch-privacy">' +
      esc(patchPrivacy) +
      '</p>' +
      '<div class="patch-buttons">' +
      action('开启加速', 'patch-accelerate', !d.routes.length, 'btn red') +
      action(d.failed ? '重试直连' : '继续直连', 'patch-direct') +
      '</div>';
    return true;
  }
  if (['busy', 'question', 'state', 'error'].includes(d.type)) endPatchFlow();
  return false;
}
function patchPageBody() {
  const h = data.open.center,
    rows = patchRows(),
    n = h.patchUpdates;
  const source = !h.checkedAt
    ? patchHint(h)
    : h.status +
      '　' +
      h.checkedAt +
      (rows.length && !rows.some((r) => r.compatible) ? '　·　' + patchHint(h) : '');
  const cards = rows
    .map((r) => {
      const i = h.rows.indexOf(r),
        can = !locked(),
        b = (name, cmd, disabled = false, cls = 'btn') => action(name, cmd + ':' + i, disabled || !can, cls);
      const cumulative = r.id === data.open.station.cumulativeId && r.build === '2.63.0.32-9501ac2dfa2269b3';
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
        (h.checkedAt ? (cumulative ? '累积修复明细 · OpenWT 1.0.2' : '修复说明') : '上次验签的修复说明') +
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
    '<section class="patch-view">' +
    (data.open.fixes
      ? ''
      : '<div class="vp-intro"><div><b>地勤站 · 游戏版本补丁</b>' +
        (n ? '<em>' + n + ' 项可更新</em>' : '') +
        '</div><p>' +
        patchNote +
        '</p><small>当前本体 OpenWT ' +
        esc(data.state.baseVersion) +
        '　·　' +
        esc(data.open.buildId) +
        '</small></div>') +
    (data.open.fixes ? fixCard(data.open.fixes) : '') +
    (data.open.fixes && !cards
      ? ''
      : '<div class="vp-source"><span>' +
        esc(source) +
        '</span>' +
        action('返回下载中心', 'center', false, 'link') +
        '</div>' +
        (!h.checkedAt && rows.length
          ? '<p class="vp-offline">仅显示本地已装补丁，安装更新前需重新验签。</p>'
          : '') +
        (cards ||
          '<div class="hub-empty">' +
            ic('patch') +
            '<b>' +
            esc(
              h.checkState === 'idle' && h.bound
                ? '点击「检查更新」或选择离线目录'
                : h.checkedAt
                  ? patchHint(h)
                  : '暂无可显示的补丁',
            ) +
            '</b><p>这里仅显示地勤站签名的版本补丁。</p></div>')) +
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
      ? h.checkState === 'idle'
        ? '选择离线目录或检查社区更新。'
        : h.checkState === 'missing' ? '在线模组请前往社区精选' : h.status
      : '未绑定目录公钥，当前只显示本地模组和配套诊断。';
  return (
    '<section class="market"><div class="hub-source">' +
    ic(h.checkedAt ? 'shield' : 'info') +
    '<span>' +
    esc(source) +
    '</span>' +
    (h.checkState === 'missing' ? action('前往社区精选', 'featured', false, 'btn red') : '') +
    action('刷新状态', 'hubStatus', locked(), 'link') +
    '</div>' +
    '<div class="au-choices">' +
    patchShelf() +
    featuredEntrance() +
    localAi(h) + builtinAi(h) + resourceCard() +
    '</div>' +
    '<div class="hub-bar"><div id="hub-tabs"></div><input type="search" id="hub-find" placeholder="搜索名称、作者或 ID" value="' +
    esc(hubQuery) +
    '" maxlength="100"></div>' +
    '<div id="hub-list"></div><div id="hub-batch"></div></section>'
  );
}
function usingR5(){
  const h=data.open?.center;
  return h?.pair?.version==='2.3.0' || h?.rows?.some(r=>r.id==='wop.fc'&&r.installed&&r.version==='2.3.0') ||
         data.open?.library?.mods?.some(m=>m.id==='wop.fc'&&m.version==='2.3.0');
}
function localAi(h){
  if(data.open.buildId!=='2.63.0.32-9501ac2dfa2269b3')return '';
  const i=h.rows.findIndex(r=>r.id==='wop.fc'&&r.installed);
  const ready=h.pair?.version==='2.3.0' && h.pair?.paired && h.pair?.ok;
  return '<div class="builtin-fire local-r5">'+ic('box')+'<strong>陆战 AI 2.3.0 · R5</strong>'+
    (ready?('<span>'+(h.pair.enabled?'普通陆历':'模组已停用')+'</span>'+aiControlButtons(h.pair)+(i>=0&&h.rows[i].canUndo?action('撤回测试版','hubUndo:'+i,locked()||!!h.rows[i].rule.pin):'<span>请检查回退条件</span>')):
    h.rows[i]?.version==='2.3.0'?'<span>已安装 · 请刷新配套状态</span>':'<span>需综合补丁 0.1.8 · 可拖入完整 ZIP</span>'+action('选择测试包','hubR5',locked(),'btn red'))+'</div>';
}
function builtinAi(h) {
  if(h.pair?.version==='2.3.0'&&h.pair?.ok)return '';
  if(data.open.aiCleanup)return cleanupAiCard();
  if (data.open.buildId !== '2.63.0.32-9501ac2dfa2269b3') return '';
  const row = h.rows.find(r => r.id === 'wop.fc' && r.installed);
  const version = row?.version || h.pair?.version || '';
  const newer = /^2\./.test(version);
  const on = !newer && version === '1.3.1' && h.pair?.paired && h.pair.enabled;
  const failed = h.pair && !h.pair.ok;
  if (version === '2.1.3' && h.pair?.paired && h.pair.ok && !h.pair.canRollback)
    return '<div class="builtin-fire">' + ic('box') + '<strong>陆战 AI 2.1.3 · 测试版</strong><span>' +
      (h.pair.historyRollback && h.pair.launchAllowed ? '可启动 · 可配套回退' : h.pair.launchAllowed ? '可启动 · 暂不能回退' : '请点「环境检查」查看原因') + '</span></div>';
  if (newer) return '<div class="builtin-fire">' + ic('box') + '<strong>陆战 AI ' + esc(version) + (version === '2.1.3' ? ' · 测试版' : '') +
    '</strong><span>' + (failed ? '请检查状态' : row?.enabled ? '已启用' : row?.enabled === false ? '已停用' : '已保留') + '</span></div>';
  const status = failed ? '请检查状态' : on ? '已启用' : row ? '未启用' : '默认关闭';
  return '<div class="builtin-fire">' + ic('box') + '<strong>内置陆战 AI 1.3.1</strong><span>' +
    status + '</span>' + (action(on ? '停用' : '启用', 'hubBuiltinAi:' + (on ? 'off' : 'on'),
    locked() || failed || !h.bound || !h.pair, on ? 'btn' : 'btn red')) + '</div>';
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
  if (r.roster || r.addsRoster)
    lines.push(['首发配车', r.roster ? '已配套' : '随配套安装']);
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
    (r.id === 'wop.fc' && r.version!=='2.3.0' ? aiControlButtons(h.pair) : '') +
    ctl('状态诊断', 'hubExplain') +
    action('反馈问题', 'report-row:' + i) +
    (r.installed || r.rule.pin ? ctl(r.rule.pin ? '解除锁定' : '锁定版本', 'hubPin') : '') +
    (r.latest && (r.latest !== r.version || r.rule.skip)
      ? ctl(r.latest === r.rule.skip ? '取消忽略' : '忽略此版', 'hubIgnore')
      : '') +
    (r.canUndo && !(r.id==='wop.fc' && r.version==='2.3.0'&&h.pair?.ok) ? ctl(r.kind === 'paired' ? '配套回退' : '回退', 'hubUndo', !!r.rule.pin) : '') +
    (r.canInstall ? ctl(r.addsRoster && r.installed ? '预览升级' : '预览安装', 'hubSingle') : '') +
    '</div></div>'
  );
}
function aiControlButtons(pair) {
  if (pair?.controlsError) return '<span>' + esc(pair.controlsError) + '</span>';
  if (!pair?.controls) return '';
  return [['fireControl', '火控调优'], ['command', '陆历指挥与近战']].map(([name,label]) =>
    action(label + (pair.controls[name] ? ' · 已开启' : ' · 已关闭'), 'hubAi:' + name, locked())
  ).join('');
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
                  (r.latest && r.version !== r.latest ? (r.version ? (r.state==='可更新'?' → ':' · 目录 ') : '') + 'v' + r.latest : ''),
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
  if(cmd==='hubR5'){if(!locked())post('hubR5');return true;}
  if (cmd === 'hubBuiltinAi') {
    if (!locked() && ['on','off'].includes(id)) post(cmd, {on:id==='on'});
    return true;
  }
  if (cmd === 'hubAi') {
    const active = h.pair?.controls?.[id];
    if (!locked() && typeof active === 'boolean') post(cmd, {id, on:!active});
    return true;
  }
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
