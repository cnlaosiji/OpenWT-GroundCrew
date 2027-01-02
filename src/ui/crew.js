// SPDX-License-Identifier: GPL-3.0-only
const crewLabel = (s) =>
  ({
    checking: '检查中…',
    loading: '下载中',
    paused: '已暂停',
    retry: '下载中断',
    ready: '可安装',
    available: s.runningBeta ? '可返回稳定版' : '有新版本',
    arming: '准备退出',
  })[s.phase] || '地勤站更新';
const crewPct = (s) => Math.min(100, Math.floor((100 * s.received) / (s.available?.size || 1)));
function crewTools(settings) {
  const s = data.crew;
  return (
    btn(
      ic('down') + '<span>' + crewLabel(s) + (s.phase === 'loading' ? ' ' + crewPct(s) + '%' : '') + '</span>',
      'crew',
      'crew-mini primary-update',
    ) +
    (s.runningBeta || s.betaKey ? btn(s.betaKey?'测试版可用':'测试版运行中','crew','beta-badge'):'') +
    btn(
      ic('report') + '<span>反馈问题</span>',
      'report-launcher',
      'crew-mini feedback-entry',
      'aria-label="反馈问题" title="反馈问题"',
    ) +
    icon('settings', settings, '启动器设置') +
    icon('info', 'crew', '关于 OpenWT 地勤站')
  );
}
function proxyPanel(s, locked) {
  const current = s.downloadProxy || '';
  return (
    '<details class="gc-proxy"><summary>GitHub 下载加速<span>' +
    esc(current || 'GitHub 直连') +
    '</span></summary>' +
    '<div class="gc-proxy-controls"><input id="gc-proxy-url" type="url" spellcheck="false" autocomplete="off" aria-label="HTTPS 加速站根地址" placeholder="https://proxy.example.org" ' +
    off(locked) +
    '>' +
    btn('保存', 'gc-proxy-save', 'btn', off(true)) +
    btn('恢复直连', 'gc-proxy-direct', 'btn', off(locked || !current)) +
    '</div>' +
    '<small>仅用于公开更新附件。第三方可见你的 IP 和公开文件地址。</small>' +
    '<small>只保存可信的 gh-proxy 根地址。游戏补丁需另行选择线路。</small>' +
    '<small class="gc-proxy-result" role="status"></small></details>'
  );
}
function proxyStatus(text, error = false) {
  const status = dlg.querySelector('.gc-proxy-result');
  if (!status) return;
  status.classList.toggle('gc-error', error);
  status.textContent = text;
}
let mirrorCounter = 0,
  mirrorView = null;
paths.cloud = 'M7 18H6a4 4 0 0 1-1-7.87 7 7 0 0 1 13.46-1.71A5 5 0 0 1 18 18h-1M12 11v10m-4-4 4 4 4-4';
function leaveMirror() {
  if (!mirrorView) return;
  const id = mirrorView.id;
  mirrorView = null;
  bridge.postMessage({ action: 'gc-mirror-close', id });
}
function drawMirror() {
  const box = dlg.querySelector('.gc-mirror');
  if (!box || !mirrorView) return;
  const m = mirrorView;
  const fetching = m.state === 'loading';
  const ready = m.state === 'ready';
  const options = m.state === 'options';
  const wait = m.wait;
  const status = options ? m.host : fetching ? '正在获取…' : m.message || '';
  box.innerHTML =
    '<div class="gc-mirror-label">' +
    ic('cloud') +
    '<div><b>启动器网盘下载</b>' +
    (ready ? '' : '<small>夸克网盘</small>') +
    '</div></div>' +
    (status
      ? '<span class="gc-mirror-state' +
        (m.state === 'error' ? ' gc-error' : '') +
        '" role="status">' +
        esc(status) +
        '</span>'
      : '') +
    '<div class="gc-mirror-actions">' +
    (options
      ? action('打开网盘', 'gc-mirror-open', wait, 'btn gc-cloud') +
        action('复制链接', 'gc-mirror-copy', wait) +
        action('返回', 'gc-mirror-back', wait, 'gc-link')
      : (ready ? action('夸克网盘 ' + ic('right'), 'gc-mirror-details', wait, 'btn gc-cloud') : '') +
        action(ic('refresh') + '重新获取', 'gc-mirror-fetch', fetching || wait, 'btn gc-refetch')) +
    '</div>';
}
function fetchMirror() {
  leaveMirror();
  if (!dlg.open || !dlg.querySelector('.gc-mirror')) return;
  const id = String(++mirrorCounter);
  mirrorView = { id, state: 'loading', wait: false };
  drawMirror();
  bridge.postMessage({ action: 'gc-mirror-fetch', id });
}
function mirrorReply(d) {
  if (!mirrorView || d.id !== mirrorView.id || !dlg.open || !dlg.querySelector('.gc-mirror')) return;
  if (!['ready', 'options', 'error'].includes(d.state)) return;
  mirrorView = { id: d.id, state: d.state, key: d.key, host: d.host, message: d.message, wait: false };
  drawMirror();
}
function mirrorClick(k) {
  const m = mirrorView;
  if (!m || !dlg.open || m.wait || !dlg.querySelector('.gc-mirror')) return;
  if (k === 'gc-mirror-fetch') {
    if (m.state !== 'loading') fetchMirror();
    return;
  }
  if (
    !m.key ||
    !(m.state === 'ready'
      ? k === 'gc-mirror-details'
      : m.state === 'options' && ['gc-mirror-open', 'gc-mirror-copy', 'gc-mirror-back'].includes(k))
  )
    return;
  m.wait = true;
  drawMirror();
  bridge.postMessage({ action: k, id: m.id, value: m.key });
}
let deferredInstallNotice = '';
dlg.addEventListener('close', () => {
  if (!dlg.open) {
    leaveMirror();
    if (deferredInstallNotice) show(deferredInstallNotice);
    deferredInstallNotice = '';
  }
});
new MutationObserver(() => {
  if (mirrorView && !dlg.querySelector('.gc-mirror')) leaveMirror();
}).observe(dlg, { childList: true });

function crewOpen(resetProxy = false) {
  const prior = dlg.open ? dlg.querySelector('.gc-proxy') : null;
  const draft = prior?.querySelector('input')?.value;
  const keepExpanded = prior?.open,
    scroll = dlg.querySelector('.inside')?.scrollTop || 0;

  const s = data.crew,
    a = s.available,
    locked = ['arming', 'checking', 'loading'].includes(s.phase),
    note = {
      idle: s.bound ? '可手动检查新版本' : '当前构建未绑定发行公钥，在线更新已锁定。',
      current: '已是最新版本',
      error: '检查未完成',
      available: s.runningBeta ? '可返回稳定版' : '发现新版本',
      ready: '文件校验通过',
      arming: '正在准备备份',
      paused: '已暂停',
      retry: '下载中断',
      checking: '正在验证发行清单…',
      loading: '正在后台下载',
    }[s.phase],
    download = ['loading', 'paused', 'retry', 'ready'].includes(s.phase),
    bytes = (n) => (n / 1048576).toFixed(1) + ' MB',
    mode = {
      available: a ? [s.runningBeta?'下载稳定版 v'+esc(a.version):'下载更新', 'gc-download'] : null,
      paused: ['继续下载', 'gc-download'],
      retry: ['重试下载', 'gc-download'],
      loading: ['暂停', 'gc-pause'],
      ready: ['退出、更新并重启', 'gc-ask'],
    }[s.phase];
  pop(
    '关于与更新',
    '<section class="crew"><div class="gc-head"><img alt="" src="' +
      art.groundcrew +
      '"><div><b>OpenWT 地勤站</b><small>OpenWT GroundCrew　/　独立维护的第三方社区项目</small></div><strong>v' +
      esc(s.current) +
      '</strong></div>' +
      '<div class="gc-options"><span>当前通道</span><div>' +
      '<strong>'+(s.runningBeta?'测试版':'稳定版')+'</strong>' +
      '</div><label><input type="checkbox" data-action="gc-auto" ' +
      (s.auto ? 'checked ' : '') +
      off(locked) +
      '> 启动时检查</label></div>' +
      '<label class="gc-download"><input type="checkbox" data-action="gc-autodownload" ' +
      (!s.runningBeta && s.bound && s.auto && s.autoDownload ? 'checked ' : '') +
      off(locked || !s.bound || !s.auto || s.runningBeta) +
      '> 自动下载稳定版<small>测试版仅手动下载</small></label>' + betaCard(s, locked) +
      '<section class="gc-mirror" aria-label="网盘下载"></section>' +
      proxyPanel(s, locked) +
      '<div class="gc-status">' +
      ic(s.bound ? 'shield' : 'info') +
      '<div><b>' +
      esc(note) +
      (a ? (a.channel==='beta'?'　测试版 v':'　稳定版 v') + esc(a.version) : '') +
      '</b>' +
      (a ? '<small>已验证发行签名　·　' + bytes(a.size) + '</small>' : '') +
      (!s.bound ? '<small>可继续离线启动、管理模组和导入游戏差分包。</small>' : '') +
      (download
        ? '<div class="track"><div style="width:' +
          crewPct(s) +
          '%"></div></div><small>' +
          bytes(s.received) +
          ' / ' +
          bytes(a.size) +
          '　' +
          crewPct(s) +
          '%</small>'
        : '') +
      (s.installNotice ? '<small class="gc-error" role="alert">' + esc(compactLine(s.installNotice)) + '</small>' : '') +
      (s.description ? '<small class="gc-error">'+esc(reportIntro(s.description,true))+'</small>':'')+
      (s.description||s.installNotice ? advanced({details:s.description||s.installNotice,reportId:s.errorId}):'') +
      (a ? '<div class="gc-notes">' + esc(cleanReport(a.notes) || '本次发行未附说明。') + '</div>' : '') +
      '</div></div>' +
      (s.history ? '<small>' + esc(compactLine(s.history)) + '</small>' : '') +
      '<small>仅更新启动器。游戏差分与模组请在对应页面管理。</small>' +
      '<small class="gc-repo">cnlaosiji / OpenWT-GroundCrew ' +
      btn('复制项目链接', 'gc-link', 'gc-link') +
      btn('反馈问题', 'report-launcher', 'gc-link') +
      '</small><small>Noto Sans SC (OFL 1.1)</small>' +
      (data.open
        ? '<small>OpenWT Contributors · MIT　/　openwt-v3　' + esc(data.open.buildId) + '</small>'
        : '<small>兼容 WOP 0.9.5、0.9.5+ 和 OpenWT v3</small>') +
      '</section>',
    (['ready','paused','retry'].includes(s.phase)?btn('放弃本次下载','gc-discard','btn'):s.phase==='available'?btn('重新检查','gc-check','btn'):'') +
    (mode
      ? btn(mode[0], mode[1], 'btn red')
      : btn('检查更新', 'gc-check', 'btn red', off(locked || !s.bound))) +
      btn(s.phase === 'loading' ? '后台下载' : '关闭', 'close', 'btn', off(s.phase === 'arming')),
  );
  const panel = dlg.querySelector('.gc-proxy');
  panel.open = !!keepExpanded;
  const input = panel.querySelector('input');
  const saved = s.downloadProxy || '';
  input.value = resetProxy || draft == null ? saved : draft;
  const update = () => {
    const changed = input.value.trim() !== saved;
    panel.querySelector('[data-action="gc-proxy-save"]').disabled = locked || !changed || !input.value.trim();
    proxyStatus(changed ? '未保存' : '');
  };
  input.oninput = update;
  update();
  if (prior) dlg.querySelector('.inside').scrollTop = scroll;
  if (!prior || !mirrorView) fetchMirror();
  else drawMirror();
}
function proxyReply(reply) {
  data.crew = reply.crew;
  if (!dlg.open || !dlg.querySelector('.gc-proxy')) return;
  crewOpen(!reply.error);
  proxyStatus(
    reply.error || (reply.crew.downloadProxy ? '已保存，下次下载使用加速站。' : '已恢复 GitHub 直连。'),
    !!reply.error,
  );
}
dlg.addEventListener('cancel', (e) => {
  if (dlg.querySelector('.gc-confirm') && dlg.querySelector('[data-action="crew"]:disabled')) e.preventDefault();
});
function installStatus(box, message, pending = false, expired = false) {
  box.querySelector('[role="status"]').textContent = message;
  const ok = dlg.querySelector('[data-action="gc-install"]');
  ok.disabled = pending || expired;
  ok.textContent = pending ? '正在准备…' : '确认更新并重启';
  for (const button of dlg.querySelectorAll('[data-action="crew"], [data-action="close"]'))
    button.disabled = pending;
}
function updateCrew(s) {
  const rejected = s.installNotice &&
    (s.installNotice !== data.crew?.installNotice || s.installKey !== data.crew?.installKey);
  data.crew = s;
  $('#tools').innerHTML = crewTools(data.open ? 'owPrefs' : data.state ? 'settings' : 'folder');
  const box = dlg.open && dlg.querySelector('.gc-confirm');
  if (box) {
    if (s.phase === 'arming') {
      installStatus(box, '正在准备更新，请等待地勤站自动重启。', true);
    } else if (s.phase !== 'ready' || s.available?.version !== box.dataset.version ||
               (s.available?.sha256 || '') !== box.dataset.digest) {
      installStatus(box, s.installNotice || s.description || '更新状态已变化，本次未更新。请返回检查更新。', false, true);
    } else if (rejected) {
      box.dataset.key = s.installKey || '';
      installStatus(box, s.installNotice);
      box.querySelector('.advanced')?.remove();
      box.insertAdjacentHTML('beforeend',advanced({details:s.installNotice,reportId:s.errorId}));
      bindReport(box);
    } else if ((s.installKey || '') !== box.dataset.key) {
      installStatus(box, '更新文件已刷新，请返回重新确认。', false, true);
    }
    // An unchanged ready notification must never replace a pending confirmation.
    return;
  }
  if (dlg.open && dlg.querySelector('.crew')) crewOpen();
  else if (rejected) {
    if (dlg.open) deferredInstallNotice = s.installNotice;
    else show(s.installNotice);
  }
}
function crewClick(k) {
  if (k.startsWith('gc-mirror-')) {
    mirrorClick(k);
    return true;
  }
  if (k === 'gc-check' && dlg.open && dlg.querySelector('.gc-mirror')) fetchMirror();
  if (k === 'close' || k === 'gc-ask') leaveMirror();
  if (k === 'crew') {
    crewOpen();
    return true;
  }
  if (!k.startsWith('gc-')) return false;
  if (k === 'gc-proxy-save' || k === 'gc-proxy-direct') {
    const box = dlg.querySelector('.gc-proxy');
    const button = box?.querySelector('[data-action="' + k + '"]');
    if (!dlg.open || !button || button.disabled || busy) return true;
    const value = k === 'gc-proxy-direct' ? '' : box.querySelector('input').value.trim();
    box.querySelectorAll('input,button').forEach((el) => (el.disabled = true));
    proxyStatus('正在保存…');
    post(k, { value });
    return true;
  }
  if (k === 'gc-install') {
    const box = dlg.open && dlg.querySelector('.gc-confirm');
    if (!box || dlg.querySelector('[data-action="gc-install"]').disabled) return true;
    if (busy) {
      installStatus(box, '其他操作正在进行，本次未更新。请稍后重试。');
      return true;
    }
    if (data.crew.phase !== 'ready' || box.dataset.version !== data.crew.available?.version ||
        box.dataset.digest !== (data.crew.available?.sha256 || '') || box.dataset.key !== (data.crew.installKey || '')) {
      installStatus(box, '更新状态已变化，本次未更新。请返回检查更新。', false, true);
      return true;
    }
    installStatus(box, '正在确认更新，请稍候。', true);
    try { post(k, { id: box.dataset.key }); }
    catch { installStatus(box, '未能发送更新请求，请稍后重试。'); }
    return true;
  }
  if (k === 'gc-ask') {
    if (!dlg.open || !dlg.querySelector('.crew') || data.crew.phase !== 'ready' || !data.crew.available) return true;
    pop(
      '退出、更新并重启地勤站',
      '<div class="gc-confirm">将从 '+(data.crew.runningBeta?'测试版 v':'稳定版 v') +
        esc(data.crew.current) +
        (data.crew.available.channel==='beta'?' 更新到测试版 v':' 更新到稳定版 v') +
        esc(data.crew.available.version) +
        '。<br>'+(data.crew.available.channel==='stable' && usingR5()?'建议先到下载中心撤回陆战 AI 2.3.0，旧版可能无法管理它。<br>':'')+'地勤站将退出并自动重启。只替换启动器，游戏、模组和存档保持原样。<p role="status" aria-live="polite"></p></div>',
      btn('确认更新并重启', 'gc-install', 'btn red') + btn('返回', 'crew'),
    );
    const box = dlg.querySelector('.gc-confirm');
    box.dataset.key = data.crew.installKey || '';
    box.dataset.version = data.crew.available.version;
    box.dataset.digest = data.crew.available.sha256 || '';
    return true;
  }
  if (k === 'gc-autodownload') post(k, { on: !data.crew.autoDownload });
  else if (k === 'gc-auto') post(k, { on: !data.crew.auto });
  else post(k);
  return true;
}
