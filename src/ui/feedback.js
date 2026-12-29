paths.report = 'M4 3h16a1 1 0 0 1 1 1v12a1 1 0 0 1-1 1H10l-6 4v-4H3V4zM12 7v3m0 3v.1';
const issueKinds = { launcher: '启动器', patch: '游戏版本补丁', gameplay: '模组和游戏' };
let feedbackToken = '',
  feedbackId = '';
function feedbackClick(key) {
  if (!key.startsWith('report-')) return false;
  const [command, number] = key.split(':');
  if (command === 'report-copy' || command === 'report-open') {
    if (feedbackToken)
      post(command === 'report-copy' ? 'feedback-copy' : 'feedback-open', { id: feedbackToken });
    return true;
  }
  let kind = command.slice(7);
  if (command === 'report-row') {
    const row = data.open.center.rows[Number(number)];
    kind = row.patch ? 'patch' : 'gameplay';
    feedbackId = row.id;
  } else if (command === 'report-local') {
    kind = 'gameplay';
    feedbackId = nativeMods()[Number(number)]?.id;
  } else if (command === 'report-wop') {
    kind = 'gameplay';
    feedbackId = current()?.id;
  } else if (!dlg.querySelector('.feedback')) feedbackId = '';
  if (!Object.hasOwn(issueKinds, kind)) return true;
  feedbackToken = '';
  post('feedback-preview', { id: kind, value: feedbackId || '' });
  return true;
}
function feedbackMessage(d) {
  if (d.type === 'feedback-result') {
    const label = dlg.querySelector('.feedback-hint');
    if (label) label.textContent = d.message;
    return true;
  }
  if (d.type !== 'feedback') return false;
  feedbackToken = d.token;
  const field = (name, x) => (x ? '<dt>' + name + '</dt><dd>' + esc(x) + '</dd>' : '');
  pop(
    '反馈问题',
    '<section class="feedback"><div class="fb-tabs">' +
      Object.entries(issueKinds)
        .map(([k, v]) => btn(v, 'report-' + k, k === d.kind ? 'active' : ''))
        .join('') +
      '</div><h4>将预填到 GitHub 的信息</h4><dl>' +
      field('版本信息', d.environment) +
      field(d.kind === 'patch' ? '补丁' : '模组', d.package) +
      field('本体构建', d.build) +
      '</dl><div class="fb-note">' +
      ic('shield') +
      '<div>只传递上方信息，不上传日志、路径或账号。<br>GitHub 问题公开可见，请隐去个人信息，核对后自行提交。</div></div>' +
      '<small class="feedback-hint">github.com / cnlaosiji / OpenWT-GroundCrew / Issues</small></section>',
    btn('复制版本信息', 'report-copy', 'btn') + btn('打开 GitHub 表单 ↗', 'report-open', 'btn red'),
  );
  return true;
}
dlg.addEventListener('close', () => {
  if (feedbackToken) {
    feedbackToken = feedbackId = '';
    post('feedback-close');
  }
});
