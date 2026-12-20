// Swiftlet: translate pages, selected text and pictures to English.
// Runs in every web page (top frame only). It finds the page's text and asks Swiftlet to translate it;
// Swiftlet does the network part, so a site's own security rules can't block it. All of its own
// buttons and bubbles live in a closed shadow root, so the page's styles can't change them.
(function () {
  if (window.top !== window || window.__swTr) return;
  // Windows Swiftlet listens on chrome.webview; Android Swiftlet adds a SwiftletAndroid bridge
  function post(o) {
    try {
      if (window.SwiftletAndroid && window.SwiftletAndroid.post) window.SwiftletAndroid.post(JSON.stringify(o));
      else window.chrome.webview.postMessage(o);
    } catch (e) { }
  }
  var T = window.__swTr = {};

  // ------------------------------------------------------------------ remember what was right-clicked
  var ctxEl = null;
  document.addEventListener('contextmenu', function (e) { ctxEl = e.target; }, true);

  // ------------------------------------------------------------------ Swiftlet's own UI layer
  var CSS = [
    ':host{all:initial}',
    '*{box-sizing:border-box;font-family:"Segoe UI",system-ui,sans-serif}',
    '.card{background:#fff;color:#1f1f1f;border-radius:12px;box-shadow:0 8px 28px rgba(0,0,0,.22),0 0 0 1px rgba(0,0,0,.06);font-size:13px;line-height:1.45}',
    '.toast{position:fixed;right:18px;bottom:18px;display:flex;gap:6px;align-items:center;padding:8px 8px 8px 14px;max-width:460px;pointer-events:auto}',
    '.toast .msg{flex:1;padding-right:6px}',
    '.btn{all:unset;cursor:pointer;color:#0b57d0;font-weight:600;font-size:12.5px;padding:5px 9px;border-radius:8px;white-space:nowrap;font-family:"Segoe UI",system-ui,sans-serif}',
    '.btn:hover{background:#e8f0fe}',
    '.x{all:unset;cursor:pointer;color:#5f6368;width:24px;height:24px;line-height:24px;text-align:center;border-radius:7px;font-size:15px;font-family:"Segoe UI",system-ui,sans-serif}',
    '.x:hover{background:#eceef1}',
    '.spin{width:14px;height:14px;border:2px solid #c7d7f7;border-top-color:#0b57d0;border-radius:50%;animation:r .8s linear infinite;flex:none}',
    '@keyframes r{to{transform:rotate(360deg)}}',
    '.bubble{position:absolute;width:380px;max-width:calc(100vw - 24px);pointer-events:auto}',
    '.bhead{display:flex;align-items:center;gap:4px;padding:6px 6px 4px 14px;color:#5f6368;font-size:12px}',
    '.bhead .t{flex:1}',
    '.bbody{padding:2px 14px 12px;white-space:pre-wrap;max-height:300px;overflow:auto;font-size:14px;user-select:text;-webkit-user-select:text}',
    '.src{color:#5f6368;font-size:12px;padding:0 14px 10px;max-height:80px;overflow:hidden;white-space:pre-wrap}',
    '.shade{position:fixed;inset:0;background:rgba(0,0,0,.28);cursor:crosshair;pointer-events:auto}',
    '.sel{position:fixed;border:2px solid #1a73e8;background:rgba(255,255,255,.12);box-shadow:0 0 0 1px rgba(255,255,255,.7)}',
    '.hint{position:fixed;left:50%;top:16px;transform:translateX(-50%);padding:8px 14px;pointer-events:none}',
    '.ocr{position:absolute;pointer-events:none}',
    '.ocr.busy{outline:2px dashed #1a73e8;background:rgba(26,115,232,.08)}',
    '.line{position:absolute;background:rgba(255,255,255,.95);color:#111;white-space:nowrap;overflow:visible;padding:0 2px;border-radius:2px;line-height:1.1;pointer-events:auto;user-select:text;-webkit-user-select:text;font-family:"Segoe UI",system-ui,sans-serif}',
    '.ocr.orig .line{display:none}',
    '.bar{position:absolute;left:0;display:flex;align-items:center;gap:2px;padding:3px 3px 3px 10px;pointer-events:auto;white-space:nowrap;font-size:12px;color:#5f6368}',
    '@media (prefers-color-scheme: dark){',
    ' .card{background:#2b2c2f;color:#e8eaed;box-shadow:0 8px 28px rgba(0,0,0,.5),0 0 0 1px rgba(255,255,255,.08)}',
    ' .btn{color:#a8c7fa}.btn:hover{background:#3c4043}.x{color:#bdc1c6}.x:hover{background:#3c4043}',
    ' .bhead,.src,.bar{color:#bdc1c6}',
    '}'
  ].join('\n');

  var host = null, shadow = null;
  function root() {
    if (host && host.isConnected) return shadow;
    host = document.createElement('swiftlet-ui');
    host.style.cssText = 'all:initial;position:absolute;left:0;top:0;width:0;height:0;z-index:2147483647;pointer-events:none;display:block;';
    shadow = host.attachShadow({ mode: 'closed' });
    var st = document.createElement('style');
    st.textContent = CSS;
    shadow.appendChild(st);
    document.documentElement.appendChild(host);
    return shadow;
  }
  function el(tag, cls, text) {
    var e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text != null) e.textContent = text;
    return e;
  }
  function button(label, fn, cls) {
    var b = el('button', cls || 'btn', label);
    b.addEventListener('click', function (e) { e.preventDefault(); e.stopPropagation(); fn(); });
    return b;
  }
  T.hideUi = function (hide) { if (host) host.style.visibility = hide ? 'hidden' : ''; };

  // ------------------------------------------------------------------ toast (bottom right)
  var toastEl = null, toastTimer = 0;
  function toast(msg, actions, busy, ms) {
    var r = root();
    if (toastEl) toastEl.remove();
    clearTimeout(toastTimer);
    toastEl = el('div', 'card toast');
    if (busy) toastEl.appendChild(el('div', 'spin'));
    toastEl.appendChild(el('div', 'msg', msg));
    (actions || []).forEach(function (a) { toastEl.appendChild(button(a[0], a[1])); });
    toastEl.appendChild(button('\u2715', hideToast, 'x'));
    r.appendChild(toastEl);
    if (ms) toastTimer = setTimeout(hideToast, ms);
  }
  function hideToast() { clearTimeout(toastTimer); if (toastEl) { toastEl.remove(); toastEl = null; } }
  T.toast = function (msg, ms) { toast(msg, null, false, ms || 7000); };

  // ------------------------------------------------------------------ whole-page translation
  var LETTER = /\p{L}/u;
  var SKIP = /^(SCRIPT|STYLE|NOSCRIPT|CODE|PRE|TEXTAREA|INPUT|SELECT|OPTION|SVG|MATH|KBD|SAMP|VAR|CANVAS|IFRAME|TEMPLATE|SWIFTLET-UI|OBJECT|EMBED)$/i;
  var active = false, orig = new Map(), done = new WeakMap(), tries = new WeakMap();
  var titleOrig = null, titleDone = null;
  var queue = [], inflight = {}, running = 0, nextId = 1, changed = 0, failedMsg = null;
  var lang = '', langName = '', detectId = 0;
  var dispCache = new WeakMap(), mo = null, moTimer = 0, pending = [];

  function display(e) {
    var d = dispCache.get(e);
    if (d === undefined) { try { d = getComputedStyle(e).display; } catch (x) { d = 'block'; } dispCache.set(e, d); }
    return d;
  }
  function rejected(e) {
    if (SKIP.test(e.nodeName)) return true;
    if (e.getAttribute) {
      if (e.getAttribute('translate') === 'no') return true;
      var c = e.classList;
      if (c && (c.contains('notranslate') || c.contains('material-icons') || c.contains('material-symbols-outlined'))) return true;
      if (e.getAttribute('contenteditable') === 'true' || e.getAttribute('contenteditable') === '') return true;
    }
    return false;
  }
  function insideRejected(n) {
    for (var e = n.nodeType === 1 ? n : n.parentElement; e && e !== document.documentElement; e = e.parentElement)
      if (rejected(e)) return true;
    return false;
  }
  function wanted(n) {
    var v = n.nodeValue;
    if (!v || v.length > 20000 || !LETTER.test(v)) return false;
    if (done.get(n) === v) return false;               // already our translation
    if ((tries.get(n) || 0) >= 3) return false;          // the page keeps putting its own text back
    return true;
  }
  function textNodesIn(rootNode, out) {
    if (rootNode.nodeType === 3) { if (wanted(rootNode)) out.push(rootNode); return; }
    if (rootNode.nodeType !== 1 || rejected(rootNode)) return;
    var w = document.createTreeWalker(rootNode, NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT, {
      acceptNode: function (n) {
        if (n.nodeType === 1) return rejected(n) ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_SKIP;
        return wanted(n) ? NodeFilter.FILTER_ACCEPT : NodeFilter.FILTER_SKIP;
      }
    });
    for (var n = w.nextNode(); n; n = w.nextNode()) out.push(n);
  }
  function blockOf(n) {
    for (var e = n.parentElement; e && e !== document.body; e = e.parentElement) {
      var d = display(e);
      if (d !== 'inline' && d !== 'contents') return e;
    }
    return document.body;
  }
  function esc(s) { return s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;'); }

  // A unit is one block's worth of text (a paragraph, a button, a list item...). Its text nodes are sent
  // together as <b id=N>…</b> pieces so the translation keeps the sentence whole, and each piece goes
  // back into its own node (so links, bold words and the page's scripts keep working).
  function makeUnits(nodes) {
    var byBlock = new Map(), order = [];
    nodes.forEach(function (n) {
      var b = blockOf(n), u = byBlock.get(b);
      if (!u || u.nodes.length >= 60 || u.len > 3000) {
        u = { el: b, nodes: [], len: 0 };
        byBlock.set(b, u);
        order.push(u);
      }
      u.nodes.push(n);
      u.len += n.nodeValue.length;
    });
    return order.map(function (u) {
      var parts = [];
      u.segs = u.nodes.map(function (n, i) {
        var v = n.nodeValue, m = /^(\s*)([\s\S]*?)(\s*)$/.exec(v);
        parts.push(m[1] ? ' ' : '', '<b id=' + i + '>', esc(m[2]), '</b>', m[3] ? ' ' : '');
        return { n: n, lead: m[1], trail: m[3], src: v };
      });
      u.html = parts.join('');
      delete u.nodes;
      return u;
    });
  }
  function visibleFirst(units) {
    var h = innerHeight;
    units.forEach(function (u, i) {
      var top = 1e9;
      try { var r = u.el.getBoundingClientRect(); if (r.width || r.height) top = r.top; } catch (e) { }
      u.rank = top >= -50 && top < h + 200 ? i : 100000 + i;
    });
    return units.sort(function (a, b) { return a.rank - b.rank; });
  }
  function pump() {
    while (running < 3 && queue.length) {
      var batch = [], chars = 0;
      while (queue.length && batch.length < 40 && (chars < 4500 || !batch.length)) {
        var u = queue.shift();
        batch.push(u);
        chars += u.html.length;
      }
      var id = nextId++;
      inflight[id] = batch;
      running++;
      post({ cmd: 'tr.req', id: id, items: batch.map(function (u) { return u.html; }) });
    }
    if (!running && !queue.length && active) finished();
  }
  function apply(u, res) {
    var prevSpace = true;
    u.segs.forEach(function (s, i) {
      var t = res ? res[i] : null;
      var n = s.n;
      if (t == null || !n.isConnected || n.nodeValue !== s.src) { prevSpace = /\s$/.test(n.nodeValue || ''); return; }
      var space = /^\s/.test(t);
      t = t.trim();
      var lead = s.lead;
      if (!lead && space && i > 0 && !prevSpace) lead = ' ';
      var v = lead + t + s.trail;
      if (!orig.has(n)) orig.set(n, s.src);
      tries.set(n, (tries.get(n) || 0) + 1);
      if (v !== s.src) changed++;
      n.nodeValue = v;
      done.set(n, v);
      prevSpace = /\s$/.test(v);
    });
  }
  function finished() {
    if (failedMsg) {
      toast('Couldn\u2019t translate this page. ' + failedMsg, [['Try again', function () { T.restore(true); T.start(); }]], false, 0);
      return;
    }
    if (!changed && /^en/i.test(lang)) {
      toast('This page is already in English.', null, false, 4000);
      return;
    }
    toast('Translated' + (langName && !/^en/i.test(lang) ? ' from ' + langName : '') + ' to English',
      [['Show original', function () { T.restore(); }]], false, 6000);
  }
  function translateTitle() {
    var t = document.title;
    if (!t || t === titleDone || !LETTER.test(t)) return;
    var id = nextId++;
    inflight[id] = 'title';
    running++;
    post({ cmd: 'tr.req', id: id, items: ['<b id=0>' + esc(t) + '</b>'] });
  }
  function observe() {
    if (mo || !document.body) return;
    mo = new MutationObserver(function (list) {
      if (!active) return;
      list.forEach(function (m) {
        if (m.type === 'characterData') { pending.push(m.target); return; }
        for (var i = 0; i < m.addedNodes.length; i++) pending.push(m.addedNodes[i]);
      });
      clearTimeout(moTimer);
      moTimer = setTimeout(flushPending, 500);
    });
    mo.observe(document.body, { childList: true, subtree: true, characterData: true });
  }
  function flushPending() {
    if (!active) { pending = []; return; }
    var nodes = [], seen = new Set();
    pending.forEach(function (n) {
      if (!n.isConnected || seen.has(n)) return;
      seen.add(n);
      if (insideRejected(n.nodeType === 3 ? n.parentElement || n : n)) return;
      textNodesIn(n, nodes);
    });
    pending = [];
    nodes = nodes.filter(function (n, i) { return nodes.indexOf(n) === i; });
    if (!nodes.length) return;
    queue = queue.concat(makeUnits(nodes));
    pump();
    if (document.title !== titleDone) translateTitle();
  }

  /** Translates the whole page, the part you can see first. Keeps translating text the page adds later. */
  T.start = function () {
    if (active) return;
    if (!document.body) { document.addEventListener('DOMContentLoaded', T.start, { once: true }); return; }
    active = true; failedMsg = null; changed = 0;
    var nodes = [];
    textNodesIn(document.body, nodes);
    queue = visibleFirst(makeUnits(nodes));
    toast('Translating this page to English\u2026', [['Show original', function () { T.restore(); }]], true, 0);
    post({ cmd: 'tr.state', on: true });
    translateTitle();
    observe();
    pump();
  };
  /** Puts the page's own text back. */
  T.restore = function (quiet) {
    active = false;
    queue = []; inflight = {}; running = 0;
    if (mo) { mo.disconnect(); mo = null; }
    orig.forEach(function (v, n) { if (n.isConnected && n.nodeValue === done.get(n)) n.nodeValue = v; });
    orig.clear();
    done = new WeakMap(); tries = new WeakMap();
    if (titleOrig != null && document.title === titleDone) document.title = titleOrig;
    titleOrig = titleDone = null;
    if (!quiet) { hideToast(); post({ cmd: 'tr.state', on: false }); }
  };
  T.toggle = function () { if (active) T.restore(); else T.start(); };
  T.isOn = function () { return active; };

  /** For "always translate": asks for the page's language first and only translates when it isn't English. */
  T.auto = function () {
    if (active) return;
    var hl = (document.documentElement.getAttribute('lang') || '').trim();
    if (/^en\b/i.test(hl)) return;
    var s = sample();
    if (!s) return;
    detectId = nextId++;
    post({ cmd: 'tr.req', id: detectId, items: [esc(s)], detect: true });
  };
  function sample() {
    var b = document.body;
    if (!b) return '';
    var t = (b.innerText || '').replace(/\s+/g, ' ').trim();
    return LETTER.test(t) ? t.slice(0, 600) : '';
  }

  /** Swiftlet's answer to a tr.req: one array of pieces per unit (null = leave as is). */
  T.res = function (id, results, code, name) {
    if (id === detectId) {
      detectId = 0;
      if (code && !/^en/i.test(code)) { lang = code; langName = name || ''; T.start(); }
      return;
    }
    var batch = inflight[id];
    if (!batch) return;
    delete inflight[id];
    running = Math.max(0, running - 1);
    if (code && !/^en/i.test(code)) { lang = code; langName = name || langName; }
    else if (code && !lang) { lang = code; langName = name || ''; }
    if (!active) return;
    if (batch === 'title') {
      var t = results && results[0] && results[0][0];
      if (t) { if (titleOrig == null) titleOrig = document.title; titleDone = t.trim(); document.title = titleDone; }
    } else {
      batch.forEach(function (u, i) { apply(u, results ? results[i] : null); });
    }
    pump();
  };
  T.fail = function (id, msg) {
    if (id === detectId) { detectId = 0; return; }
    if (!inflight[id]) return;
    delete inflight[id];
    running = Math.max(0, running - 1);
    failedMsg = msg || 'The translation service didn\u2019t answer.';
    queue = [];
    if (!running) pump();
  };

  // ------------------------------------------------------------------ selected text → bubble
  var bubbleEl = null;
  function closeBubble() { if (bubbleEl) { bubbleEl.remove(); bubbleEl = null; } }
  function selectionBox() {
    try {
      var s = getSelection();
      if (s && s.rangeCount) {
        var r = s.getRangeAt(0).getBoundingClientRect();
        if (r.width || r.height) return r;
      }
    } catch (e) { }
    return { left: innerWidth / 2 - 190, top: innerHeight / 3, bottom: innerHeight / 3, width: 0, height: 0 };
  }
  /** Shows the English for the selected text under the selection. text = null shows "Translating…". */
  T.bubble = function (source, text, from) {
    var keep = bubbleEl && text != null ? { left: bubbleEl.style.left, top: bubbleEl.style.top } : null;
    closeBubble();
    var r = root();
    var b = bubbleEl = el('div', 'card bubble');
    var head = el('div', 'bhead');
    head.appendChild(el('div', 't', text == null ? 'Translating\u2026' : 'English' + (from && !/^english$/i.test(from) ? ' \u00b7 from ' + from : '')));
    if (text != null) head.appendChild(button('Copy', function () { post({ cmd: 'tr.copy', text: text }); }));
    head.appendChild(button('\u2715', closeBubble, 'x'));
    b.appendChild(head);
    if (text == null) {
      var row = el('div', 'bbody');
      row.appendChild(el('div', 'spin'));
      b.appendChild(row);
    } else {
      b.appendChild(el('div', 'bbody', text));
      if (source && source !== text) b.appendChild(el('div', 'src', source.length > 300 ? source.slice(0, 300) + '\u2026' : source));
    }
    r.appendChild(b);
    if (keep) { b.style.left = keep.left; b.style.top = keep.top; return; }
    var box = selectionBox();
    var w = Math.min(380, innerWidth - 24);
    var x = Math.max(12, Math.min(box.left, innerWidth - w - 12));
    var y = box.bottom + 8;
    if (y + 200 > innerHeight && box.top > 220) y = Math.max(12, box.top - 8 - Math.min(b.offsetHeight || 160, 360));
    b.style.left = (x + scrollX) + 'px';
    b.style.top = (y + scrollY) + 'px';
  };
  document.addEventListener('mousedown', function (e) {
    if (bubbleEl && e.target !== host) closeBubble();
  }, true);
  document.addEventListener('keydown', function (e) {
    if (e.key === 'Escape') { closeBubble(); if (picking) endPick(); }
  }, true);

  // ------------------------------------------------------------------ pick an area of the screen
  var picking = null;
  function endPick() { if (picking) { picking.remove(); picking = null; } }
  /** Lets you drag a box over any part of the page (a picture, a video frame, a chart...) to get its text in English. */
  T.pick = function () {
    endPick();
    closeBubble();
    var r = root();
    var shade = picking = el('div', 'shade');
    var hint = el('div', 'card hint', 'Drag over the text you want in English \u00b7 Esc to cancel');
    var box = null, sx = 0, sy = 0;
    shade.appendChild(hint);
    shade.addEventListener('mousedown', function (e) {
      if (e.button !== 0) { endPick(); return; }
      e.preventDefault();
      sx = e.clientX; sy = e.clientY;
      box = el('div', 'sel');
      shade.appendChild(box);
      hint.style.display = 'none';
      move(e);
    });
    function move(e) {
      if (!box) return;
      var x = Math.min(sx, e.clientX), y = Math.min(sy, e.clientY);
      box.style.left = x + 'px'; box.style.top = y + 'px';
      box.style.width = Math.abs(e.clientX - sx) + 'px'; box.style.height = Math.abs(e.clientY - sy) + 'px';
    }
    shade.addEventListener('mousemove', move);
    shade.addEventListener('mouseup', function (e) {
      if (!box) return;
      var x = Math.min(sx, e.clientX), y = Math.min(sy, e.clientY), w = Math.abs(e.clientX - sx), h = Math.abs(e.clientY - sy);
      endPick();
      if (w < 8 || h < 8) return;
      var rect = { x: x, y: y, w: w, h: h, iw: innerWidth, ih: innerHeight, sx: scrollX, sy: scrollY };
      // let the shade disappear from the screen before Swiftlet takes the picture
      requestAnimationFrame(function () { requestAnimationFrame(function () { post({ cmd: 'tr.area', rect: rect }); }); });
    });
    shade.addEventListener('contextmenu', function (e) { e.preventDefault(); endPick(); });
    r.appendChild(shade);
  };

  /** Where the right-clicked picture is on screen (only the part that's visible). Also hides Swiftlet's own bubbles for the picture. */
  T.ctxRect = function () {
    var e = ctxEl;
    if (!e || !e.isConnected) return null;
    var m = e.closest ? e.closest('img,picture,canvas,video,svg') : null;
    if (m) e = m;
    var r = e.getBoundingClientRect();
    var x = Math.max(0, r.left), y = Math.max(0, r.top);
    var w = Math.min(innerWidth, r.right) - x, h = Math.min(innerHeight, r.bottom) - y;
    if (w < 8 || h < 8) return null;
    T.hideUi(true);
    return { x: x, y: y, w: w, h: h, iw: innerWidth, ih: innerHeight, sx: scrollX, sy: scrollY };
  };

  // ------------------------------------------------------------------ text found in a picture → English laid over it
  var busyEl = null;
  function place(rc) {
    var d = el('div', 'ocr');
    d.style.left = (rc.x + rc.sx) + 'px';
    d.style.top = (rc.y + rc.sy) + 'px';
    d.style.width = rc.w + 'px';
    d.style.height = rc.h + 'px';
    return d;
  }
  T.busy = function (rc) {
    if (busyEl) busyEl.remove();
    var r = root();
    busyEl = place(rc);
    busyEl.classList.add('busy');
    var bar = el('div', 'card bar');
    bar.appendChild(el('div', 'spin'));
    bar.appendChild(el('span', null, ' Reading the text\u2026'));
    bar.style.top = '-34px';
    if (rc.y < 40) bar.style.top = '4px';
    busyEl.appendChild(bar);
    r.appendChild(busyEl);
  };
  /**
   * lines: [{x, y, w, h, text, src}] in CSS pixels inside rc. Puts each English line over the original one.
   * note: a message to show when nothing was found. moreLangs: show the "add languages" button.
   */
  T.overlay = function (rc, lines, from, note, moreLangs) {
    if (busyEl) { busyEl.remove(); busyEl = null; }
    if (!lines || !lines.length) {
      toast(note || 'No text found there.', moreLangs ? [['Add languages', function () { post({ cmd: 'tr.ocrlangs' }); }]] : null, false, 12000);
      return;
    }
    var r = root();
    var d = place(rc);
    lines.forEach(function (L) {
      var t = el('div', 'line', L.text);
      t.title = L.src || '';
      t.style.left = L.x + 'px';
      t.style.top = L.y + 'px';
      t.style.minWidth = L.w + 'px';
      t.style.height = L.h + 'px';
      d.appendChild(t);
      var fs = Math.max(9, Math.min(48, L.h * 0.8));
      t.style.fontSize = fs + 'px';
      t.style.lineHeight = L.h + 'px';
      for (var k = 0; k < 40 && t.scrollWidth > L.w + 2 && fs > 8; k++) { fs -= 0.75; t.style.fontSize = fs + 'px'; }
      if (t.scrollWidth > L.w * 1.6) { t.style.whiteSpace = 'normal'; t.style.width = L.w + 'px'; t.style.height = 'auto'; t.style.lineHeight = '1.15'; }
    });
    var all = lines.map(function (L) { return L.text; }).join('\n');
    var bar = el('div', 'card bar');
    bar.appendChild(el('span', null, 'English' + (from && !/^english$/i.test(from) ? ' \u00b7 from ' + from : '') + '  '));
    bar.appendChild(button('Copy', function () { post({ cmd: 'tr.copy', text: all }); }));
    var tg = button('Original', function () {
      var o = d.classList.toggle('orig');
      tg.textContent = o ? 'English' : 'Original';
    });
    bar.appendChild(tg);
    if (moreLangs) bar.appendChild(button('More languages', function () { post({ cmd: 'tr.ocrlangs' }); }));
    bar.appendChild(button('\u2715', function () { d.remove(); }, 'x'));
    bar.style.top = rc.y < 40 ? (rc.h + 6) + 'px' : '-38px';
    d.appendChild(bar);
    r.appendChild(d);
  };

  // ------------------------------------------------------------------ tell Swiftlet the page's language (lights up the button)
  function report() {
    var hl = (document.documentElement.getAttribute('lang') || '').trim();
    var guess = hl;
    if (!guess && document.body) {
      var t = (document.body.innerText || '').slice(0, 1500);
      var letters = t.match(/\p{L}/gu) || [], latin = t.match(/[A-Za-z\u00c0-\u024f]/g) || [];
      if (letters.length > 40 && latin.length / letters.length < 0.6) guess = 'other';
    }
    post({ cmd: 'tr.lang', lang: guess || '' });
  }
  if (document.readyState === 'complete') setTimeout(report, 300);
  else window.addEventListener('load', function () { setTimeout(report, 300); }, { once: true });
})();
