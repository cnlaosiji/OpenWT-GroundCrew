const crewLabel = (s) =>
  ({
    checking: '检查中…',
    loading: '下载中',
    paused: '已暂停',
    retry: '下载中断',
    ready: '可安装',
    available: '有新版本',
    arming: '准备退出',
  })[s.phase] || '地勤站更新';
const crewPct = (s) => Math.min(100, Math.floor((100 * s.received) / (s.available?.size || 1)));
function crewTools(settings) {
  const s = data.crew;
  return (
    btn(
      ic('down') + '<span>' + crewLabel(s) + (s.phase === 'loading' ? ' ' + crewPct(s) + '%' : '') + '</span>',
      'crew',
      'crew-mini',
    ) +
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
function crewOpen() {
  const s = data.crew,
    a = s.available,
    locked = ['arming', 'checking', 'loading'].includes(s.phase),
    note = {
      idle: s.bound ? '可手动检查新版本' : '当前构建未绑定发行公钥，在线更新已锁定。',
      current: '已是最新版本',
      error: '检查未完成',
      available: '发现新版本',
      ready: '文件校验通过',
      arming: '正在准备备份',
      paused: '已暂停',
      retry: '下载中断',
      checking: '正在验证发行清单…',
      loading: '正在后台下载',
    }[s.phase],
    download = ['loading', 'paused', 'retry', 'ready'].includes(s.phase),
    bytes = (n) => (n / 1048576).toFixed(1) + ' MB',
    channel = (id, title) => btn(title, 'gc-' + id, s.channel === id ? 'chosen' : '', off(locked)),
    mode = {
      available: ['下载更新', 'gc-download'],
      paused: ['继续下载', 'gc-download'],
      retry: ['重试下载', 'gc-download'],
      loading: ['暂停', 'gc-pause'],
      ready: ['退出并更新', 'gc-ask'],
    }[s.phase];
  pop(
    '关于与更新',
    '<section class="crew"><div class="gc-head"><img alt="" src="' +
      art.groundcrew +
      '"><div><b>OpenWT 地勤站</b><small>OpenWT GroundCrew　/　独立维护的第三方社区项目</small></div><strong>v' +
      esc(s.current) +
      '</strong></div>' +
      '<div class="gc-options"><span>更新通道</span><div>' +
      channel('stable', '稳定版') +
      channel('beta', '测试版') +
      '</div><label><input type="checkbox" data-action="gc-auto" ' +
      (s.auto ? 'checked ' : '') +
      off(locked) +
      '> 启动时检查</label></div>' +
      '<label class="gc-download"><input type="checkbox" data-action="gc-autodownload" ' +
      (s.bound && s.auto && s.autoDownload ? 'checked ' : '') +
      off(locked || !s.bound || !s.auto) +
      '> 自动后台下载新版本<small>仅在启动检查时下载，安装仍需确认退出</small></label>' +
      (s.channel === 'beta' ? '<small>测试版可能不稳定，切回稳定通道后只接收更高版本。</small>' : '') +
      '<div class="gc-status">' +
      ic(s.bound ? 'shield' : 'info') +
      '<div><b>' +
      esc(note) +
      (a ? '　v' + esc(a.version) : '') +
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
      (s.description ? '<small class="gc-error">' + esc(s.description) + '</small>' : '') +
      (a ? '<div class="gc-notes">' + esc(a.notes || '本次发行未附说明。') + '</div>' : '') +
      '</div></div>' +
      (s.history ? '<small>' + esc(s.history) + '</small>' : '') +
      '<small>仅更新启动器。游戏差分与模组请在对应页面管理。</small>' +
      '<small class="gc-repo">cnlaosiji / OpenWT-GroundCrew ' +
      btn('复制项目链接', 'gc-link', 'gc-link') +
      btn('反馈问题', 'report-launcher', 'gc-link') +
      '</small><small>Noto Sans SC (OFL 1.1)</small>' +
      (data.open
        ? '<small>OpenWT Contributors · MIT　/　openwt-v3　' + esc(data.open.buildId) + '</small>'
        : '<small>兼容 WOP 0.9.5、0.9.5+ 和 OpenWT v3</small>') +
      '</section>',
    (mode
      ? btn(mode[0], mode[1], 'btn red')
      : btn('检查更新', 'gc-check', 'btn red', off(locked || !s.bound))) +
      btn(s.phase === 'loading' ? '后台下载' : '关闭', 'close', 'btn', off(s.phase === 'arming')),
  );
}
function updateCrew(s) {
  data.crew = s;
  $('#tools').innerHTML = crewTools(data.open ? 'owPrefs' : 'settings');
  if (dlg.open && (dlg.querySelector('.crew') || dlg.querySelector('.gc-confirm'))) crewOpen();
}
function crewClick(k) {
  if (k === 'crew') {
    crewOpen();
    return true;
  }
  if (!k.startsWith('gc-')) return false;
  if (k === 'gc-ask') {
    pop(
      '退出并更新地勤站',
      '<div class="gc-confirm">将从 v' +
        esc(data.crew.current) +
        ' 更新到 v' +
        esc(data.crew.available.version) +
        '。<br>地勤站将退出，在同目录保留旧版备份并检查新版界面。检查失败时自动恢复。更新后请重新打开地勤站。<br>保留现有配置，游戏和模组不变。</div>',
      btn('确认退出并更新', 'gc-install', 'btn red') + btn('返回', 'crew'),
    );
    return true;
  }
  if (k === 'gc-stable' || k === 'gc-beta') post('gc-channel', { value: k.slice(3) });
  else if (k === 'gc-autodownload') post(k, { on: !data.crew.autoDownload });
  else if (k === 'gc-auto') post(k, { on: !data.crew.auto });
  else post(k);
  return true;
}
