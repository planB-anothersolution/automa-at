// 専用Chromeのページに入れる部品。ページ側の変数とは混ざらない「隔離ワールド」で動く。
// strong(): 強いXPath/CSSを作る（その要素1つだけに当たると確かめたものだけ残す）
// find():   手がかりから要素を探す
(function () {
  if (window.__at) return;
  const D = document;
  const xs = (x, c) => { const r = D.evaluate(x, c || D, null, 7, null), a = []; for (let i = 0; i < r.snapshotLength; i++) a.push(r.snapshotItem(i)); return a; };
  const T = e => D.evaluate('normalize-space(.)', e, null, 2, null).stringValue; // XPathと同じ空白の扱い
  const q = s => !s.includes('"') ? '"' + s + '"' : !s.includes("'") ? "'" + s + "'" : 'concat(' + s.split('"').map(p => '"' + p + '"').join(",'\"',") + ')';
  const eq = s => 'normalize-space(.)=' + q(s);
  const esc = s => s.replace(/\\/g, '\\\\').replace(/"/g, '\\"');
  // 開くたびに変わりそうな値は手がかりにしない
  const auto = s => !s || s.length > 60 || /\d{4,}|[0-9a-f]{8}|^:|:r?\w+:$|^(ember|react|radix|mui|headlessui|ext-gen|yui|gwt|j_idt)|[_-][a-zA-Z]*\d+[a-zA-Z]+\w*$/i.test(s);
  const short = (s, n) => s && s.length <= (n || 40);
  const CTRL = 'a,button,input,select,textarea,summary,label,option,[role=button],[role=link],[role=tab],[role=menuitem],[role=checkbox],[role=radio],[role=option],[role=switch],[contenteditable=""],[contenteditable=true]';

  function visible(e) { if (!e.getClientRects().length) return false; const s = getComputedStyle(e); return s.visibility !== 'hidden' && s.visibility !== 'collapse'; }
  function labelOf(e) {
    const l = e.labels && e.labels[0]; return l ? T(l) : '';
  }
  /** 表の中なら「価格_悪い」のように、行と列の見出しを名前にする */
  function cellName(e) {
    const c = e.closest('td,th'), r = c && c.parentElement, t = r && r.closest('table'); if (!t) return '';
    const h = [...r.children].map(x => x === c ? '' : T(x)).find(x => short(x, 20) && x) || '', i = [...r.children].indexOf(c);
    let k = ''; for (const q of [...t.rows].slice(0, 4)) { if (q === r) break; const x = q.children[i] && T(q.children[i]); if (x && short(x, 20)) { k = x; break; } }
    return h && k ? h + '_' + k : h;
  }
  function nameOf(e) {
    return e.getAttribute('aria-label') || labelOf(e) || (/^(input|select|textarea)$/.test(e.localName) ? '' : T(e).length <= 40 ? T(e) : '') || e.getAttribute('placeholder') || e.getAttribute('title') || e.getAttribute('alt') || (/^(submit|button|reset)$/.test(e.type || '') ? e.value : '') || cellName(e) || (auto(e.getAttribute('name')) ? '' : e.getAttribute('name')) || '';
  }
  /** 押した点から、意味のある部品（ボタンやリンク）まで上がる */
  function part(n) {
    while (n && (n.nodeType !== 1 || n.namespaceURI !== 'http://www.w3.org/1999/xhtml')) n = n.parentNode || n.host;
    if (!n) return null;
    return n.closest(CTRL) || n;
  }

  function strong(el) {
    const out = [], tag = el.localName, isIn = tag === 'input', type = isIn ? el.getAttribute('type') : null;
    function add(rank, by, v, why) {
      if (out.some(o => o.value === v)) return;
      let a; try { a = by === 'css' ? [...D.querySelectorAll(v)] : xs(v); } catch (e) { return; }
      if (a.length === 1 && a[0] === el) out.push({ rank, by, value: v, why }); // 一意で、本人であること
    }
    const attr = (rank, n, why, extra) => {
      const v = el.getAttribute(n); if (!v || v.length > 200) return;
      add(rank, 'xpath', '//' + tag + '[@' + n + '=' + q(v) + (extra ? ' and @' + extra + '=' + q(el.getAttribute(extra)) : '') + ']', why);
      add(rank + 0.5, 'css', tag + '[' + n + '="' + esc(v) + '"]' + (extra ? '[' + extra + '="' + esc(el.getAttribute(extra)) + '"]' : ''), why);
    };
    if (el.id && !auto(el.id)) attr(1, 'id', 'id');
    for (const n of ['data-testid', 'data-test', 'data-test-id', 'data-cy', 'data-qa']) if (!auto(el.getAttribute(n))) attr(2, n, 'テスト用の目印');
    if (/^(input|select|textarea|button)$/.test(tag) && !auto(el.getAttribute('name'))) {
      attr(3, 'name', 'name属性'); if (/^(radio|checkbox|submit|button)$/.test(type || '') && el.getAttribute('value')) attr(3, 'name', 'name属性と値', 'value');
    }
    const lab = labelOf(el);
    if (short(lab) && lab) {
      const l = el.labels[0], self = tag + (type ? '[@type=' + q(type) + ']' : '');
      if (l.htmlFor) add(4, 'xpath', '//' + tag + '[@id=//label[' + eq(lab) + ']/@for]', 'ラベル「' + lab + '」');
      if (l.contains(el)) add(4, 'xpath', '//label[' + eq(lab) + ']//' + self, 'ラベル「' + lab + '」');
    }
    const txt = /^(input|select|textarea)$/.test(tag) ? '' : T(el), hasNum = /\d/.test(txt);
    if (txt && short(txt)) add(hasNum ? 9 : 5, 'xpath', '//' + tag + '[' + eq(txt) + ']', '文字「' + txt + '」');
    const href = el.getAttribute('href');
    if (href && !/^(#|javascript:)/i.test(href) && !/[?&][^=]*=[^&]{30,}/.test(href)) attr(5.2, 'href', 'リンク先');
    for (const [n, w] of [['aria-label', '読み上げ名'], ['placeholder', '入力例'], ['title', '説明'], ['alt', '画像の説明']]) { const v = el.getAttribute(n); if (v && short(v, 60)) attr(/\d/.test(v) ? 9 : 5.4, n, w); }
    if (isIn && /^(submit|button|reset)$/.test(type || '') && el.getAttribute('value')) attr(5.4, 'value', 'ボタンの文字');

    // 「どの行・どの項目の」で決める。自分自身の書き方は、具体的なものから
    const selfs = [];
    if (txt && short(txt) && !hasNum) selfs.push(tag + '[' + eq(txt) + ']');
    if (type) selfs.push(tag + '[@type=' + q(type) + ']');
    selfs.push(tag);
    const cell = el.closest('td,th'), tr = cell && cell.parentElement, table = tr && tr.closest('table');
    if (table) {
      const cells = [...tr.children], ci = cells.indexOf(cell), kids = el === cell ? [''] : selfs.map(s => '//' + s);
      const heads = cells.map((c, i) => [c, i, T(c)]).filter(c => c[0] !== cell && c[2] && short(c[2]) && !c[0].querySelector('input,select,textarea,button')).sort((a, b) => (a[0].localName === 'th' ? 0 : 1) - (b[0].localName === 'th' ? 0 : 1) || a[1] - b[1]).slice(0, 3);
      const cols = []; for (const r of [...table.rows].slice(0, 4)) { if (r === tr) break; const c = r.children[ci]; const t = c && T(c); if (t && short(t)) cols.push(t); }
      const ncol = cells.slice(0, ci + 1).filter(c => c.localName === cell.localName).length;
      for (const [hc, hi, h] of heads) for (const rowp of ['*[' + eq(h) + ']', '*[' + (hi + 1) + '][' + eq(h) + ']']) {
        for (const k of kids) {
          for (const c of cols) add(6, 'xpath', '//table[.//tr/*[' + eq(c) + ']]//tr[' + rowp + ']/*[position()=count(ancestor::table[1]//tr/*[' + eq(c) + ']/preceding-sibling::*)+1]' + k, '表の「' + h + '」行 ×「' + c + '」列');
          if (!cols.length) add(6.5, 'xpath', '//tr[' + rowp + ']/' + cell.localName + '[' + ncol + ']' + k, '表の「' + h + '」行の' + ncol + '列目');
        }
      }
    }
    const dd = el.closest('dd'); if (dd) { let dt = dd.previousElementSibling; while (dt && dt.localName !== 'dt') dt = dt.previousElementSibling; const h = dt && T(dt); if (h && short(h)) for (const s of selfs) add(6, 'xpath', '//dt[' + eq(h) + ']/following-sibling::dd[1]//' + s, '項目「' + h + '」'); }
    const pl = el.previousElementSibling; if (pl && /^(label|span|b|strong)$/.test(pl.localName)) { const t = T(pl); if (t && short(t)) for (const s of selfs) if (!s.includes('normalize')) add(6.8, 'xpath', '//' + pl.localName + '[' + eq(t) + ']/following-sibling::' + s + '[1]', '「' + t + '」のすぐ右'); }
    // 一覧の1件やカード：その中にある固有の文字で決める
    let box = el.parentElement, level = 0;
    while (box && level < 6 && out.length < 12) {
      if (/^(tr|li|article|section|fieldset|form|dialog|details)$/.test(box.localName) || box.getAttribute('role') === 'row' || box.getAttribute('role') === 'dialog') {
        level++; let n = 0;
        for (const leaf of box.querySelectorAll('h1,h2,h3,h4,h5,h6,legend,caption,strong,b,a,span,td,th,p,div,label')) {
          if (leaf.contains(el) || el.contains(leaf) || (leaf.children.length && !/^(h\d|legend|td|th|a|label)$/.test(leaf.localName))) continue;
          const t = T(leaf); if (!t || !short(t, 30)) continue; if (++n > 12) break;
          const role = box.getAttribute('role'), b = box.localName + (box.localName === 'div' && role ? '[@role=' + q(role) + ']' : '');
          for (const s of selfs) add((/^(h\d|legend|caption|th)$/.test(leaf.localName) ? 7 : 7.5) + level / 10 + (/\d/.test(t) ? 1 : 0), 'xpath', '//' + b + '[.//' + leaf.localName + '[' + eq(t) + ']]//' + s, '「' + t + '」のある' + (box.localName === 'tr' ? '行' : 'まとまり') + 'の中');
        }
      }
      box = box.parentElement;
    }
    const cls = [...el.classList].filter(c => !auto(c) && !/\d/.test(c) && !/^(active|selected|hover|focus|open|show|is-|has-)/.test(c)).slice(0, 3);
    if (cls.length) add(10, 'css', tag + cls.map(c => '.' + CSS.escape(c)).join(''), 'class');
    // 種類がかたよらないよう、同じ理由・同じ書き方のものは1つだけ
    const seen = {}; return out.sort((a, b) => a.rank - b.rank).filter(o => (seen[o.by + o.why] = (seen[o.by + o.why] || 0) + 1) <= 1).slice(0, 6).map(o => ({ by: o.by, value: o.value, why: o.why }));
  }

  function hits(f) { try { return f.by === 'css' ? [...D.querySelectorAll(f.value)] : xs(f.value).filter(n => n.nodeType === 1); } catch (e) { return null; } }
  /** 上から順に試し、1つに決まればそれを返す。複数当たるときは、ほかの手がかりと重なるものに絞る */
  function find(list) {
    let many = null, note = ''; const ones = [];
    for (const f of list) {
      let a = hits(f); if (a === null) { note = '書き方が正しくありません: ' + f.value; continue; }
      if (a.length > 1) { const v = a.filter(visible); if (v.length) a = v; }
      if (a.length === 1) ones.push([a[0], f]);
      else if (a.length > 1) { if (!many) many = a; else { const c = many.filter(x => a.includes(x)); if (c.length) many = c; } }
    }
    if (ones.length) {
      const el = ones[0][0]; const other = ones.filter(o => o[0] !== el);
      if (other.length > ones.length - other.length) return { state: 'many', note: '手がかりごとに別の要素を指しています' };
      if (!visible(el)) return { state: 'none', note: '要素はありますが、表示されていません' };
      return { state: 'one', el, used: ones[0][1].why + '  ' + ones[0][1].value };
    }
    if (many && many.length === 1) return visible(many[0]) ? { state: 'one', el: many[0], used: '複数の手がかりの重なり' } : { state: 'none', note: '要素はありますが、表示されていません' };
    if (many) return { state: 'many', note: many.length + ' 個の要素が当てはまります' };
    return { state: 'none', note: note || '当てはまる要素がありません' };
  }
  const describe = el => ({ url: location.href.split('#')[0], top: window === window.top, name: nameOf(el).slice(0, 60), tag: el.localName, find: el.getRootNode() === D ? strong(el) : [] });

  window.__at = {
    strong, find, part, describe,
    count: f => { const a = hits(f); return a ? a.length : -1; },
    /** 要素の中心（dx,dyだけずらす）に、本当にその要素が見えているか */
    ready(el, dx, dy) {
      if (el.disabled) return 'まだ押せない状態です（無効）';
      const r = el.getBoundingClientRect(), t = D.elementFromPoint(r.left + r.width / 2 + dx, r.top + r.height / 2 + dy);
      return !t || t === el || el.contains(t) || t.contains(el) || dx || dy ? '' : '別の要素に覆われています';
    },
    select(el, text) {
      const o = [...el.options].filter(o => T(o) === text); if (o.length !== 1) return o.length ? '同じ選択肢が複数あります' : '選択肢「' + text + '」がありません';
      el.selectedIndex = o[0].index; el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true })); return '';
    },
    mark(el, ms) { const o = el.style.outline; el.style.outline = '4px solid red'; setTimeout(() => el.style.outline = o, ms); }
  };
  const send = m => { if (window.__automaSend) window.__automaSend(JSON.stringify(m)); };
  addEventListener('mousedown', e => { if (!e.isTrusted) return; const el = part(e.composedPath()[0]); if (el) send({ k: 'down', button: e.button, info: describe(el), text: el.localName === 'select' && el.selectedOptions.length === 1 ? T(el.selectedOptions[0]) : '' }); }, true);
  addEventListener('change', e => { const el = e.target; if (e.isTrusted && el.localName === 'select' && el.selectedOptions.length === 1) send({ k: 'select', text: T(el.selectedOptions[0]), info: describe(el) }); }, true);
})();
