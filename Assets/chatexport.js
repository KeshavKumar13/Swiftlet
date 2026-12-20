// Swiftlet: save a whole ChatGPT / Claude / Grok conversation.
// Run on demand in the chat's page. It first asks the site's own web API for the conversation (that gets
// every message, even ones not drawn on screen yet, and the original Markdown); if that doesn't work it
// reads the messages from the page instead. Sends { site, title, url, messages: [{ role, md, html }] }.
(async function () {
  // Windows Swiftlet listens on chrome.webview; Android Swiftlet adds a SwiftletAndroid bridge
  function post(o) {
    try {
      if (window.SwiftletAndroid && window.SwiftletAndroid.post) window.SwiftletAndroid.post(JSON.stringify(o));
      else window.chrome.webview.postMessage(o);
    } catch (e) { }
  }

  // ---------------------------------------------------------------- helpers
  function esc(s) { return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;'); }
  async function getJson(url, opts) {
    var r = await fetch(url, Object.assign({ credentials: 'include' }, opts || {}));
    if (!r.ok) throw new Error(url + ' \u2192 ' + r.status);
    return r.json();
  }
  function cleanTitle(t) { return String(t || '').replace(/\s*[-|\u2013\u2014]\s*(ChatGPT|Claude|Grok)\s*$/i, '').trim(); }

  // ---------------------------------------------------------------- ChatGPT
  async function chatgpt() {
    var m = location.pathname.match(/\/c\/([0-9a-f-]{16,})/i);
    if (!m) return null;
    var s = await getJson('/api/auth/session');
    if (!s || !s.accessToken) return null;
    var j = await getJson('/backend-api/conversation/' + m[1], { headers: { Authorization: 'Bearer ' + s.accessToken } });
    var map = j.mapping || {}, id = j.current_node, chain = [];
    while (id && map[id]) { chain.unshift(map[id]); id = map[id].parent; }
    var out = [];
    chain.forEach(function (n) {
      var msg = n.message;
      if (!msg || !msg.author) return;
      var role = msg.author.role;
      if (role !== 'user' && role !== 'assistant') return;
      var md = msg.metadata || {};
      if (md.is_visually_hidden_from_conversation || md.is_user_system_message) return;
      var c = msg.content || {}, text = '';
      if (c.content_type === 'text' || c.content_type === 'multimodal_text') {
        text = (c.parts || []).map(function (p) {
          if (typeof p === 'string') return p;
          if (p && p.content_type === 'image_asset_pointer') return '*[image]*';
          return p && p.text ? p.text : '';
        }).filter(Boolean).join('\n\n');
      } else return; // tool calls, browsing, reasoning summaries
      // ChatGPT's citation markers use private-use characters
      text = text.replace(/\ue200[^\ue201]*\ue201/g, '').replace(/[\ue200-\ue2ff]/g, '').trim();
      if (!text) return;
      var last = out[out.length - 1];
      if (last && last.role === role && role === 'assistant') { last.md += '\n\n' + text; return; }
      out.push({ role: role, md: text });
    });
    return { title: j.title, messages: out };
  }

  // ---------------------------------------------------------------- Claude
  async function claude() {
    var m = location.pathname.match(/\/chat\/([0-9a-f-]{36})/i);
    if (!m) return null;
    var org = (document.cookie.match(/lastActiveOrg=([0-9a-f-]{36})/) || [])[1];
    if (!org) {
      var orgs = await getJson('/api/organizations');
      if (Array.isArray(orgs) && orgs.length) {
        var pick = orgs.filter(function (o) { return (o.capabilities || []).indexOf('chat') >= 0; })[0] || orgs[0];
        org = pick.uuid;
      }
    }
    if (!org) return null;
    var j = await getJson('/api/organizations/' + org + '/chat_conversations/' + m[1] + '?tree=True&rendering_mode=messages&render_all_tools=true');
    var list = j.chat_messages || [];
    if (j.current_leaf_message_uuid) {
      var by = {};
      list.forEach(function (x) { by[x.uuid] = x; });
      var chain = [], id = j.current_leaf_message_uuid;
      while (id && by[id]) { chain.unshift(by[id]); id = by[id].parent_message_uuid; }
      if (chain.length) list = chain;
    } else list = list.slice().sort(function (a, b) { return (a.index || 0) - (b.index || 0); });
    var out = [];
    list.forEach(function (x) {
      var role = x.sender === 'human' ? 'user' : 'assistant', parts = [];
      if (Array.isArray(x.content) && x.content.length) {
        x.content.forEach(function (p) {
          if (p.type === 'text' && p.text) parts.push(p.text);
          else if (p.type === 'tool_use' && p.name === 'artifacts' && p.input && p.input.content) {
            var lang = p.input.language || (/(html|svg)/.test(p.input.type || '') ? 'html' : (/markdown/.test(p.input.type || '') ? 'markdown' : ''));
            parts.push('**' + (p.input.title || 'Artifact') + '**\n\n```' + lang + '\n' + p.input.content + '\n```');
          }
        });
      }
      if (!parts.length && x.text) parts.push(x.text);
      var files = [].concat(x.attachments || [], x.files || [], x.files_v2 || []).map(function (f) { return f.file_name || f.name; }).filter(Boolean);
      if (files.length) parts.unshift(files.map(function (f) { return '\ud83d\udcce ' + f; }).join('  \n'));
      var text = parts.join('\n\n').trim();
      if (text) out.push({ role: role, md: text });
    });
    return { title: j.name, messages: out };
  }

  // ---------------------------------------------------------------- Grok
  async function grok() {
    var m = location.pathname.match(/\/(?:c|chat)\/([0-9a-f-]{36})/i);
    if (!m) return null;
    var id = m[1];
    var nodes = await getJson('/rest/app-chat/conversations/' + id + '/response-node?includeThreads=true');
    var rn = (nodes && nodes.responseNodes) || [];
    if (!rn.length) return null;
    var ids = rn.map(function (n) { return n.responseId; });
    var j = await getJson('/rest/app-chat/conversations/' + id + '/load-responses', {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ responseIds: ids })
    });
    var rs = (j && j.responses) || [], by = {}, parent = {};
    rs.forEach(function (r) { by[r.responseId] = r; });
    rn.forEach(function (n) { parent[n.responseId] = n.parentResponseId; });
    var chain = [], cur = ids[ids.length - 1];
    while (cur) { if (by[cur]) chain.unshift(by[cur]); cur = parent[cur]; }
    var list = chain.length ? chain : rs;
    var out = [];
    list.forEach(function (r) {
      var role = /human|user/i.test(r.sender || '') ? 'user' : 'assistant';
      var text = String(r.message || '').trim();
      if (text) out.push({ role: role, md: text });
    });
    var title = '';
    try { var c = await getJson('/rest/app-chat/conversations_v2/' + id); title = (c.conversation || c).title || ''; } catch (e) { }
    return { title: title, messages: out };
  }

  // ---------------------------------------------------------------- fallback: read what's on the page
  function fromPage(host) {
    var items = [];
    if (/chatgpt|openai/.test(host)) {
      document.querySelectorAll('[data-message-author-role]').forEach(function (e) {
        var role = e.getAttribute('data-message-author-role');
        if (role !== 'user' && role !== 'assistant') return;
        items.push({ role: role, el: e.querySelector('.markdown') || e.querySelector('.whitespace-pre-wrap') || e });
      });
    } else if (/claude/.test(host)) {
      var found = [].slice.call(document.querySelectorAll('[data-testid="user-message"], .font-claude-response, .font-claude-message'));
      found = found.filter(function (e) { return !found.some(function (o) { return o !== e && o.contains(e); }); });
      found.forEach(function (e) { items.push({ role: e.getAttribute('data-testid') === 'user-message' ? 'user' : 'assistant', el: e }); });
    } else if (/grok/.test(host)) {
      document.querySelectorAll('.message-bubble').forEach(function (e) {
        items.push({ role: e.closest('.items-end') ? 'user' : 'assistant', el: e });
      });
    }
    var out = [];
    items.forEach(function (it) {
      var md = toMarkdown(it.el);
      if (!md) return;
      var last = out[out.length - 1];
      if (last && last.role === it.role && it.role === 'assistant') last.md += '\n\n' + md;
      else out.push({ role: it.role, md: md });
    });
    return { title: '', messages: out };
  }

  // HTML on the page → Markdown
  function toMarkdown(root) {
    function kids(n) { var s = ''; n.childNodes.forEach(function (c) { s += walk(c); }); return s; }
    function walk(n) {
      if (n.nodeType === 3) return n.nodeValue.replace(/\s+/g, ' ');
      if (n.nodeType !== 1) return '';
      var t = n.nodeName.toLowerCase();
      if (n.classList && n.classList.contains('katex')) {
        var a = n.querySelector('annotation[encoding="application/x-tex"]');
        if (a) return n.closest('.katex-display') ? '\n\n$$' + a.textContent + '$$\n\n' : '$' + a.textContent + '$';
      }
      if (/^(button|svg|script|style|noscript|textarea|input|select|template)$/.test(t)) return '';
      if (n.getAttribute('aria-hidden') === 'true') return '';
      var k;
      switch (t) {
        case 'br': return '  \n';
        case 'hr': return '\n\n---\n\n';
        case 'p': return '\n\n' + kids(n).trim() + '\n\n';
        case 'h1': case 'h2': case 'h3': case 'h4': case 'h5': case 'h6':
          return '\n\n' + '######'.slice(0, +t[1]) + ' ' + kids(n).trim() + '\n\n';
        case 'strong': case 'b': return wrap(kids(n), '**');
        case 'em': case 'i': return wrap(kids(n), '*');
        case 'del': case 's': k = kids(n); return k.trim() ? '~~' + k.trim() + '~~' : k;
        case 'code': return n.closest('pre') ? n.textContent : '`' + n.textContent + '`';
        case 'pre': {
          var c = n.querySelector('code') || n;
          var lang = ((c.className || '').match(/language-([\w+#.-]+)/) || [])[1] || '';
          return '\n\n```' + lang + '\n' + c.textContent.replace(/\n$/, '') + '\n```\n\n';
        }
        case 'a': {
          k = kids(n).trim();
          if (!k) return '';
          return /^(https?|mailto):/.test(n.href || '') ? '[' + k + '](' + n.href + ')' : k;
        }
        case 'img': return /^https?:/.test(n.src || '') ? '![' + (n.getAttribute('alt') || 'image') + '](' + n.src + ')' : '';
        case 'ul': case 'ol': return '\n\n' + list(n, 0) + '\n\n';
        case 'blockquote': return '\n\n' + kids(n).trim().split('\n').map(function (l) { return '> ' + l; }).join('\n') + '\n\n';
        case 'table': return '\n\n' + table(n) + '\n\n';
        case 'div': case 'section': case 'article': case 'figure': case 'li': return '\n' + kids(n) + '\n';
        default: return kids(n);
      }
    }
    function wrap(k, m) {
      if (!k.trim()) return k;
      return (/^\s/.test(k) ? ' ' : '') + m + k.trim() + m + (/\s$/.test(k) ? ' ' : '');
    }
    function list(l, depth) {
      var ol = l.nodeName === 'OL', i = 0, out = [], pad = '   '.repeat(depth);
      [].forEach.call(l.children, function (li) {
        if (li.nodeName !== 'LI') return;
        i++;
        var text = '', sub = '';
        li.childNodes.forEach(function (c) {
          if (c.nodeType === 1 && /^(UL|OL)$/.test(c.nodeName)) sub += '\n' + list(c, depth + 1);
          else text += walk(c);
        });
        text = text.replace(/\n{2,}/g, '\n').trim().replace(/\n/g, '\n' + pad + '   ');
        out.push(pad + (ol ? i + '. ' : '- ') + text + sub);
      });
      return out.join('\n');
    }
    function table(t) {
      var rows = [].slice.call(t.querySelectorAll('tr')).map(function (r) {
        return [].slice.call(r.children).map(function (c) { return walk(c).replace(/\s+/g, ' ').replace(/\|/g, '\\|').trim(); });
      });
      if (!rows.length) return '';
      var w = Math.max.apply(null, rows.map(function (r) { return r.length; }));
      function line(r) { while (r.length < w) r.push(''); return '| ' + r.join(' | ') + ' |'; }
      var sep = '|' + new Array(w).fill(' --- ').join('|') + '|';
      return [line(rows[0]), sep].concat(rows.slice(1).map(line)).join('\n');
    }
    return walk(root).replace(/[ \t]+\n/g, '\n').replace(/\n{3,}/g, '\n\n').trim();
  }

  // ---------------------------------------------------------------- Markdown → safe HTML (for the .html and PDF copies)
  function inline(s) {
    var codes = [];
    s = s.replace(/`([^`\n]+)`/g, function (m, c) { codes.push(c); return '\u0000' + (codes.length - 1) + '\u0000'; });
    s = esc(s);
    s = s.replace(/!\[([^\]]*)\]\((https?:[^)\s]+)[^)]*\)/g, '<a href="$2">[image: $1]</a>');
    s = s.replace(/\[([^\]]+)\]\(((?:https?:|mailto:)[^)\s]+)[^)]*\)/g, '<a href="$2">$1</a>');
    s = s.replace(/\*\*([^*\n]+)\*\*/g, '<strong>$1</strong>').replace(/__([^_\n]+)__/g, '<strong>$1</strong>');
    s = s.replace(/(^|[^*\w])\*([^*\n]+)\*(?!\w)/g, '$1<em>$2</em>');
    s = s.replace(/~~([^~\n]+)~~/g, '<del>$1</del>');
    s = s.replace(/\u0000(\d+)\u0000/g, function (m, i) { return '<code>' + esc(codes[+i]) + '</code>'; });
    return s;
  }
  function listHtml(items) {
    var html = '', stack = [];
    items.forEach(function (raw) {
      var m = /^(\s*)([-*+]|\d+[.)])\s+(.*)$/.exec(raw);
      if (!m) { html += '<br>' + inline(raw.trim()); return; }
      var ind = m[1].replace(/\t/g, '    ').length, tag = /\d/.test(m[2]) ? 'ol' : 'ul';
      while (stack.length > 1 && ind < stack[stack.length - 1].ind) html += '</li></' + stack.pop().tag + '>';
      var top = stack[stack.length - 1];
      if (!top || ind > top.ind) { html += '<' + tag + '>'; stack.push({ ind: ind, tag: tag }); }
      else html += '</li>';
      html += '<li>' + inline(m[3]);
    });
    while (stack.length) html += '</li></' + stack.pop().tag + '>';
    return html;
  }
  function toHtml(md) {
    var lines = String(md || '').replace(/\r\n?/g, '\n').split('\n'), out = [], para = [], i = 0, m;
    function flush() { if (para.length) { out.push('<p>' + para.map(inline).join('<br>') + '</p>'); para = []; } }
    var LIST = /^\s*([-*+]|\d+[.)])\s+/;
    while (i < lines.length) {
      var L = lines[i];
      if ((m = /^\s*(```+|~~~+)\s*([\w+#.-]*)/.exec(L))) {
        flush();
        var fence = m[1], lang = m[2], buf = [];
        i++;
        while (i < lines.length && lines[i].trim().indexOf(fence) !== 0) { buf.push(lines[i]); i++; }
        i++;
        out.push('<pre>' + (lang ? '<div class="lang">' + esc(lang) + '</div>' : '') + '<code>' + esc(buf.join('\n')) + '</code></pre>');
        continue;
      }
      if (!L.trim()) { flush(); i++; continue; }
      if ((m = /^\s{0,3}(#{1,6})\s+(.*)$/.exec(L))) { flush(); var n = m[1].length; out.push('<h' + n + '>' + inline(m[2].replace(/\s#+\s*$/, '')) + '</h' + n + '>'); i++; continue; }
      if (/^\s*([-*_])(\s*\1){2,}\s*$/.test(L)) { flush(); out.push('<hr>'); i++; continue; }
      if (/^\s*>/.test(L)) {
        flush();
        var q = [];
        while (i < lines.length && /^\s*>/.test(lines[i])) { q.push(lines[i].replace(/^\s*>\s?/, '')); i++; }
        out.push('<blockquote>' + toHtml(q.join('\n')) + '</blockquote>');
        continue;
      }
      if (/^\s*\|.*\|\s*$/.test(L) && i + 1 < lines.length && /^\s*\|?\s*:?-{2,}/.test(lines[i + 1])) {
        flush();
        var rows = [];
        while (i < lines.length && /^\s*\|/.test(lines[i])) { rows.push(lines[i]); i++; }
        var cells = function (r) { return r.trim().replace(/^\||\|$/g, '').split(/(?<!\\)\|/).map(function (c) { return c.trim().replace(/\\\|/g, '|'); }); };
        var t = '<table><thead><tr>' + cells(rows[0]).map(function (c) { return '<th>' + inline(c) + '</th>'; }).join('') + '</tr></thead><tbody>';
        rows.slice(2).forEach(function (r) { t += '<tr>' + cells(r).map(function (c) { return '<td>' + inline(c) + '</td>'; }).join('') + '</tr>'; });
        out.push(t + '</tbody></table>');
        continue;
      }
      if (LIST.test(L)) {
        flush();
        var items = [];
        while (i < lines.length && (LIST.test(lines[i]) || (items.length && /^\s{2,}\S/.test(lines[i])))) { items.push(lines[i]); i++; }
        out.push(listHtml(items));
        continue;
      }
      para.push(L.trim());
      i++;
    }
    flush();
    return out.join('\n');
  }

  // ---------------------------------------------------------------- go
  try {
    var host = location.hostname, site = null, chat = null, how = 'api';
    if (/(^|\.)(chatgpt\.com|chat\.openai\.com)$/.test(host)) site = 'ChatGPT';
    else if (/(^|\.)claude\.ai$/.test(host)) site = 'Claude';
    else if (/(^|\.)grok\.com$/.test(host)) site = 'Grok';
    if (!site) { post({ cmd: 'chat.export', error: 'This isn\u2019t a ChatGPT, Claude or Grok page.' }); return; }
    try {
      chat = site === 'ChatGPT' ? await chatgpt() : site === 'Claude' ? await claude() : await grok();
    } catch (e) { chat = null; }
    if (!chat || !chat.messages || !chat.messages.length) { how = 'page'; chat = fromPage(host); }
    if (!chat.messages.length) {
      post({ cmd: 'chat.export', error: 'Open a conversation first (one with messages), then try again.' });
      return;
    }
    chat.messages.forEach(function (m) { m.html = toHtml(m.md); });
    post({
      cmd: 'chat.export',
      data: { site: site, title: cleanTitle(chat.title) || cleanTitle(document.title) || site + ' chat', url: location.href, how: how, messages: chat.messages }
    });
  } catch (e) {
    post({ cmd: 'chat.export', error: String((e && e.message) || e) });
  }
})();
