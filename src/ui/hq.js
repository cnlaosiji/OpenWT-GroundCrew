// SPDX-License-Identifier: GPL-3.0-only
let gameSection = 'graphics';
const gameTabs = { graphics: '画面', play: '游戏', hq: '高清资源包' };
function settingsSurface(hq) {
  return (
    '<div class="game-tabs">' +
    Object.entries(gameTabs)
      .map(([key, title]) =>
        btn(title + (key === 'hq' && hq.pending ? ' · 待恢复' : ''), key, gameSection === key ? 'chosen' : ''),
      )
      .join('') +
    '</div>' +
    (gameSection === 'hq' ? hqList(hq) : openSettings(gameSection === 'graphics'))
  );
}
function hqTools(h) {
  return (
    action(ic('folder') + '选包预检', 'hqPick', locked() || !h.available, 'btn') +
    action(ic('refresh') + '刷新', 'hqScan', !h.available || data.state.running || data.waitingStart)
  );
}
function hqSize(value) {
  if (value == null) return '—';
  const level = Math.min(4, Math.floor(Math.log2(Math.max(value, 1)) / 10));
  return (
    (value / 1024 ** level).toLocaleString('zh-CN', { maximumFractionDigits: 2 }) +
    ' ' +
    ['B', 'KiB', 'MiB', 'GiB', 'TiB'][level]
  );
}
function hqList(h) {
  const labels = {
    absent: '未安装',
    installed: '已安装',
    partial: '有缺失',
    unknown: h.scanned ? '待核验' : '未检查',
    conflict: '有冲突',
  };
  function entry(p, child = false) {
    const reason = esc(p.reason || '');
    const display = !child && p.id !== '01' && p.status === 'unknown' ? '待适配' : labels[p.status];
    const status = '<span class="hq-state ' + p.status + '">' + display + '</span>';
    return (
      '<div class="hq-row ' +
      (child ? 'hq-child' : 'hq-pack') +
      '" title="' +
      reason +
      '"><span class="hq-name">' +
      (child ? '' : '<b>' + esc(p.id) + '</b>') +
      esc(p.name) +
      '</span><span>' +
      status +
      '</span><span>' +
      hqSize(p.sizeBytes) +
      '</span><span>' +
      hqSize(p.installedBytes) +
      '</span><div>' +
      (child ? '' : '只读') +
      '</div></div>'
    );
  }
  let summary = h.selected
    ? '<span class="hq-file" title="' +
      esc(h.selected) +
      '">' +
      ic('folder') +
      esc(h.selected) +
      '</span>' +
      btn('取消选择', 'hqClear', 'hq-link', off(locked()))
    : '';
  if (h.pending)
    summary =
      '高清资源操作中断' +
      (h.canRecover
        ? action('恢复', 'hqRecover', data.state.running || !h.available || data.waitingStart, 'btn red')
        : ' · 无有效恢复记录');
  else if (!h.available) summary = '资源工具未接入';
  else if (!h.scanned) summary += h.hint ? esc(h.hint) : locked() ? '当前无法检查' : '等待检查';
  else if (!h.selected) summary = '首测只读 · 可选择本地 ZIP 预检';
  if (!h.pending && h.scanned && h.freeBytes != null)
    summary += '<span class="hq-free">可用空间　' + hqSize(h.freeBytes) + '</span>';
  const primary = h.packs.find((p) => p.id === '01');
  const reason =
    h.scanned && !h.pending && ['partial', 'conflict', 'unknown'].includes(primary?.status)
      ? primary.reason
      : '';
  return (
    '<div class="hq-view"><div class="hq-summary">' +
    summary +
    '</div>' +
    '<div class="hq-grid"><div class="hq-row hq-head"><span>资源包</span><span>状态</span><span>包大小</span><span>当前占用</span><span>权限</span></div>' +
    h.packs.map((p) => entry(p) + p.components.map((part) => entry(part, true)).join('')).join('') +
    '</div>' +
    (reason ? '<p class="hq-warning">' + esc(reason) + '</p>' : '') +
    '</div>'
  );
}
function inspectHq() {
  const h = data.open.hq;
  if (h.available && !h.scanned && !locked()) post('hqScan');
}
function handleHq(cmd) {
  if (cmd.startsWith('hq') && !['hq', 'hqScan', 'hqPick', 'hqRecover', 'hqClear'].includes(cmd)) return true;
  if (Object.hasOwn(gameTabs, cmd)) {
    selectedMod = null;
    page = 'gameSettings';
    gameSection = cmd;
    render();
    $('#content').scrollTop = 0;
    if (cmd === 'hq') inspectHq();
    return true;
  }
  return false;
}
