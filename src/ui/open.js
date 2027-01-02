const opages = {
  home: ['home', '启动首页'],
  mods: ['box', '模组管理'],
  center: ['refresh', '下载中心'],
  authors: ['repo', '作者仓库'],
  featured: ['star', '社区精选'],
  patches: ['patch', '游戏版本补丁'],
  queue: ['down', '安装队列'],
  gameSettings: ['sliders', '游戏设置'],
  station: ['save', '本地存档'],
  update: ['patch', '差分更新'],
};
Object.assign(paths, {
  home: 'm2 11 10-9 10 9M5 9v12h5v-7h4v7h5V9',
  screen: 'M3 4h18v13H3zM12 17v4M8 21h8',
  sliders: 'M3 6h4m4 0h10M3 17h10m4 0h4M7 3h4v6H7zM13 14h4v6h-4z',
  plus: 'M4 12h16M12 4v16',
  up: 'M5 12l7-7 7 7M12 5v15',
  drop: 'M5 12l7 7 7-7M12 19V4',
});
const labels = {
  fullscreenwindowed: '无边框全屏',
  fullscreen: '独占全屏',
  windowed: '窗口化',
  auto: '自动',
  balanced: '平衡',
  quality: '质量',
  performance: '性能',
  Chinese: '简体中文',
  English: 'English',
  0: '不限',
  low: '低',
  medium: '中',
  high: '高',
  ultrahigh: '极高',
  yes: '开启',
  no: '关闭',
};
const fields = {
  mode: '显示模式',
  res: '分辨率',
  sync: '垂直同步',
  fps: '游戏帧率上限',
  menu: '机库帧率上限',
  aa: 'DLSS 模式',
  tex: '纹理质量',
  shadow: '阴影质量',
  water: '水面质量',
  login: '下次切换本地账号',
  debug: '下次开启诊断日志',
  min: '启动后最小化',
  lang: '游戏语言',
  sound: '游戏声音',
  jpg: 'JPEG 截图',
  hi: '高清截图',
};
let modTab = 'list',
  filter = '',
  category = '',
  query = '',
  preset = '',
  questionId = '',
  selectedMod = null;
function resetOpen() {
  gameSection = 'graphics';
  localStamp = '';
  draftOptions = null;
  modTab = 'list';
  filter = category = query = preset = '';
  resetCenter();
  resetAuthors();
  resetFeatured();
  selectedMod = null;
}
function askOpen(d) {
  busy = true;
  questionId = d.question;
  pop(
    d.title,
    reviewPanel(d),
    d.buttons
      .map((b, i) => btn(esc(b), 'answer:' + i, 'btn ' + (d.buttons.length === 1 ? 'red' : '')))
      .join('') + btn(d.review?'取消 · Esc':d.buttons.length?'取消':'关闭','answer:-1'),
  );
  if(d.title==='模组兼容提示')dlg.querySelector('[data-action="answer:-1"]')?.focus();
}
function replyOpen(n) {
  bridge.postMessage({ action: 'answer', id: questionId, value: String(n) });
  questionId = '';
  dlg.close();
}
const label = (x) => esc(labels[x] || x || '—');
const locked = () => data.state.running || data.state.recovery || data.waitingStart;
const action = (title, key, disable = false, cls = 'btn') => btn(title, key, cls, off(disable));
const nativeMods = () => data.open.library.mods || [];
const conflicts = () => data.open.library.conflicts || [];
const modState = (m) =>
  m.missing
    ? '缺失'
    : m.error || m.conflictWith?.length
      ? '冲突/异常'
      : m.waitingFor?.length
        ? '等待依赖'
        : m.active
          ? '启用'
          : '停用';
function select(id, values, value, fn = label, disabled = false) {
  return (
    '<select id="' +
    id +
    '" aria-label="' +
    esc(fields[id] || id) +
    '" ' +
    off(disabled) +
    '>' +
    values
      .map(
        (v) => '<option ' + (v === value ? 'selected' : '') + ' value="' + esc(v) + '">' + fn(v) + '</option>',
      )
      .join('') +
    '</select>'
  );
}
function opt(key) {
  const cfg = data.open.settings,
    v = cfg.values[key],
    list = cfg.choices[key];
  if (key === 'aa' && !cfg.editDlss)
    return '<small>' + (cfg.dlss ? '未确认兼容显卡 · 保留原值' : '未使用 DLSS') + '</small>';
  if (!list)
    return btn(
      '',
      'bool:' + key,
      'switch ' + (v === 'yes' ? 'enabled' : ''),
      'aria-checked="' + (v === 'yes') + '" role="switch" aria-label="' + fields[key] + '" ' + off(locked()),
    );
  return (
    '<select aria-label="' +
    fields[key] +
    '" data-pref="' +
    key +
    '" ' +
    off(locked()) +
    '>' +
    (!list.includes(v) ? '<option selected disabled>' + label(v) + ' · 当前</option>' : '') +
    list
      .map(
        (x) => '<option value="' + esc(x) + '" ' + (x === v ? 'selected' : '') + '>' + label(x) + '</option>',
      )
      .join('') +
    '</select>'
  );
}
function qualityBar() {
  const v = data.open.settings.values;
  const setting = [v.tex, v.shadow, v.water].join('/');
  const presets = [
    ['fast', '性能', 'low/low/low'],
    ['normal', '均衡', 'high/medium/high'],
    ['fine', '高画质', 'high/high/high'],
  ];
  return (
    '<div class="quality">' +
    presets
      .map(([k, title, t]) => action(title, 'quality:' + k, locked(), t === setting ? 'chosen' : ''))
      .join('') +
    '</div>'
  );
}
function openSettings(graphics) {
  const group = (iconName, title, keys, more = '') =>
    '<section class="ogroup">' +
    head(iconName, title) +
    keys.map((k) => row(fields[k], opt(k))).join('') +
    more +
    '</section>';
  return (
    '<div class="oprefs">' +
    (graphics
      ? group('screen', '显示与帧率', ['mode', 'res', 'sync', 'fps', 'menu']) +
        group(
          'sliders',
          '画面质量',
          ['aa', 'tex', 'shadow', 'water'],
          row('渲染接口', '<b>' + esc(data.open.settings.driver) + ' · 只读</b>'),
        )
      : group(
          'power',
          '账号与启动',
          ['login', 'debug', 'min'],
          '<p class="muted">切换账号和诊断日志仅在下次成功启动时使用。</p>',
        ) + group('settings', '语言、声音与截图', ['lang', 'sound', 'jpg', 'hi'])) +
    '</div><div class="ofoot">' +
    ic('check') +
    ' 自动保存，下次启动生效' +
    '</div>'
  );
}
function launchStatus(l) {
  const seconds = ['running', 'closing', 'finishing', 'failed'].includes(l.phase)
    ? ''
    : ' · ' + l.seconds + ' 秒';
  return (
    '<span class="launch-title">' +
    esc(l.label) +
    '<span class="launch-time">' +
    seconds +
    '</span></span>' +
    (l.hint ? '<span class="launch-hint">' + esc(l.hint) + '</span>' : '')
  );
}
function receiveLaunch(next) {
  if (!data.open || !data.launch || next.session !== data.launch.session) return;
  const previous = data.launch;
  data.launch = next;
  data.state.running = next.active;
  data.waitingStart = !next.active;
  clearModDrop();
  const button = $('.startzone .launch');
  if (button) {
    button.classList.toggle('is-active', next.active);
    if (previous.phase !== next.phase || previous.label !== next.label || previous.hint !== next.hint)
      button.innerHTML = launchStatus(next);
    else if (!next.active && next.phase !== 'closing' && next.phase !== 'finishing' && next.phase !== 'failed')
      button.querySelector('.launch-time').textContent = ' · ' + next.seconds + ' 秒';
  }
  const hero = $('.hero .artlabel span'),
    foot = $('#open-phase');
  if (hero) hero.textContent = next.label;
  if (foot) foot.textContent = next.label;
  $('footer .led')?.classList.toggle('launching', !next.active);
}
function drawOpen() {
  if(!canShowDrop()||dropZone?.dataset.page!==page)clearModDrop();
  if (!opages[page]) page = 'home';
  const o = data.open,
    s = data.state,
    l = o.library,
    q = o.queue,
    mods = nativeMods(),
    v = o.settings.values,
    busyNow = locked();
  const fixPending = !!o.fixes?.recovery;
  const session = data.launch,
    occupied = s.running || !!session;
  const status = session?.label || (s.running ? (data.externalClient ? '游戏运行中' : 'OpenWT 忙碌') : '');
  const heroLabel = status || (fixPending ? '补丁待恢复' : s.recovery ? '等待恢复' : '离线机库');
  $('.shell').classList.add('ow');
  $('#tools').innerHTML = crewTools('owPrefs');
  $('nav').innerHTML = Object.entries(opages)
    .filter(([k]) => !['patches', 'authors', 'featured'].includes(k))
    .map(([k, [p, t]]) =>
      btn(
        ic(p) +
          t +
          (['mods', 'center'].includes(k) && o.center.patchUpdates
            ? '<sup title="游戏版本补丁更新">' + o.center.patchUpdates + '</sup>'
            : '') +
          (k === 'queue' && q.length ? '<sup>' + q.length + '</sup>' : ''),
        k,
        page === k || (['patches', 'authors', 'featured'].includes(page) && k === 'center') ? 'active' : '',
      ),
    )
    .join('');
  const [pic, title] = opages[page];
  const actions = {
    home:
      action(ic('box') + '高清资源包', 'hq') +
      action(ic('refresh') + '重新扫描', 'rescan', occupied) +
      action(ic('down') + '安装队列 (' + q.length + ')', 'queue'),
    mods:
      action(ic('refresh') + '刷新', 'rescan', occupied) + action('三图 AI','hubR5',busyNow) + action('整理载具 ZIP','owVehicle',busyNow) + action(ic('plus') + '添加模组', 'owAdd', busyNow),
    featured:
      action('返回下载中心', 'center') +
      action(ic('repo') + '作者仓库', 'authors') +
      action(ic('refresh') + '刷新', 'featured-refresh', false, 'btn red'),
    authors: action('返回下载中心', 'center') + action(ic('folder') + '导入本地目录', 'author-local'),
    center:
      action(ic('repo') + '作者仓库', 'authors') +
      action(ic('folder') + '离线目录', 'hubOffline', busyNow || !o.center.bound) +
      action(ic('refresh') + '检查更新', 'hubOnline', busyNow || !o.center.bound, 'btn red'),
    queue:
      action('整理载具 ZIP','owVehicle',busyNow) + action(ic('folder') + '添加目录', 'owDir', busyNow) + action(ic('plus') + '添加文件', 'owAdd', busyNow),
    station: localButton('刷新存档', 'refresh'),
    gameSettings:
      gameSection === 'hq'
        ? hqTools(o.hq)
        : gameSection === 'play' && o.decals
          ? action('贴花管理器', 'owDecals', busyNow)
          : '',
    update: action('导出基线', 'owExport', busyNow) + action(ic('patch') + (o.builtInNames ? '选择升级包或修复' : '选择升级包'), 'owDelta', busyNow),
  };
  $('#toolbar').innerHTML =
    '<div class="appname">' +
    ic(pic) +
    '<h2>' +
    title +
    '</h2></div><div class="actions">' +
    (page === 'patches'
      ? o.fixes
        ? action('返回下载中心', 'center') +
          action(ic('folder') + '离线附件', 'fixOffline', busyNow) +
          action(ic('refresh') + '检查更新', 'fixOnline', busyNow)
        : actions.center
      : actions[page]) +
    '</div>';
  const summary = mods.filter((m) => m.enabled).length + ' / ' + mods.length;
  const hero =
    '<div class="hero"><div class="artlabel"><span>' +
    heroLabel +
    '</span></div><h1>OpenWT <b>' +
    esc(s.baseVersion) +
    '</b></h1><p>客户端 ' +
    esc(s.engine) +
    '　·　' +
    (v.login === 'yes' ? '切换账号' : '本地账号') +
    '　·　' +
    (v.debug === 'yes' ? '诊断启动' : '常规启动') +
    '</p></div>';
  const shortcuts = [
    [
      'heli',
      '模组管理',
      (o.notice ? '模组检查提示 · 点击查看详情' : '') ||
        '已选 ' + summary + ' 个模组包　·　' + (l.cacheState === 'ready' ? '合成缓存已就绪' : '查看模组与预设'),
      'mods',
    ],
    [
      'tank',
      '画面与帧率',
      label(v.mode) + '　·　' + label(v.res) + (o.settings.dlss ? '　·　DLSS ' + label(v.aa) : ''),
      'graphics',
    ],
    [
      'jet',
      '账号与启动',
      label(v.lang) +
        '　·　声音' +
        label(v.sound) +
        '　·　' +
        (v.min === 'yes' ? '启动后最小化' : '保留启动窗口'),
      'play',
    ],
  ];
  const center = $('#content');
  center.innerHTML =
    page === 'home'
      ? hero +
        '<div class="notes">' +
        shortcuts
          .map(([a, t, x, k]) =>
            btn(picture(a, '') + '<div><h3>' + t + '</h3><p>' + esc(x) + '</p></div>' + ic('right'), k, 'note'),
          )
          .join('') +
        '</div>'
      : page === 'mods'
        ? openMods()
        : page === 'station'
          ? localPage()
          : page === 'queue'
            ? queuePage()
            : page === 'patches'
              ? patchPageBody()
              : page === 'featured'
                ? featuredPage()
                : page === 'authors'
                  ? authorPage()
                  : page === 'center'
                    ? centerPage()
                    : page === 'update'
                      ? updatePage()
                      : settingsSurface(o.hq);
  if (page === 'station') drawVehicles();
  if (page === 'center') drawHub();
  if (page === 'authors') drawAuthors();
  if (page === 'featured') drawFeatured();
  if (page === 'mods' && modTab === 'list') drawRows();
  $('aside').innerHTML =
    '<article class="panel">' +
    head('info', '游戏信息') +
    '<div class="list">' +
    row('OpenWT 版本', '<b>' + esc(s.baseVersion) + '</b>') +
    row('客户端版本', '<span>' + esc(s.engine) + '</span>') +
    row(
      '游戏目录',
      btn(
        '<bdi>' + esc(s.root) + '</bdi>' + ic('folder'),
        'folder',
        'path',
        'title="' + esc(s.root) + '" ' + off(occupied),
      ),
    ) +
    row('识别状态', tag(ic('check') + '已识别')) +
    '</div></article>' +
    '<article class="panel patch">' +
    head('sliders', '快捷设置') +
    '<div class="list quick">' +
    row('分辨率', opt('res')) +
    row('显示模式', opt('mode')) +
    qualityBar() +
    '<div class="between">' +
    row('垂直同步', opt('sync')) +
    row('声音', opt('sound')) +
    '</div>' +
    quickOffline() +
    '</div>' +
    action(
      ic(s.recovery ? 'refresh' : 'shield') + (s.recovery ? '恢复中断事务' : '环境检查'),
      s.recovery ? 'owRecover' : 'owCheck',
      occupied,
      'btn apply',
    ) +
    '</article>' +
    '<div class="panel startzone">' +
    (session
      ? action(
          launchStatus(session),
          'start',
          true,
          'launch session-state' + (session.active ? ' is-active' : ''),
        )
      : fixPending
        ? action(ic('refresh') + '补丁待恢复', 'patches', false, 'red launch')
        : action(ic('play') + (status || '启动游戏'), 'start', busyNow, 'red launch')) +
    '</div>';
  $('footer').innerHTML =
    '<i class="led' +
    (session && !session.active ? ' launching' : '') +
    '"></i><span id="open-phase" role="status">' +
    esc(
      status ||
        (fixPending
          ? '补丁待恢复'
          : s.recovery
            ? '需要恢复'
            : o.settings.changed
              ? '设置已保存 · 下次启动生效'
              : '已就绪'),
    ) +
    '</span>' +
    '<span id="draft-mark" hidden>　·　存档设置未保存</span><span class="divide"></span><span class="footnote">' +
    esc(o.lastCheck || (page === 'home' ? '可拖入模组、补丁或升级包' : 'OpenWT · ' + s.engine)) +
    '</span><span class="last"></span>' +
    btn('切换游戏目录', 'folder', '', off(occupied)) +
    '<span class="divide"></span>地勤站 v' +
    esc(data.crew.current);
  draftMark();
}
function updatePage() {
  const o = data.open;
  return (
    '<div class="owpad"><div class="ogroup">' +
    head('patch', 'OpenWT 本体差分更新') +
    row('反馈问题', action('本体升级问题', 'report-patch')) +
    row('当前版本', '<b>OpenWT ' + esc(data.state.baseVersion) + '</b>') +
    row('构建编号', '<span>' + esc(o.buildId) + '</span>') +
    row('模组目录', '<span>Mod</span>') +
    row('存档目录', '<span>' + esc(o.profile) + '&#92;Save</span>') +
    '</div><section class="otip"><h3>OpenWT 独立升级包</h3><p>选择原始 ZIP 即可查看更新日志、构建号和本地冲突。支持已核验的 1.0.2 独立包，安装前先备份，安装后可整体恢复。</p>' +
    (o.builtInNames
      ? '<p>已是 1.0.2？选择原始 1.0.1 → 1.0.2 ZIP 检查本体。仅在符合条件时显示单文件修复，确认后才写入。保留原升级的撤销记录。</p>'
      : '<p>升级到 1.0.2 后使用内置名称修复。若使用 wop.fc 1.2.0，请先确认新版兼容性。</p>') +
    (o.standaloneRollback && !o.standalonePending
      ? action('撤销独立升级', 'owRestoreStandalone', locked())
      : '') +
    '</section><section class="otip"><h3>原生差分与索引</h3><p>支持 .openwt、.wop 和各自的索引文件。原生差分仍按原工具核对基线，按发行说明处理本地修改。</p></section>' +
    (o.lastUpdate ? '<p class="report">' + esc(o.lastUpdate) + '</p>' : '') +
    '</div>'
  );
}
function queuePage() {
  const q = data.open.queue,
    blocked = locked(),
    ready = q.filter((x) => x.target && !x.error);
  const item = (m, i) =>
    '<div class="oline"><div style="min-width:0;overflow-wrap:anywhere"><b>' +
    esc(m.name || m.id || '无法识别') +
    '</b><small>' +
    esc(
      [
        m.protocol||'',
        m.liveKind?'':modGroups(m).join(' / '),
        m.installedVersion ? 'v' + m.installedVersion + ' →' : '',
        m.incomingVersion ? 'v' + m.incomingVersion : '',
        m.sightScope ? (m.liveCount>1?'':m.liveFile+' · 1 个瞄具') : m.liveKind ? (m.liveKind==='载具'?'临时副本':'WT Live')+' · '+m.liveFile+' · '+m.liveCount+' 个文件' : m.source,
        m.sightScope ? "范围："+m.sightScope : m.livePath,
      ]
        .filter(Boolean)
        .join('　'),
    ) +
    '</small><small class="warm">' +
    esc([m.error, ...(m.sightWarnings || []), ...(m.warnings || [])].filter(Boolean).join(' · ')) +
    '</small></div><div class="actions">' +
    action(
      m.liveKind ? '安装并启用' : { upgrade: '升级', reinstall: '重装' }[m.mode] || '安装',
      'install:' + i,
      blocked || !!m.error || !m.target,
    ) +
    btn('移除', 'remove:' + i) +
    '</div></div>';
  return (
    '<div class="owpad"><div class="dropZone">' +
    ic('down') +
    '<b>可一次拖入多个模组和瞄具</b><small>传统瞄具：BLK 或 ZIP，可多选（不含新版预设）<br>WT Live / WTX 纯资源：涂装、任务、音效<br>原生模组：ZIP、7z、RAR 或目录</small></div>' +
    q.map(item).join('') +
    '</div><div class="controls"><small>可安装 ' +
    ready.length +
    ' / ' +
    q.length +
    '</small>' +
    action(ready.some(x=>x.liveKind)?'全部安装并启用':'全部安装 / 升级', 'install:all', blocked || !ready.length || ready.length!==q.length, 'btn red') +
    '</div>'
  );
}
const groups = [
  '全部',
  '载具',
  '修复补丁',
  '地图',
  '任务',
  '玩法',
  '武器',
  '规则',
  '界面',
  '声音',
  '瞄具',
  '涂装',
  '原生扩展',
  '其他',
];
function modGroups(m) {
  const resource=/^live_(skin|sight|mission|sound)_[a-f0-9]{20}$/.exec(m.id);
  if(resource)return [{skin:'涂装',sight:'瞄具',mission:'任务',sound:'声音'}[resource[1]]];
  if (m.tags?.length) return m.tags;
  return [m.category === '补丁' ? '修复补丁' : m.category || '其他'];
}
function inGroup(m) {
  return !category || modGroups(m).includes(category);
}
function categories(items) {
  const count = groups.map((g, i) =>
    i === 0 ? items.length : items.filter((m) => modGroups(m).includes(g)).length,
  );
  if (!groups.includes(category)) category = '';
  return (
    '<div class="categories" aria-label="模组分类">' +
    groups
      .map((g, i) => {
        if (i > 4 && !count[i] && category !== g) return '';
        const active = i === 0 ? !category : g === category;
        return btn(
          g + ' <span>' + count[i] + '</span>',
          'group:' + i,
          active ? 'current' : '',
          'aria-pressed="' + active + '"',
        );
      })
      .join('') +
    '</div>'
  );
}
function matches(m) {
  return (
    !isVersionPatch(m.id) &&
    inGroup(m) &&
    (!filter || (filter === '内置' ? m.builtin : filter === modState(m))) &&
    [m.name, m.source, m.id, m.description, m.author, ...modGroups(m)]
      .join(' ')
      .toLowerCase()
      .includes(query.trim().toLowerCase())
  );
}
function bulk(on) {
  const id = nativeMods()
    .map((m, i) => (matches(m) ? i : -1))
    .filter((x) => x >= 0)
    .join(',');
  post('owAll', { id, on });
}
function cleanupAiCard(){
  return '<div class="cleanup-ai"><div><b>陆战 AI 卸载未完成</b><small>AI 模组包已被移除，地勤站还留有配套文件。</small></div>'+
    action('完成卸载','owCleanupAi',locked(),'btn red')+'</div>';
}
function openMods() {
  const l = data.open.library,
    block = locked() || nativeMods().some((x) => x.readOnly);
  let top =
    '<div class="tabs">' +
    [
      ['list', '本地模组'],
      ['presets', '模组预设'],
      ['conflict', '冲突裁决 (' + conflicts().length + ')'],
    ]
      .map(([key, t]) => btn(t, 'mt:' + key, modTab === key ? 'active' : ''))
      .join('') +
    '</div>';
  let panel = '';
  if (modTab === 'list') {
    panel =
      '<div class="filterBar"><input id="modQuery" type="search" placeholder="搜索名称、ID、作者或描述" value="' +
      esc(query) +
      '">' +
      select(
        'filter',
        ['', '启用', '停用', '等待依赖', '冲突/异常', '缺失', '内置'],
        filter,
        (t) => t || '全部状态',
      ) +
      '</div>' +
      categories(nativeMods().filter((m) => !isVersionPatch(m.id))) +
      '<div id="localRows"></div>' +
      '<div class="controls compact">' +
      action('全部启用', 'onAll', block) +
      action('停用可选模组', 'offAll', block) +
      action('检查第三方更新', 'owGit', block) +
      action('预热合成缓存', 'owWarm', block) +
      '</div>';
  } else if (modTab === 'presets') {
    const ps = l.presets || [];
    panel =
      '<div class="owpad">' +
      ps
        .map(
          (p, i) =>
            '<div class="oline"><div><b>' +
            esc(p.label || p.name) +
            '</b><small>' +
            esc(p.summary) +
            '</small></div><div class="actions">' +
            action('应用', 'preset:' + i, block) +
            (p.builtin ? '' : action('删除', 'delete:' + i, block)) +
            '</div></div>',
        )
        .join('') +
      '<div class="filterBar"><input id="presetName" maxlength="80" placeholder="输入名称，保存当前模组组合">' +
      action('保存预设', 'savePreset', block) +
      '</div></div>';
  } else {
    panel =
      '<div class="owpad">' +
      (conflicts()
        .map(
          (c, i) =>
            '<section class="ogroup">' +
            head('box', esc(c.target + ' · ' + c.field)) +
            '<div class="candidates">' +
            c.candidates
              .map((x, j) =>
                action(
                  esc(x.modId + ' · ' + (x.summary || x.name || '')),
                  'winner:' + i + ':' + j,
                  block,
                  'btn ' + (x.modId === c.winner ? 'chosen' : ''),
                ),
              )
              .join('') +
            (c.winner ? action('撤销裁决', 'winner:' + i + ':clear', block) : tag('待选择', true)) +
            '</div></section>',
        )
        .join('') || '<p class="muted">当前没有需要裁决的模组冲突。</p>') +
      '</div>';
  }
  return (
    (data.open.aiCleanup ? cleanupAiCard() : patchShelf()) +
    top +
    panel +
    '<div class="ofoot"><span>' +
    esc(data.open.notice || data.hints.mods || l.summary || '请在退出游戏后刷新模组。') +
    '</span>' +
    btn('模组创建贴士', 'owAuthor', 'tiplink') +
    '</div>'
  );
}
// One list per live snapshot. Preserve decoded covers only while the row inputs match.
const modLists = new WeakMap();
function drawRows() {
  const rows = $('#localRows');
  if (!rows) return;
  const stamp=JSON.stringify([category,query,filter,selectedMod,locked()]);
  const previous=modLists.get(data);
  if(previous?.stamp===stamp && previous.rows!==rows){
    rows.replaceWith(previous.rows);
    for(const k of ['onAll','offAll']){
      const b=$('[data-action="'+k+'"]'); b.textContent=previous[k].text; b.disabled=previous[k].disabled;
    }
    return;
  }
  const mods = nativeMods(),
    out = [];
  mods.forEach((m, i) => {
    if (!matches(m)) return;
    const denied = locked() || m.builtin || m.readOnly || m.firstTestLocked;
    const release = data.updates['mod:' + m.id];
    const extra =
      selectedMod === i
        ? '<div class="extra"><p>' +
          esc(m.description || m.name) +
          '</p>' +
          [
            ['作者', m.author],
            ['ID', m.id],
            ['来源', m.source],
            ['依赖', m.dependencies],
            ['受影响', m.affected],
            ['等待依赖', m.waitingFor],
            ['冲突', m.conflictWith],
            ['覆盖', m.overrideBadges],
            ['更新', data.hints['mod:' + m.id]],
            ['错误', m.error],
          ]
            .filter((a) => a[1]?.length)
            .map((a) => row(a[0], '<span>' + esc(Array.isArray(a[1]) ? a[1].join('、') : a[1]) + '</span>'))
            .join('') +
          '<div class="actions">' +
          (m.priority
            ? action('↑ 提升', 'up:' + i, denied || m.priority <= 1) +
              action('↓ 降低', 'down:' + i, denied || m.priority >= mods.filter((x) => x.priority > 0).length)
            : '') +
          action('反馈问题', 'report-local:' + i) +
          (release ? action('更新至 ' + esc(release.tag), 'github:' + i, denied) : '') +
          (m.builtin
            ? ''
            : m.id === 'wop.fc' || m.source === 'wop.fc.zip'
              ? action('配套管理', 'center')
              : action(
                  '卸载',
                  'uninstall:' + i,
                  locked() || !!data.open.center.rows.find((r) => r.id === m.id)?.rule.pin,
                )) +
          '</div></div>'
        : '';
    out.push(
      '<article class="omod"><div class="oline">' +
        btn(
          (m.cover ? '<img loading="lazy" decoding="async" data-cover="'+i+'" alt="">' : ic('box')) +
            '<div><b>' +
            esc(m.name || m.id || m.source) +
            '</b><small>' +
            esc(
              [
                modGroups(m).join(' / '),
                m.version ? 'v' + m.version : '',
                m.priority ? '优先级 ' + m.priority : '',
                m.vehicleCount ? m.vehicleCount + ' 个载具' : '',
                m.sightScope ? '范围：'+m.sightScope : '',
                m.enabled && !m.active && m.waitingFor?.length ? '缺少 '+m.waitingFor[0] : '',
                release ? '可更新' : '',
              ]
                .filter(Boolean)
                .join(' · '),
            ) +
            '</small></div>',
          'detail:' + i,
          'modname',
        ) +
        tag(modState(m), !!m.error || m.missing) +
        (m.builtin
          ? '内置'
          : btn(
              '',
              'switch:' + i,
              'switch ' + (m.enabled ? 'enabled' : ''),
              'role="switch" aria-label="' +
                esc(m.name) +
                '" aria-checked="' +
                !!m.enabled +
                '" ' +
                off(denied || m.missing || !m.id),
            )) +
        icon('right', 'detail:' + i, '查看详情') +
        '</div>' +
        extra +
        '</article>',
    );
  });
  const saved={stamp,rows};
  const narrowed = !!(category || query || filter);
  for (const [a, t] of [
    ['onAll', narrowed ? '启用筛选项' : '全部启用'],
    ['offAll', narrowed ? '停用筛选项' : '停用可选模组'],
  ]) {
    const b = $('[data-action="' + a + '"]');
    b.textContent = t;
    b.disabled = !out.length || locked() || mods.some((m) => m.readOnly);
    saved[a]={text:t,disabled:b.disabled};
  }
  rows.innerHTML =
    out.join('') ||
    '<div class="dropZone">' +
      ic('box') +
      '<b>' +
      (category ? '暂无匹配的' + category + '模组' : mods.length ? '没有匹配的模组' : '尚未安装模组') +
      '</b><small>可拖入瞄具 BLK、资源 ZIP 或模组</small>' +
      btn('查看安装队列', 'queue') +
      '</div>';
  modLists.set(data,saved);
  for(const img of rows.querySelectorAll('[data-cover]')) img.src=mods[Number(img.dataset.cover)].cover;
}
function handleOpen(k) {
  const [cmd, id, arg] = k.split(':'),
    o = data.open;
  if (cmd === 'start' && locked()) return true;
  if (handleHq(cmd, id)) return true;
  if (questionId && cmd === 'close') {
    replyOpen(-1);
    return true;
  }
  if (cmd === 'answer') {
    replyOpen(id);
    return true;
  }
  if (localClick(k)) return true;
  if (featuredClick(cmd, id)) return true;
  if (authorClick(cmd, id)) return true;
  if (
    [
      'fixStatus',
      'fixBuiltin',
      'fixForce',
      'fixOnline',
      'fixOffline',
      'fixInstall',
      'fixUndo',
      'fixRecover',
    ].includes(cmd)
  ) {
    post(cmd);
    return true;
  }
  if (handleCenter(cmd, id)) return true;
  if (cmd in opages) {
    if (page !== cmd) selectedMod = null;
    if (cmd === 'featured') resetFeatured();
    page = cmd;
    render();
    $('#content').scrollTop = 0;
    if (cmd === 'authors') post('author-list');
    if (cmd === 'featured') post('featured-refresh');
    if (cmd === 'gameSettings' && gameSection === 'hq') inspectHq();
    if (cmd === 'station' && !locked() && station().supported) post('st-refresh');
    if (cmd === 'patches' && o.fixes) post('fixStatus');
    else if (!locked() && ['center','patches','mods'].includes(cmd)) post(cmd==='mods'?'modsVisit':'hubVisit');
    return true;
  }
  const actions = {
    owPrefs: () =>
      pop(
        '启动器设置',
        diagnosticPanel() + '<p>当前目录</p><p class="report">' +
          esc(data.state.root) +
          '</p><p><label><input id="auto" type="checkbox" ' +
          (data.checkMods ? 'checked' : '') +
          '> 打开时检查第三方模组更新</label></p><small>只查询已声明的 GitHub 仓库，安装前确认。</small>' +
          launcherDisclaimer(),
        btn('切换目录', 'chooseRoot') + btn('保存', 'saveOpen', 'btn red'),
      ),
    chooseRoot: () => {
      dlg.close();
      post('folder');
    },
    saveOpen: () => {
      const on = $('#auto').checked;
      dlg.close();
      post('settings', { on, value: data.source || '' });
    },
    owAuthor: authorGuide,
    mt: () => {
      modTab = id;
      render();
    },
    quality: () => post('owSave', { id: 'preset', value: id }),
    bool: () => post('owSave', { id, value: o.settings.values[id] === 'yes' ? 'no' : 'yes' }),
    detail: () => {
      selectedMod = selectedMod === Number(id) ? null : Number(id);
      drawRows();
    },
    winner: () => post('owResolve', { id, value: arg }),
    github: () => post('owGithubFile', { id: nativeMods()[id].id }),
    up: () => post('owOrder', { id, value: 'up' }),
    down: () => post('owOrder', { id, value: 'down' }),
    onAll: () => bulk(true),
    offAll: () => bulk(false),
    delete: () => post('owPreset', { id: 'delete', value: o.library.presets[id].name }),
    preset: () => post('owPreset', { id: 'apply', value: o.library.presets[id].name }),
    savePreset: () => post('owPreset', { id: 'save', value: $('#presetName').value.trim() }),
    switch: () => post('owToggle', { id }),
    uninstall: () => post('owUninstall', { id }),
    remove: () => post('owRemove', { id }),
    install: () => post('owInstall', { id }),
    owCleanupAi: () => post('owCleanupAi'),
    owVehicle: () => post('owVehicle'),
    owAdd: () => {
      page = 'queue';
      post('owAdd');
    },
    owDir: () => {
      page = 'queue';
      post('owDir');
    },
  };
  if (actions[cmd]) {
    actions[cmd]();
    return true;
  }
  return false;
}
document.addEventListener('change', (e) => {
  if (!data.open || busy) return;
  const el = e.target;
  if (el.dataset.pref) {
    post('owSave', { id: el.dataset.pref, value: el.value });
    return;
  }
  if (el.id === 'filter') filter = el.value;
  else return;
  drawRows();
});
document.addEventListener('input', (e) => {
  if (e.target.id === 'modQuery') {
    query = e.target.value;
    drawRows();
  }
});
let dropTimer, dropDepth=0, dropZone;
function canShowDrop(){
  return (page==='mods'||page==='queue')&&!dropBlockReason();
}
function dropBlockReason(){
  if(choosingRoot)return '正在选择游戏目录，请稍后再拖入';
  if(!data.open||!data.state)return '请先选择 OpenWT 目录';
  if(visiting)return '正在刷新模组，请稍后再拖入';
  if(busy)return '正在处理其他操作，请稍后再拖入';
  if(dlg.open)return '请先关闭当前弹窗，再拖入文件';
  if(data.state.recovery)return '请先恢复未完成的操作，再拖入文件';
  if(locked())return '请先退出游戏，再拖入文件';
  return '';
}
let dropTipTimer,dropTip;
function clearDropTip(){
  clearTimeout(dropTipTimer);
  dropTip?.remove();dropTip=null;
}
function dropNotice(message){
  clearModDrop();
  const parent=dlg.open?dlg:document.body;
  if(dropTip?.parentNode===parent&&dropTip.textContent===message)return;
  clearDropTip();
  dropTip=document.createElement('div');
  dropTip.id='drop-feedback';
  dropTip.setAttribute('role','status');
  dropTip.textContent=message;
  parent.append(dropTip);
  dropTipTimer=setTimeout(clearDropTip,2800);
}
function fileDrag(dt){
  return !!(dt?.files?.length || Array.from(dt?.types||[]).includes('Files') ||
    Array.from(dt?.items||[]).some(i=>i.kind==='file'));
}
function clearModDrop(){
  clearTimeout(dropTimer); dropDepth=0;
  dropZone?.remove(); dropZone=null;
}
function trackModDrop(e){
  const dt=e.dataTransfer;
  if(!fileDrag(dt)){clearModDrop();return}
  const reason=dropBlockReason();
  if(reason){dropNotice(reason);return}
  clearDropTip();
  if(!canShowDrop()){clearModDrop();return}
  const count=dt.files?.length||Array.from(dt.items||[]).filter(i=>i.kind==='file').length;

  if(e.type==='dragenter')dropDepth++;
  if(!dropZone){
    dropZone=document.createElement('div');
    dropZone.id='mod-drop-zone';
    dropZone.dataset.page=page;
    dropZone.innerHTML='<div><b></b><span>支持模组、瞄具 BLK 和三图 AI 测试包</span><small>普通模组进队列，AI 测试包直接预览</small></div>';
    document.body.append(dropZone);
  }
  const title='松开即可添加模组'+(count?' · '+count+' 项':'');
  if(dropZone.querySelector('b').textContent!==title)dropZone.querySelector('b').textContent=title;
  clearTimeout(dropTimer);
  dropTimer=setTimeout(clearModDrop,1400);
}
document.addEventListener('dragenter',trackModDrop);
document.addEventListener('dragover', (e) => {
  e.preventDefault();
  trackModDrop(e);
  if(e.dataTransfer)e.dataTransfer.dropEffect=fileDrag(e.dataTransfer)&&!dropBlockReason()?'copy':'none';
});
document.addEventListener('dragleave',e=>{
  if(!dropZone)return;
  dropDepth=Math.max(0,dropDepth-1);
  if(!dropDepth&&!e.relatedTarget){
    clearTimeout(dropTimer);
    dropTimer=setTimeout(clearModDrop,60);
  }
});
window.addEventListener('blur',clearModDrop);
document.addEventListener('visibilitychange',clearModDrop);
document.addEventListener('dragend',clearModDrop);
document.addEventListener('keydown',e=>{if(e.key==='Escape')clearModDrop()},true);
document.addEventListener('drop', (e) => {
  e.preventDefault();
  clearModDrop();
  if(!fileDrag(e.dataTransfer))return;
  const reason=dropBlockReason();
  if(reason)return dropNotice(reason);
  if(!e.dataTransfer.files?.length)return dropNotice('未读取到文件，请使用添加模组');
  clearDropTip();
  try {
    bridge.postMessageWithAdditionalObjects({action:'owDrop'},Array.from(e.dataTransfer.files));
  } catch {
    show('无法读取拖入文件，请使用对应页面的选择按钮');
  }
});

function reviewPanel(d) {
  const r=d.review;
  const sights=sightConfirmation(d);
  if (!r) return sights ? '<div class="install-review">'+sights+advanced(d)+'</div>' : askReport(d);
  const labels={
    missing_texture_pack:['纹理缺失','部分表面可能缺少贴图或显示异常。'],
    missing_dynmodel_desc:['模型描述缺失','部分模型可能无法正常显示。'],
    missing_ui_icon:['图标缺失','界面中可能看不到对应图标。'],
    missing_localization:['本地化文本缺失','名称可能显示为内部代号。']
  };
  const group=(title,n,body)=>'<section><b>'+esc(title)+'</b><strong>'+n+' 条</strong><span>'+esc(body)+'</span></section>';
  return '<div class="install-review">'+(sights||'<div class="ir-product"><b>'+esc(compactLine(r.names.join('、')))+'</b>'+
    (r.vehicles?'<span>涉及 '+r.vehicles+' 辆载具</span>':'')+'</div>')+
    '<div class="ir-head">兼容性提示'+(Object.keys(r.groups).length+(r.other.length?1:0)>1?' · '+r.total+' 条':'')+
    (r.degraded?'<small>'+'仍可安装，部分效果可能不完整'+'</small>':'')+'</div>'+
    '<div class="ir-risks">'+Object.entries(labels).map(([code,[title,hint]])=>
      r.groups[code]?group(title,r.groups[code],hint):'').join('')+
    (r.other.length?group('其他提示',r.other.length,r.other.slice(0,3).map(x=>technical(x)?'存在未识别的兼容性警告，请展开高级信息核对。':compactLine(x,70)).join('\n')+(r.other.length>3?'\n其余提示请展开高级信息。':'')):'')+'</div>'+
    (!sights&&r.safetyText?'<div class="ir-important">'+esc(briefLines(r.safetyText,true)||'请在高级信息中核对操作影响。')+'</div>':'')+
    (!sights&&r.resources?'<div class="ir-resource">'+esc(r.resources.split('\n').slice(0,4).map(l=>compactLine(l)).join('\n'))+'</div>':'')+
    advanced(d)+'</div>';
}

function pickSightScope(d){
  busy=true;
  questionId=d.question;
  const count=d.choices.length, mixed=d.hasExplicit&&d.hasMissing,keep=d.hasExplicit&&!d.hasMissing;
  const groups=d.groups||d.inputs.map(file=>({file,scopes:'待指定',count:1}));
  const total=groups.reduce((n,g)=>n+g.count,0);
  pop('选择瞄具适用范围',
    '<section class="reticle-choice"><div class="sight-summary">'+groups.map(g=>
      '<div><b>'+esc(g.file)+' · '+g.count+' 个瞄具</b><span>原范围：'+esc(g.scopes)+'</span></div>').join('')+'</div>'+
    (d.hasMissing?'<small class="warm">请为未知或非陆战车型重新选择范围。</small>':'')+
    (mixed?'<label class="scope-replace"><input type="checkbox" id="sight-overwrite">覆盖整批范围（含作者已指定的车型）</label><small id="scope-rule">仅为无法识别的范围补选</small>':'')+
    (keep?'<label><input name="sight-target" type="radio" value="keep" checked>保留作者设置 · 未写车型的默认通用</label>':'')+
    '<label><input name="sight-target" type="radio" value="all" '+(keep?'':'checked')+'>所有适用的陆战载具</label>'+
    '<label><input name="sight-target" type="radio" value="one">指定载具</label>'+
    '<div class="sight-picker" hidden><input type="search" maxlength="96" placeholder="搜索载具名称或 ID" aria-label="搜索载具">'+
    '<select size="5" aria-label="匹配的陆战载具"></select><small role="status"></small></div>'+
    '<p class="scope-result" role="status"></p><small>只改变安装范围。原分划的车型筛选、弹种和弹道不变，可能不适用于其他车。</small></section>',
    btn('加入安装队列','answer:0','btn red')+btn('取消 · Esc','answer:-1'));
  const view=dlg.querySelector('.reticle-choice'),panel=view.querySelector('.sight-picker'),
    input=panel.querySelector('input'),options=panel.querySelector('select'),hint=panel.querySelector('small'),
    override=view.querySelector('#sight-overwrite'),button=dlg.querySelector('[data-action="answer:0"]');
  const valid=()=>{
    const mode=view.querySelector('input[type=radio]:checked').value;
    const replace=keep||!!override?.checked;
    if(mixed)view.querySelector('#scope-rule').textContent=replace?'整批改为所选范围，包括未写车型的分划':'只改无法识别的项，已有车型不变，未写车型仍通用';
    const picked=mode==='one'?options.value:'0';
    button.disabled=!picked;
    const index=mode==='keep'?count+1:Number(picked)+(replace?count+2:0);
    button.dataset.action='answer:'+(picked?index:-1);
    const label=mode==='one'?options.selectedOptions[0]?.textContent:'所有适用的陆战载具';
    view.querySelector('.scope-result').textContent=mode==='keep'?'保留原范围 · 共 '+total+' 个瞄具':
      !picked?'请选择一辆载具':(replace?'全部改为 → ':d.hasMissing?'仅无法识别的项 → ':'安装到 → ')+label;
  };
  function fill(){
    const term=input.value.trim().toLowerCase();
    const list=d.choices.map((v,i)=>({...v,index:i+1})).filter(v=>(v.name+' '+v.id).toLowerCase().includes(term));
    options.replaceChildren(...list.slice(0,200).map(v=>new Option(v.name===v.id?v.id:v.name+'  ·  '+v.id,String(v.index))));
    options.selectedIndex=-1;
    hint.textContent=list.length>200?'显示前 200 项，可输入名称缩小范围':list.length?'':'没有匹配的陆战载具';
    valid();
  }
  view.querySelectorAll('input[type=radio]').forEach(r=>r.onchange=()=>{
    panel.hidden=r.value!=='one';
    if(!panel.hidden){fill();input.focus()}else valid();
  });
  if(override)override.onchange=valid;
  input.oninput=fill;options.onchange=valid;valid();
}

// Read only the final projected destinations in each launcher-generated sight block.
// Unrecognized formats retain the original confirmation instead of guessed totals.
function sightConfirmation(d) {
  if (d.title!=='安装并启用资源') return '';
  const raw=cleanReport(d.details).replace(/\r\n?/g,'\n');
  const lines=raw.split('\n'), totals=new Map(), names=new Map(), packages=new Set();
  const risks=new Set(), others=[];
  let total=0, account='', filtered=false, changed=false, renamed=false;
  for(let i=0;i<lines.length;i++){
    const line=lines[i].trim();
    if(!line)continue;
    if(line.startsWith('瞄具范围：')){
      for(const part of line.slice(5).split('→').pop().split('、')){
        const label=part.trim().match(/^(.{1,70}) \(([a-z0-9_+-]+)\) × \d+$/i);
        if(label) names.set(label[2],label[1]);
      }
      while(lines[i+1]?.startsWith('提示：')){
        const note=lines[++i].slice(3);
        if(note.includes('车型筛选'))filtered=true;
        else if(note.includes('按选择设置整包')||note.includes('已将无法识别的范围'))changed=true;
        else if(note.includes('已区分游戏内名称'))renamed=true;
        else if(note!=='仅转换客户端资源，不继承 WTX 身份、版本与加载顺序。')risks.add(compactLine(note));
      }
      const entry=lines[++i]?.match(/^瞄具 · .+（(\d+) 个文件）$/);
      if(!entry||Number(entry[1])<1||Number(entry[1])>1024)return '';
      let id='';
      for(let n=0;n<Number(entry[1]);n++){
        const dest=lines[++i]?.match(/^(游戏内位置：)?client\/UserSights\/([a-z0-9_+-]+)\/mod_(live_sight_[a-f0-9]{20})_[^/]+\.blk$/i);
        if(!dest||!!dest[1]!==(!n)||id&&id!==dest[3])return '';
        id=dest[3];
        totals.set(dest[2],(totals.get(dest[2])||0)+1);
        total++;
      }
      if(packages.has(id))return '';
      packages.add(id);
      continue;
    }
    if(/^(?:游戏内位置：)?client\/UserSights\//i.test(line))return '';
    const counts=line.match(/^涉及账号 (\d+) \/ (\d+)，存档引用 (\d+)，挂载文件 (\d+)$/);
    if(counts){
      if(+counts[1]||+counts[3]||+counts[4])account=[+counts[1]?'涉及账号 '+counts[1]:'',+counts[3]?'存档引用 '+counts[3]:'',+counts[4]?'挂载文件 '+counts[4]:''].filter(Boolean).join('，');
      continue;
    }
    if(/^(?:涂装|音效|任务|载具) · /.test(line)){others.push(compactLine(line,75));continue}
    if(/^(?:[a-z]:[\\/]|\\\\)/i.test(line)){others.push(compactLine(line.split(/[\\/]/).pop(),75));continue}
    if(/^(新增|受影响)　|^游戏内位置：|^下次启动游戏时生效。/.test(line))continue;
    if(d.review&&line.startsWith('提示　'))continue;
    risks.add(compactLine(line));
  }
  if(!total&&(others.length<2||raw.includes('瞄具范围：')))return '';
  const heading=total?(others.length?'将安装 '+(packages.size+others.length)+' 个包 · 瞄具部分：':'将安装 ')+packages.size+' 个包，共 '+total+' 个瞄具':'将安装 '+others.length+' 个包';
  const scope=[...totals].sort((a,b)=>b[1]-a[1]).map(([id,count])=>
    (id==='all_tanks'?'通用':names.has(id)?names.get(id)+' ('+id+')':id)+' × '+count);
  if(filtered)risks.add('分划自带的车型限制仍然生效。');
  else if(changed)risks.add('范围已调整，分划内的车型和弹道设置不变。');
  if(renamed)risks.add('已自动区分同名分划。');
  if(account)risks.add(account);
  const main=scope.slice(0,4).join('　')+(scope.length>4?' 等 '+scope.length+' 个范围':'');
  return '<div class="ir-product"><b>'+esc(heading)+'</b></div><div class="ir-important">'+esc(main)+'</div>'+
    (others.length?'<div class="ir-resource">'+(total?'同时安装：':'')+esc(others.slice(0,5).join('、'))+(others.length>5?' 等 '+others.length+' 项，完整清单见高级信息。':'')+'</div>':'')+
    (risks.size?'<div class="ir-resource">'+esc([...risks].join('\n'))+'</div>':'')+
    (lines.includes('下次启动游戏时生效。')?'<div class="ir-resource">下次启动游戏时生效。</div>':'');
}
