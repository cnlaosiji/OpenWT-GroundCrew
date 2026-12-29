// SPDX-License-Identifier: GPL-3.0-only
// This reader only accepts the static chapter collection embedded by the build.
const hbTags = new Set(
  'H1 H2 H3 H4 H5 P UL OL LI STRONG EM B I CODE PRE TABLE THEAD TBODY TR TH TD BR HR BLOCKQUOTE'.split(' '),
);
function handbookFragment(html) {
  const source = document.createElement('template');
  source.innerHTML = html;
  const output = document.createDocumentFragment();
  function addChildren(parent, target) {
    for (const node of parent.childNodes) {
      if (node.nodeType === Node.TEXT_NODE) {
        target.append(document.createTextNode(node.data));
        continue;
      }
      if (
        node.nodeType !== Node.ELEMENT_NODE ||
        ['SCRIPT', 'STYLE', 'IFRAME', 'OBJECT', 'SVG', 'MATH', 'TEMPLATE'].includes(node.tagName)
      )
        continue;
      if (!hbTags.has(node.tagName)) {
        addChildren(node, target);
        continue;
      }
      const el = document.createElement(node.tagName.toLowerCase());
      addChildren(node, el);
      target.append(el);
    }
  }
  addChildren(source.content, output);
  return output;
}
function guideNotice(text) {
  const status = dlg.querySelector('.hb-status');
  if (status) status.textContent = text;
}
function authorGuide() {
  const chapters = handbookData.chapters;
  const nav = chapters
    .map((c, i) =>
      btn(
        '<span>' + String(i + 1).padStart(2, '0') + '</span>' + esc(c.title),
        'guide-chapter:' + i,
        'hb-item',
      ),
    )
    .join('');
  pop(
    '模组创建贴士',
    '<section class="hb"><div class="hb-nav"><div class="hb-name">Vibe Coding<small>离线手册 · v' +
      esc(handbookData.version) +
      '</small></div>' +
      '<div class="hb-chapters">' +
      nav +
      '</div>' +
      btn('旧版单包检查', 'guide-check', 'hb-tool') +
      '</div>' +
      '<article class="hb-page" tabindex="0" aria-label="手册正文"></article></section>',
    '<span class="hb-status" role="status"></span>' +
      btn('GitHub 手册 ' + ic('away'), 'guide-site') +
      btn(ic('down') + '导出开发套件', 'guide-export', 'btn red') +
      btn('返回', 'close'),
  );
  guideChapter(0);
}
function guideChapter(index) {
  const page = dlg.querySelector('.hb-page');
  if (!page) return;
  const chapter = handbookData.chapters[index];
  if (index !== -1 && !chapter) return;
  guideNotice('');
  for (const [i, button] of dlg.querySelectorAll('.hb-item').entries())
    button.setAttribute('aria-current', i === index ? 'page' : 'false');
  dlg.querySelector('.hb-tool').setAttribute('aria-current', index === -1 ? 'page' : 'false');
  if (index === -1) {
    page.innerHTML =
      '<h2>旧版单包检查</h2><p>仅用于旧版单包的 mod.json。作者合集通过 <code>plan.json</code> 发布，无需在原生 <code>mod.json</code> 中填写 <code>github</code>。</p><textarea aria-label="模组配置" spellcheck="false"></textarea><div class="hb-check-row">' +
      btn('复制示例', 'guide-example') +
      btn('检查格式', 'guide-validate', 'btn red') +
      '</div><p class="hb-check-result" role="status"></p>';
    page.querySelector('textarea').value = JSON.stringify(template, null, 2);
  } else {
    page.replaceChildren(handbookFragment(chapter.html));
    if (!page.querySelector('h1,h2')) {
      const title = document.createElement('h2');
      title.textContent = chapter.title;
      page.prepend(title);
    }
    for (const pre of page.querySelectorAll('pre')) {
      const panel = document.createElement('section');
      panel.className = 'hb-code';
      const copy = document.createElement('button');
      copy.type = 'button';
      copy.dataset.action = 'guide-code';
      copy.textContent = '复制';
      copy.className = 'hb-copy';
      pre.replaceWith(panel);
      panel.append(copy, pre);
    }
    for (const table of page.querySelectorAll('table')) {
      const wrap = document.createElement('div');
      wrap.className = 'hb-table';
      table.replaceWith(wrap);
      wrap.append(table);
    }
  }
  page.scrollTop = 0;
  page.scrollLeft = 0;
}
async function guideCopy(element, button) {
  if (!element) return;
  const input = element.tagName === 'TEXTAREA';
  const text = input ? element.value : element.textContent;
  try {
    await navigator.clipboard.writeText(text);
    if (!button.isConnected) return;
    guideNotice('已复制');
    const normal = button.dataset.action === 'guide-example' ? '复制示例' : '复制';
    button.textContent = '已复制';
    setTimeout(() => {
      button.textContent = normal;
    }, 1500);
  } catch {
    if (!element.isConnected) return;
    if (input) element.select();
    else {
      const range = document.createRange();
      range.selectNodeContents(element);
      const selection = getSelection();
      selection.removeAllRanges();
      selection.addRange(range);
    }
    guideNotice('已选中，请按 Ctrl+C');
  }
}
function guideClick(key, button) {
  if (!key.startsWith('guide-')) return false;
  if (!dlg.open || !dlg.querySelector('.hb') || busy) return true;
  const [cmd, index] = key.split(':');
  if (cmd === 'guide-chapter') guideChapter(Number(index));
  else if (cmd === 'guide-check') guideChapter(-1);
  else if (cmd === 'guide-code')
    guideCopy(
      button.closest('.hb-code')?.querySelector('pre > code') ||
        button.closest('.hb-code')?.querySelector('pre'),
      button,
    );
  else if (cmd === 'guide-example') guideCopy(dlg.querySelector('textarea'), button);
  else if (cmd === 'guide-validate')
    dlg.querySelector('.hb-check-result').textContent = verifyAuthor(dlg.querySelector('textarea').value);
  else if (cmd === 'guide-site') post('guide-site');
  else if (cmd === 'guide-export') post('guide-export');
  return true;
}
