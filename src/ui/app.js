const esc = escapeText;
paths.settings =
  'M10 2h4l.7 2.8 2.4 1.4 2.7-.8 2 3.5-2 2v2.4l2 2-2 3.5-2.7-.8-2.4 1.4L14 22h-4l-.7-2.6-2.4-1.5-2.7.8-2-3.5 2-2v-2.4l-2-2 2-3.5 2.7.8 2.4-1.4z M15.4 12a3.4 3.4 0 1 1-6.8 0 3.4 3.4 0 1 1 6.8 0';
let visiting=false, afterVisit=null;
let data = {},
  page = 'patch',
  tab = 0,
  selected = '',
  busy = false,
  timer;
const bridge = window.chrome.webview;
function post(action, fields = {}) {
  if(visiting && ['hubVisit','modsVisit','fixStatus','author-list','featured-refresh','st-refresh','hqScan'].includes(action)){
    afterVisit={page,action,fields};return;
  }
  if (!busy || action === 'cancel') {
    if (action === 'folder') {clearModDrop();choosingRoot = true;}
    bridge.postMessage({ action, ...fields });
  }
}
function show(t) {
  clearTimeout(timer);
  $('#toast').textContent = t;
  $('#toast').hidden = false;
  timer = setTimeout(() => ($('#toast').hidden = true), 3500);
}
function pop(title, html, buttons = '') {
  clearModDrop();
  dlg.innerHTML =
    '<div class="head"><h3>' +
    esc(title) +
    '</h3>' +
    icon('close', 'close', '关闭') +
    '</div><div class="inside">' +
    html +
    '</div><div class="actions">' +
    (buttons || btn('关闭', 'close')) +
    '</div>';
  bindReport(dlg);
  if (!dlg.open) dlg.showModal();
}
document.addEventListener(
  'error',
  (e) => {
    const img = e.target;
    if (img instanceof HTMLImageElement) {
      img.hidden = true;
      if (img.hasAttribute('src')) show('本地图片无法显示');
    }
  },
  true,
);
const picture = (key, alt) =>
  art[key] ? '<img alt="' + esc(alt) + '" src="' + art[key] + '">' : '<span class="art-empty">缺少原图</span>';
let localArt = null;
function setLocalArt(message) {
  for (const name of Object.keys(art)) if (name !== 'groundcrew') delete art[name];
  for (const name of ['sky', 'sea', 'hero']) document.documentElement.style.removeProperty('--game-' + name);
  localArt = message;
  if (!message) return;
  for (const [key, src] of Object.entries(message.images)) {
    if (
      !/^(sky|sea|hero|tank|heli|jet|cnflag|usflag|uscard|cncard|(?:m1agds|zbd100)_(?:slot|tooltip))$/.test(
        key,
      ) ||
      !/^data:image\/(?:jpeg|png|avif|svg\+xml);base64,[A-Za-z0-9+/]+=*$/.test(src)
    )
      continue;
    art[key] = src;
    if (['sky', 'sea', 'hero'].includes(key))
      document.documentElement.style.setProperty('--game-' + key, 'url("' + src + '")');
  }
}
const off = (b) => (b ? 'disabled' : '');
function render() {
  if (data.open) return drawOpen();
  if (!data.state) {
    $('.shell').classList.add('ow');
    $('#tools').innerHTML = crewTools('settings');
    $('nav').innerHTML = btn(ic('home') + '启动首页', 'folder', 'active');
    $('#toolbar').innerHTML = '<div class="appname">' + ic('folder') + '<h2>选择游戏目录</h2></div>';
    $('#content').innerHTML =
      '<div class="welcome-stack"><section class="existing"><h2>已有 OpenWT</h2>' +
      '<p>选择包含 <b>OpenWT.exe</b> 的文件夹。请勿选择 client 子目录或压缩包。</p>' +
      btn(ic('folder') + '选择已有目录','folder','btn red') +
      '<small>也可选择 WOP 0.9.5 / 0.9.5+ 游戏根目录</small></section>'+resourceCard(true)+'</div>';
    $('aside').innerHTML =
      '<article class="panel folder-example">' + head('folder','目录示例') +
      '<section><b>'+ic('folder')+' OpenWT</b><span>选这一层</span>'+
      '<div>├　OpenWT.exe<br>├　client<br>├　manifests<br>└　runtime</div></section>'+
      '<p>先将完整资源解压到同一目录，再选择游戏文件夹。</p>'+
      '<p>把地勤站放在 OpenWT.exe 旁，首次启动即可自动识别。</p></article>';
    $('footer').innerHTML = '待选择目录　·　地勤站 v' + esc(data.crew.current);
    return;
  }
  document.querySelector('.shell').classList.remove('ow');
  if (!['patch', 'mods'].includes(page)) page = 'patch';
  const s = data.state || {},
    patch = page === 'patch',
    ready = s.ready,
    lock = !ready || s.running || data.waitingStart || s.recovery;
  const latest = data.updates?.patch,
    valid = ready && s.baseVersion !== '未知';

  $('#tools').innerHTML = crewTools('settings');
  $('nav').innerHTML =
    btn(ic('patch') + '补丁管理', 'patch', patch ? 'active' : '') +
    btn(ic('box') + '模组管理', 'mods', patch ? '' : 'active');
  $('#toolbar').innerHTML =
    '<div class="appname">' +
    ic(patch ? 'patch' : 'box') +
    '<h2>' +
    (patch ? '补丁管理' : '模组管理') +
    '</h2></div><div class="actions">' +
    (patch
      ? btn(ic('folder') + '本地导入', 'import', 'btn', off(lock)) +
        btn(ic('refresh') + '检查更新', data.source ? 'check' : 'settings', 'btn', off(!ready))
      : btn(ic('folder') + '导入模组', 'importMod', 'btn', off(lock)) +
        btn(ic('refresh') + '检查更新', 'checkMods', 'btn', off(!ready))) +
    '</div>';
  $('#content').innerHTML = patch ? patchPage(s, latest) : modPage(lock);
  let action = btn(ic('folder') + '选择游戏目录', 'folder', 'btn apply');
  if (s.recovery) action = btn(ic('refresh') + '恢复中断的安装', 'undo', 'btn apply', off(s.running));
  else if (ready && latest) action = btn(ic('down') + '下载并安装', 'updatePatch', 'btn apply', off(lock));
  else if (ready)
    action = btn(
      ic(data.source ? 'refresh' : 'settings') + (data.source ? '检查补丁更新' : '配置更新源'),
      data.source ? 'check' : 'settings',
      'btn apply',
    );
  $('aside').innerHTML =
    '<article class="panel">' +
    head('info', '游戏信息') +
    '<div class="list">' +
    row('离线版版本', '<b>' + esc(s.baseVersion || '—') + '</b>') +
    row('客户端版本', '<span>' + esc(s.engine || '—') + '</span>') +
    row(
      '游戏目录',
      btn(
        '<bdi>' + esc(s.root || '点击选择') + '</bdi>' + ic('folder'),
        'folder',
        'path',
        'title="选择游戏目录"',
      ),
    ) +
    row(
      '识别状态',
      tag((valid && !s.recovery ? ic('check') : '') + esc(s.status || '未选择目录'), !valid || s.recovery),
    ) +
    '</div></article>' +
    '<article class="panel patch">' +
    head('patch', '增强补丁') +
    '<div class="list">' +
    row('当前版本', '<b>' + esc(s.patch || '—') + '</b>') +
    row('目标版本', '<b>' + esc(latest?.tag || '—') + '</b>') +
    row('更新来源', btn(data.source ? 'GitHub Releases' : '未配置', 'settings', 'link')) +
    row('下载大小', '<span>' + (latest ? (latest.bytes / 1048576).toFixed(1) + ' MB' : '—') + '</span>') +
    row(
      '补丁状态',
      '<span>' +
        esc(
          s.recovery
            ? '等待恢复'
            : data.hints?.patch ||
                (!ready ? '请选择目录' : !valid ? '需核对版本' : data.source ? '待检查' : '可本地导入'),
        ) +
        '</span>',
    ) +
    (s.rollback ? btn('回退上次补丁', 'undo', 'link', off(lock)) : '') +
    '</div>' +
    action +
    '</article>' +
    '<div class="panel startzone">' +
    btn(
      ic('play') + (data.waitingStart ? '正在启动' : s.running ? '游戏运行中' : '启动游戏'),
      'start',
      'red launch',
      off(lock),
    ) +
    '</div>';
  $('footer').innerHTML =
    '<i class="led"></i>' +
    esc(!ready ? '待选择目录' : s.recovery ? '需要恢复' : s.running ? '游戏运行中' : '已就绪') +
    '<span class="divide"></span><span class="footnote">本游戏完全免费，如果你付费了，那么就是你被骗了。</span><span class="last"></span>' +
    btn(ic('refresh') + '重新扫描', 'rescan', '') +
    '<span class="divide"></span>地勤站 v' +
    esc(data.crew.current);
}
function patchPage(s, latest) {
  const title = latest
    ? '增强补丁 ' + latest.tag
    : s.recovery
      ? '安装中断'
      : s.ready
        ? 'WOP ' + s.baseVersion
        : '选择离线版目录';
  const tips = [
    [
      'heli',
      '识别本地版本',
      s.ready
        ? '已扫描游戏文件，当前客户端 ' + s.engine + '。'
        : '选择含 OpenWT.exe 或 WarThunderOffline.exe 的文件夹。',
    ],
    [
      'tank',
      '安装增强补丁',
      data.source
        ? '点击检查更新，或手动选择本地补丁 ZIP。'
        : '支持离线 ZIP 导入。可在设置中指定 GitHub 更新源。',
    ],
    ['jet', '保留个人进度', '写入前备份受影响文件，跳过存档和个人配置。'],
  ];
  const status = [
    [
      'heli',
      '基础版本',
      s.baseVersion === '0.9.5'
        ? '与升级前备份的 8 项指纹相符，安装仍需逐项校验。'
        : s.baseVersion === '0.9.5+'
          ? '8 项版本特征与已核实的 0.9.5+ 版本相符。'
          : '当前目录没有匹配的版本特征。',
    ],
    [
      'tank',
      '增强内容',
      s.patch === '本机增强版'
        ? '直升机 PvE 等 6 个相关文件与本地安装记录一致。'
        : '当前补丁状态为「' + (s.patch || '未识别') + '」。',
    ],
    [
      'jet',
      '本地模组',
      '扫描到 ' +
        data.mods.length +
        ' 个包，包含 ' +
        data.mods.filter((x) => x.builtin).length +
        ' 个内置模组。',
    ],
  ];
  let notes =
    latest && tab === 0
      ? '<div class="release">' + esc(latest.notes || '发布者未提供本次更新说明。') + '</div>'
      : '<div class="notes">' +
        (tab || !s.ready ? tips : status)
          .map(
            ([image, name, text], i) =>
              '<div class="note">' +
              picture(image, '') +
              '<div><h3>' +
              esc(name) +
              '</h3><p>' +
              esc(text) +
              '</p></div></div>',
          )
          .join('') +
        '</div>';
  return (
    '<div class="hero"><div class="artlabel"><span>' +
    (latest ? '发现更新' : '本地版本') +
    '</span></div><h1>' +
    esc(title) +
    '</h1><p>' +
    esc(
      latest
        ? '适用于 WOP ' + s.baseVersion
        : s.recovery
          ? '请先恢复备份'
          : s.patch === '本机增强版'
            ? '已检测到本机增强内容'
            : s.ready
              ? s.patch
              : '支持 OpenWT 和 WOP 0.9.5 / 0.9.5+',
    ) +
    '</p></div>' +
    '<div class="tabs">' +
    btn(latest ? '更新内容' : '本地概览', 'tab0', tab ? '' : 'active') +
    btn('安装说明', 'tab1', tab ? 'active' : '') +
    '</div>' +
    notes
  );
}
function cover(m) {
  let img = m.builtin ? art[m.id + '_tooltip'] : m.cover;
  if (!img)
    return (
      '<div class="noart">' + (m.builtin ? '缺少原图' : ic('box')) + '<small>' + esc(m.id) + '</small></div>'
    );
  const bg = m.builtin && art[m.id === 'zbd100' ? 'cncard' : 'uscard'];
  return (
    (bg ? '<img class="backdrop" alt="" src="' + bg + '">' : '') +
    '<img class="vehicle" alt="模组封面" src="' +
    img +
    '">'
  );
}
function current() {
  return data.mods.find((m) => inGroup(m) && m.source === selected) || data.mods.find(inGroup);
}
function modPage(lock) {
  let m = current();
  const list = data.mods
    .map((x, k) => {
      if (!inGroup(x)) return '';
      let slot = x.builtin ? art[x.id + '_slot'] : x.cover;
      return (
        '<div class="mod ' +
        (x === m ? 'on' : '') +
        '">' +
        btn(
          (slot
            ? '<img class="slot" alt="" src="' + slot + '">'
            : x.builtin
              ? '<span class="slot">缺图</span>'
              : ic('box')) +
            '<div><b>' +
            esc(x.name) +
            '</b><small>' +
            esc(x.error ? '检查失败' : 'v' + x.version + ' · ' + modGroups(x).join(' / ')) +
            (data.updates['mod:' + x.id] ? ' · 可更新' : '') +
            '</small></div>' +
            ic('right'),
          'select-' + k,
          'pick',
        ) +
        '</div>'
      );
    })
    .join('');
  let detail =
    '<p class="dim">' + (category ? '此分类暂无模组。' : '导入包含 mod.json 的 ZIP 即可添加模组。') + '</p>';
  if (m) {
    const release = data.updates['mod:' + m.id];
    const toggle = btn(
      '',
      'toggle',
      'switch ' + (m.enabled ? 'enabled' : ''),
      'role="switch" aria-label="启用模组" aria-checked="' + m.enabled + '" ' + off(lock),
    );
    detail = m.error
      ? '<b>' + esc(m.name) + '</b><p>' + esc(m.error) + '</p>'
      : '<button class="showcase" data-action="large" title="查看大图">' +
        cover(m) +
        '</button><div class="between"><h3>' +
        esc(m.name) +
        '</h3>' +
        (m.builtin ? tag('内置 · 已启用') : toggle) +
        '</div>' +
        row('模组作者', '<b>' + esc(m.author) + '</b>') +
        row('模组版本', '<b>v' + esc(m.version) + '</b>') +
        (m.builtin
          ? row(
              '所属阵营',
              '<span class="flex">' +
                (art.cnflag ? picture(m.id === 'zbd100' ? 'cnflag' : 'usflag', '') : '') +
                (m.id === 'zbd100' ? '中国' : '美国') +
                '</span>',
            )
          : '') +
        row(
          '更新方式',
          '<span>' + esc(m.builtin ? '由游戏管理' : m.repo ? m.repo.slice(19) : '本地导入') + '</span>',
        ) +
        btn('反馈问题', 'report-wop', 'tiplink') +
        row('安装位置', '<span>Mod&#92;' + esc(m.source) + '</span>') +
        (release
          ? btn(ic('down') + '更新至 ' + esc(release.tag), 'updateMod', 'red btn', off(lock))
          : '<small>' + esc(data.hints['mod:' + m.id] || '') + '</small>');
  }
  return (
    '<div class="tabs"><strong>已安装（' +
    data.mods.length +
    '）</strong><small>' +
    esc(data.hints.mods || '内置模组由游戏管理') +
    '</small></div>' +
    categories(data.mods) +
    '<div class="mods"><div class="modlist"><div class="scrollmods">' +
    list +
    '</div><div class="authorTip">' +
    ic('info') +
    '<div>' +
    btn('模组创建贴士 ' + ic('right'), 'author', 'tiplink') +
    '<p>Vibe Coding 离线手册</p>' +
    '</div></div></div><div class="detail">' +
    detail +
    '</div></div>'
  );
}
function diagnosticPanel() {
  return '<section class="gc-diagnostics"><div><strong>启动诊断</strong>' +
    '<small data-diagnostic-result role="status">最近一次检查或启动 · 脱敏后仅保存到本地</small></div>' +
    btn(ic('down') + '导出日志', 'diagnostic-export', 'btn') + '</section>' +
    (data.open?'<section class="gc-diagnostics"><div><strong>陆战 AI 与模组</strong><small style="display:block;margin-top:.35em">先预览，确认后修复。可撤回上次修复。</small></div>'+btn('尝试修复环境','owRepairEnv','btn red')+'</section>':'');
}
function launcherDisclaimer() {
  return (
    '<section class="gc-disclaimer" aria-labelledby="notice-title">' +
    '<h3 id="notice-title">' +
    ic('info') +
    '免责声明</h3>' +
    '<p><strong>OpenWT 地勤站完全免费</strong>，下载、使用和更新均不收费。</p>' +
    '<p>本启动器由社区独立开发维护，属于非官方项目，与 Gaijin 无隶属关系。</p>' +
    '<p>《战争雷霆》（War Thunder）的游戏版权归 Gaijin 及相关权利人所有，商标与第三方内容归各自权利人所有。</p>' +
    '<p>本启动器不含游戏本体。安装模组或更新前，请备份重要存档。</p></section>'
  );
}
function settings() {
  if (!data.state) {
    pop(
      '启动器设置',
      diagnosticPanel() + launcherDisclaimer(),
      btn('关闭', 'close') + btn('选择游戏目录', 'selectGameFolder', 'btn red'),
    );
    return;
  }
  pop(
    '启动器设置',
    diagnosticPanel() + '<label for="repo">增强补丁的公开 GitHub 仓库</label><input id="repo" placeholder="https://github.com/owner/repo" value="' +
      esc(data.source || '') +
      '"><small>留空时仅使用本地补丁。请只填写可信发布者的仓库。</small><p><label><input id="auto" type="checkbox" ' +
      (data.checkMods ? 'checked' : '') +
      '> 启动时检查第三方模组更新</label></p><small>读取模组声明的公开仓库，安装前仍会确认。</small>' +
      launcherDisclaimer(),
    btn('取消', 'close') + btn('保存', 'save', 'red btn'),
  );
}
const commands = {
  close: () => dlg.close(),
  author: authorGuide,
  settings,
  selectGameFolder: () => {
    dlg.close();
    post('folder');
  },
  save: () => {
    let value = $('#repo').value.trim(),
      on = $('#auto').checked;
    dlg.close();
    post('settings', { value, on });
  },
  large: () => {
    const m = current();
    pop(m.name, '<div class="enlarged">' + cover(m) + '<p>模组作者　' + esc(m.author) + '</p></div>');
  },
  updatePatch: () => post('download'),
  updateMod: () => post('download', { id: 'mod:' + current().id }),
  toggle: () => post('toggle', { id: current().id, on: !current().enabled }),
  patch: () => {
    page = 'patch';
    render();
  },
  mods: () => {
    page = 'mods';
    render();
  },
  tab0: () => {
    tab = 0;
    render();
  },
  tab1: () => {
    tab = 1;
    render();
  },
};
document.addEventListener('click', (e) => {
  const k = e.target.closest('[data-action]')?.dataset.action;
  if (!k) return;
  if(k==='detail-copy'){
    const box=e.target.closest('.advanced');
    if(e.isTrusted&&box?.open&&dlg.open)copyDetail(box);
    return;
  }
  if (visiting && !Object.hasOwn(opages,k) && k!=='close') {show('正在刷新本地状态，请稍候');return}
  if(data.open&&['owRepairEnv','owUndoEnv','envRecover'].includes(k)){
    if(busy)return;
    if(dlg.open)dlg.close();
    post(k==='envRecover'?'owRecover':k);return;
  }
  if (k === 'diagnostic-export') {
    const status = dlg.querySelector('[data-diagnostic-result]');
    if (status) status.textContent = busy ? '正在处理其他任务，请稍后导出。' : '请选择保存位置…';
    if (!busy) post(k);
    return;
  }
  if (patchClick(k)) return;
  if (guideClick(k, e.target.closest('[data-action]'))) return;
  if (feedbackClick(k)) return;
  if (pilotClick(k)) return;
  if (crewClick(k)) return;
  if (k.startsWith('group:')) {
    category = groups[Number(k.slice(6))];
    if (category === '全部') category = '';
    selected = '';
    selectedMod = null;
    render();
    return;
  }
  if (data.open && handleOpen(k)) return;
  if (k.startsWith('select-')) {
    selected = data.mods[Number(k.slice(7))].source;
    render();
    return;
  }
  if (commands[k]) commands[k]();
  else post(k);
});
dlg.oncancel = (e) => {
  if (busy) {
    e.preventDefault();
    if (patchFlow) patchClick('patch-cancel');
    else if (questionId) replyOpen(-1);
  }
};
bridge.addEventListener('message', ({ data: d }) => {
  if(d.type==='report-copy-result'){
    const box=dlg.querySelector('.advanced');
    if(box?.dataset.rid===d.id && box.querySelector('button').disabled)copyResult(box,d.ok);
    return;
  }
  if(d.type==='drop-rejected'){dropNotice(d.message);return;}
  if(d.type==='visit'){
    if(d.active&&dropZone)dropNotice('正在刷新模组，请稍后再拖入');
    visiting=d.active;
    document.body.classList.toggle('visiting',visiting);
    if(!visiting){
      const pending=afterVisit;afterVisit=null;
      if(pending?.page===page && pending.action!=='modsVisit' && !(pending.action==='hubVisit'&&d.center)) post(pending.action,pending.fields);
      else if(d.center===false && page==='center' && data.open && !locked()) post('hubVisit');
    }
    return;
  }
  if(d.type==='patch-tip'){
    if(data.state?.root===d.root && data.open?.fixes?.installedVersion===d.installed && !busy){
      data.open.fixes.suggested=d.version;
      if(['patches','center','mods'].includes(page)) render();
      show('综合补丁可更新至 v'+d.version+'，请到下载中心查看');
    }
    return;
  }
  if (d.type === 'diagnostic-result') {
    const status = dlg.querySelector('[data-diagnostic-result]');
    if (dlg.open && status) status.textContent = d.message;
    else show(d.message);
    return;
  }
  if (d.type === 'launch') {
    receiveLaunch(d.launch);
    return;
  }
  if (d.type === 'drop-page') {
    if (data.open && ['patches', 'queue', 'authors', 'center', 'update', 'hq'].includes(d.target)) {
      if (d.target === 'hq') gameSection = 'hq';
      selectedMod = null;
      page = d.target === 'hq' ? 'gameSettings' : d.target;
      render();
      $('#content').scrollTop = 0;
    }
    return;
  }
  if (receiveDiscovery(d)) return;
  if (d.type === 'crew-mirror') {
    mirrorReply(d);
    return;
  }
  if (patchTransfer(d)) return;
  if (d.type === 'local-art') {
    setLocalArt(d);
    return;
  }
  if (d.type === 'guide-error') {
    guideNotice(d.message);
    return;
  }
  if (d.type === 'crew-route') {
    proxyReply(d);
    return;
  }
  if (feedbackMessage(d)) return;
  if (d.type === 'crew-link') {
    const link = dlg.querySelector('.gc-link');
    if (link) link.textContent = d.ok ? '已复制项目链接' : '复制失败，请稍后重试';
    return;
  }
  if (d.type === 'crew') {
    updateCrew(d.crew);
    if (!data.state) $('#tools').innerHTML = crewTools('settings');
    return;
  }
  if(d.type==='sight-scope'){pickSightScope(d);return;}
  if (d.type === 'question') {
    askOpen(d);
    return;
  }
  if (d.type === 'busy') {
    clearModDrop();
    busy = true;
    dlg.innerHTML =
      '<div class="inside">' +
      esc(d.label) +
      (d.percent < 0
        ? '…'
        : '　' + d.percent + '%<div class="track"><div style="width:' + d.percent + '%"></div></div>') +
      '</div>' +
      (d.cancel ? '<div class="actions">' + btn('取消', 'cancel') + '</div>' : '');
    if (!dlg.open) dlg.showModal();
    return;
  }
  if (busy) dlg.close();
  busy = false; choosingRoot = false; maybeNotice();
  if (d.type === 'author-state') {
    receiveAuthors(d);
    return;
  }
  if (d.type === 'error') {
    errorReport(d);
    return;
  }
  if (data.state?.root !== d.state?.root) {
    clearModDrop();
    selected = '';
    page = d.open ? 'home' : 'patch';
    resetOpen();
  }
  if (localArt && localArt.root !== d.state?.root) setLocalArt(null);
  if(visiting) selectedMod=null;
  data = d;
  render();
  if (localArt?.missing?.length) show('原图缺失或不匹配 · ' + localArt.missing.length + ' 张');
  if(d.environment){environmentReport(d.environment);return}
  if(d.reportId && d.message && !dlg.open)resultReport(d);
  else if (d.message) show(cleanReport(d.message));
});
post('init');
