// SPDX-License-Identifier: GPL-3.0-only
let localTab = 'overview',
  vehicleFilter = '',
  chosenUnits = new Set(),
  localStamp = '',
  selectedSide = 'enemy',
  draftOptions = null;
paths.save = 'M4 3h12l5 5v13H3V3zM8 3v6h8V3M7 21v-8h10v8';
const station = () => data.open.station;
const localButton = (name, cmd, disabled = false, cls = 'btn') =>
  action(
    name,
    'local-' + cmd,
    locked() || disabled || !['refresh', 'vehicles', 'side'].includes(cmd.split(':')[0]),
    cls,
  );
const limitedTitle = '移出研发的载具';
function quickOffline() {
  const s = station();
  if (!s.supported) return '';
  const toggle = (name, key, on) =>
    row(
      name,
      btn(
        on == null ? '不可用' : on ? '开' : '关',
        'local-' + key,
        'station-switch ' + (on ? 'set' : ''),
        'role="switch" aria-checked="' +
          (on === true) +
          '" aria-label="' +
          name +
          '" title="' +
          esc(s[key + 'Error'] || name) +
          '" ' +
          off(locked() || on == null),
      ),
    );
  return (
    '<div class="quick-offline">' +
    toggle('跳过蜗牛片头', 'logo', s.skip) +
    toggle('关闭低清提示', 'notice', s.notice) +
    '</div>'
  );
}
function draftMark() {
  const mark = $('#draft-mark');
  if (mark)
    mark.hidden = !draftOptions || JSON.stringify(draftOptions) === JSON.stringify(station().profile?.config);
}
function localPage() {
  const s = station(),
    p = s.profile;
  if (!s.supported) return '<div class="owpad">存档工具仅适用于已核验的 OpenWT 1.0.2 构建。</div>';
  const stamp = JSON.stringify([data.state.root, p?.slot, p?.revision, p?.digest]);
  if (localStamp !== stamp) {
    chosenUnits.clear();
    draftOptions = null;
    localStamp = stamp;
    selectedSide = 'enemy';
  }
  const options = (s.slots || [])
    .map(
      (x, i) =>
        '<option value="' +
        i +
        '" ' +
        (p?.slot === x.slot ? 'selected ' : '') +
        off(!!x.error) +
        '>' +
        esc(x.slot + '　·　' + (x.error || x.count + ' 辆 / ' + x.battles + ' 场')) +
        '</option>',
    )
    .join('');
  const picker =
    '<div class="slot-picker"><label for="slot-choice">本地存档 · 只读</label><select id="slot-choice" ' +
    off(locked()) +
    '><option value="">请选择</option>' +
    options +
    '</select>' +
    localButton('重新读取', 'refresh') +
    '</div>';
  if (!p)
    return (
      picker +
      '<div class="owpad"><section class="otip"><h3>存档预览</h3><p>' +
      esc(
        s.error ||
          (!options ? '未找到已初始化的本地存档。请先在游戏中创建账号。' : '选择存档查看进度和离线选项。'),
      ) +
      '</p></section></div>'
    );
  if (!draftOptions) draftOptions = structuredClone(p.config);
  const tabs =
    '<div class="tabs station-tabs">' +
    [
      ['overview', '存档概览'],
      ['options', '离线选项'],
      ['ground', '陆战 AI'],
      ['vehicles', '载具查询'],
    ]
      .map(([k, t]) => btn(t, 'local-tab:' + k, k === localTab ? 'active' : ''))
      .join('') +
    '</div>';
  let body = '';
  if (localTab === 'overview') {
    body =
      '<section class="ogroup">' +
      head('save', esc(p.slot)) +
      [
        ['已拥有', p.owned.length + ' 辆'],
        ['战斗 / 胜场', p.battles + ' / ' + p.wins],
        ['银狮', p.silver],
        ['金鹰', p.gold],
        ['存档修订号', p.revision],
      ]
        .map(([k, v]) => row(k, '<b>' + esc(String(v)) + '</b>'))
        .join('') +
      '</section>' +
      '<section class="otip"><h3>首测只读</h3><p>暂不支持修改存档或添加载具。</p></section>';
  } else if (localTab === 'vehicles') {
    const limited = (s.vehicles || []).filter((x) => x.special);
    body =
      '<div class="vehicle-search"><input id="unit-search" maxlength="80" placeholder="按中文名、型号或国家搜索" value="' +
      esc(vehicleFilter) +
      '">' +
      '</div>' +
      '<div class="limited"><div><b>' +
      limitedTitle +
      '</b><small>' +
      (s.vehicles ? limited.length + ' 款 · 本地市场未收录' : '正在读取…') +
      '</small></div>' +
      '</div><div id="unit-results"></div>';
  } else body = localSettings();
  return picker + tabs + '<div class="owpad station-body">' + body + '</div>';
}
function localSettings() {
  const d = draftOptions;
  function entry(title, obj, k, range, prefix = '') {
    const v = obj[k],
      attr = ' data-local="' + prefix + k + '" disabled';
    const ctl =
      typeof v === 'boolean'
        ? '<input type="checkbox"' + attr + (v ? ' checked' : '') + '>'
        : Array.isArray(range[0])
          ? '<select' +
            attr +
            '>' +
            range
              .map(
                ([x, y]) => '<option value="' + x + '" ' + (x === v ? 'selected' : '') + '>' + y + '</option>',
              )
              .join('') +
            '</select>'
          : '<input type="number" min="' + range[0] + '" max="' + range[1] + '" value="' + v + '"' + attr + '>';
    return row(title, ctl);
  }
  const save = '';
  if (localTab === 'options')
    return (
      '<section class="ogroup">' +
      head('sliders', '账号离线选项') +
      entry('收益倍率（1–100）', d, 'rewardMultiplier', [1, 100]) +
      entry('随机阵营', d, 'randomFactions') +
      entry('允许内战', d, 'allowCivilWar') +
      entry('内战概率（%）', d, 'civilWarChance', [0, 100]) +
      entry('空战 AI 拟真', d, 'airAiRealistic') +
      '</section><p>允许内战会同时启用随机阵营。匹配规则、AI 聊天与其他选项仍可在游戏内调整。</p>' +
      save
    );
  const cfg = d.groundAiConfig,
    side = cfg.independentSides ? selectedSide : 'enemy',
    obj = cfg[side],
    base = 'groundAiConfig.' + side + '.';
  const presets = [
    ['basic', '全员简单'],
    ['standard', '全员标准'],
    ['hard', '全员困难'],
    ['nightmare', '全员噩梦'],
    ['balanced', '自然混合'],
    ['intense', '高强对抗'],
    ['custom', '自定权重'],
  ];
  return (
    '<section class="ogroup">' +
    head('sliders', '陆战 AI') +
    entry('敌我分开设置', cfg, 'independentSides', null, 'groundAiConfig.') +
    (cfg.independentSides
      ? row(
          '当前阵营',
          '<div class="actions">' +
            localButton('敌军', 'side:enemy', side === 'enemy') +
            localButton('友军', 'side:ally', side === 'ally') +
            '</div>',
        )
      : '') +
    entry('难度分布', obj, 'preset', presets, base) +
    (obj.preset === 'custom'
      ? ['basic', 'standard', 'hard', 'nightmare']
          .map((k, i) =>
            entry(['简单', '标准', '困难', '噩梦'][i] + '权重', obj.weights, k, [0, 100], base + 'weights.'),
          )
          .join('')
      : '') +
    [
      ['反应（%）', 'reactionPct', 30, 300],
      ['精度（%）', 'accuracyPct', 20, 150],
      ['炮塔（%）', 'turretPct', 50, 150],
      ['感知（%）', 'awarenessPct', 30, 150],
      ['防空上限', 'spaaCap', -1, 16],
      ['直升机上限', 'heliCap', -1, 16],
      ['固定翼上限', 'fixedWingCap', -1, 16],
    ]
      .map(([title, k, l, h]) => entry(title, obj, k, [l, h], base))
      .join('') +
    entry('噩梦全图感知', obj, 'nightmareOmniscient', null, base) +
    '</section><p>兵种上限　-1 自动 · 0 禁用</p>' +
    save
  );
}
function drawVehicles() {
  const el = $('#unit-results');
  if (!el) return;
  const s = station();
  if (!s.vehicles) {
    el.innerHTML = localButton('加载载具目录', 'vehicles');
    return;
  }
  const owned = new Set(s.profile.owned),
    query = vehicleFilter.toLowerCase().replace(/[\s\u200b-]/g, '');
  const list = s.vehicles
    .filter((v) =>
      [v.name, v.id, v.country, v.group]
        .join(' ')
        .toLowerCase()
        .replace(/[\s\u200b-]/g, '')
        .includes(query),
    )
    .sort((a, b) => Number(owned.has(a.id)) - Number(owned.has(b.id)));
  el.innerHTML =
    '<p>匹配 ' +
    list.length +
    ' 项 · 最多显示前 120 项</p>' +
    list
      .slice(0, 120)
      .map(
        (v) =>
          '<label class="unit-item"><span><b>' +
          esc(v.name) +
          '</b><small>' +
          esc(v.id + ' · ' + v.country + ' · ' + v.group) +
          '</small></span><span>' +
          (owned.has(v.id) ? '已拥有' : v.special ? '已移出研发' : 'BR ' + esc(String(v.br))) +
          '</span></label>',
      )
      .join('');
}
function localClick(key) {
  if (!key.startsWith('local-')) return false;
  const [op, id] = key.slice(6).split(':'),
    p = station().profile;
  if (op === 'logo' || op === 'notice') {
    const current = op === 'logo' ? station().skip : station().notice;
    if (typeof current === 'boolean' && !locked()) post('quick-' + op, { on: !current });
  } else if (op === 'tab') {
    localTab = id;
    render();
    if (id === 'vehicles' && !station().vehicles) post('st-vehicles');
  } else if (op === 'reset') {
    draftOptions = null;
    render();
  } else if (op === 'side') {
    selectedSide = id;
    render();
  } else if (op === 'refresh') {
    draftOptions = null;
    post(p ? 'st-load' : 'st-refresh', { id: p?.slot });
  } else show('首测只读');
  return true;
}
document.addEventListener('change', (e) => {
  const el = e.target;
  if (el.id === 'slot-choice' && el.value !== '') {
    post('st-load', { id: station().slots[Number(el.value)].slot });
    return;
  }
});
document.addEventListener('input', (e) => {
  if (e.target.id === 'unit-search') {
    vehicleFilter = e.target.value;
    drawVehicles();
  }
});
