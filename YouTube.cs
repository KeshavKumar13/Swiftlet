using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace Swiftlet
{
    /// <summary>
    /// Built-in YouTube tools (the most-used "Enhancer for YouTube" features): default quality, speed and volume,
    /// theater mode, skip ads, no autoplay, mouse-wheel volume, hide Shorts and end-screen cards.
    /// A small script runs only on youtube.com; settings changes apply to open YouTube tabs immediately.
    /// </summary>
    static class YouTube
    {
        public static string ConfigJson()
        {
            var st = AppSettings.Current;
            return new JavaScriptSerializer().Serialize(new Dictionary<string, object>
            {
                ["on"] = st.YtEnabled,
                ["quality"] = st.YtQuality ?? "auto",
                ["speed"] = st.YtSpeed <= 0 ? 1.0 : st.YtSpeed,
                ["volume"] = st.YtVolume,
                ["theater"] = st.YtTheater,
                ["skipAds"] = st.YtSkipAds,
                ["noAutoplay"] = st.YtNoAutoplay,
                ["wheelVolume"] = st.YtWheelVolume,
                ["hideShorts"] = st.YtHideShorts,
                ["hideEndCards"] = st.YtHideEndCards,
                ["noAutostart"] = st.YtNoAutostart,
                ["boost"] = st.YtBoost < 100 ? 100 : st.YtBoost,
                ["no60fps"] = st.YtNo60fps,
                ["shortsAsVideos"] = st.YtShortsAsVideos,
                ["hideComments"] = st.YtHideComments,
                ["hideRelated"] = st.YtHideRelated,
                ["hideChat"] = st.YtHideChat,
                ["cinema"] = st.YtCinema,
                ["buttons"] = st.YtButtons,
                ["expand"] = st.YtExpandDescription,
                ["brightness"] = st.YtBrightness <= 0 ? 100 : st.YtBrightness,
                ["contrast"] = st.YtContrast <= 0 ? 100 : st.YtContrast,
                ["saturation"] = st.YtSaturation < 0 ? 100 : st.YtSaturation,
                ["pauseOthers"] = st.PauseOtherTabs,
            });
        }

        /// <summary>Script registered on every page: "pause other tabs" everywhere, YouTube tools only on YouTube.</summary>
        public static string Script() => "(" + MediaBody + ")(" + ConfigJson() + ");(" + Body + ")(" + ConfigJson() + ");";

        /// <summary>Pushes new settings into YouTube pages that are already open.</summary>
        public static string UpdateScript() => "window.__swYT && window.__swYT.apply(" + ConfigJson() + ");";

        /// <summary>Pauses every video and sound on a page (another tab started playing).</summary>
        public const string PauseAllScript = "document.querySelectorAll('video,audio').forEach(function(v){ if(!v.paused) v.pause(); });";

        // tells Swiftlet when a page starts playing sound, so other tabs can pause
        const string MediaBody = @"function (cfg) {
  if (window.top !== window || window.__swMedia) return;
  window.__swMedia = true;
  if (!cfg.pauseOthers) return;
  document.addEventListener('play', function (e) {
    var t = e.target;
    if (!(t instanceof HTMLMediaElement) || t.muted || t.volume === 0) return;
    try { window.chrome.webview.postMessage({ cmd: 'media.play' }); } catch (x) {}
  }, true);
}";

        const string Body = @"function (cfg) {
  if (!/(^|\.)youtube(-nocookie)?\.com$/.test(location.hostname)) return;
  if (window.__swYT) { window.__swYT.apply(cfg); return; }
  var C = cfg, lastVid = null, tries = 0, adMuted = false, osd = null, osdTimer = 0, cinemaOn = !!cfg.cinema;
  var style = document.createElement('style');
  var ORDER = ['highres', 'hd2880', 'hd2160', 'hd1440', 'hd1080', 'hd720', 'large', 'medium', 'small', 'tiny'];

  // no 60fps formats: must be in place before the player asks what the browser can play
  if (C.on && C.no60fps && window.MediaSource && MediaSource.isTypeSupported) {
    var orig = MediaSource.isTypeSupported.bind(MediaSource);
    MediaSource.isTypeSupported = function (t) {
      var m = /framerate=(\d+)/.exec(t || '');
      if (m && +m[1] > 30) return false;
      return orig(t);
    };
  }

  function css() {
    var s = '';
    if (C.on && C.hideShorts) s += 'ytd-reel-shelf-renderer, ytd-rich-shelf-renderer[is-shorts], ytd-rich-section-renderer:has(ytd-rich-shelf-renderer[is-shorts]),' +
      'ytd-video-renderer:has(a[href^=""/shorts/""]), ytd-grid-video-renderer:has(a[href^=""/shorts/""]), ytd-rich-item-renderer:has(a[href^=""/shorts/""]),' +
      'ytd-guide-entry-renderer:has(a[title=""Shorts""]), ytd-mini-guide-entry-renderer[aria-label=""Shorts""], yt-tab-shape[tab-title=""Shorts""],' +
      'ytm-shorts-lockup-view-model, ytm-shorts-lockup-view-model-v2, grid-shelf-view-model:has(ytm-shorts-lockup-view-model) { display: none !important; }';
    if (C.on && C.hideEndCards) s += '.ytp-ce-element, .ytp-cards-teaser, .ytp-endscreen-content, .ytp-ce-covering-overlay { display: none !important; }';
    if (C.on && C.hideComments) s += 'ytd-comments#comments, #comments { display: none !important; }';
    if (C.on && C.hideRelated) s += '#related, #secondary #related, ytd-watch-next-secondary-results-renderer { display: none !important; }';
    if (C.on && C.hideChat) s += '#chat, #chat-container, ytd-live-chat-frame { display: none !important; }';
    // cinema mode: dim everything around the player while a video plays
    s += 'html.sw-cinema ytd-app::after { content: """"; position: fixed; inset: 0; background: rgba(0,0,0,.9); z-index: 2050; pointer-events: none; }' +
         'html.sw-cinema #player-container-outer, html.sw-cinema #full-bleed-container, html.sw-cinema #player-theater-container, html.sw-cinema #movie_player { position: relative; z-index: 2060 !important; }';
    // extra player buttons
    s += '.sw-btn { width: 40px !important; display: inline-flex !important; align-items: center; justify-content: center; opacity: .9; }' +
         '.sw-btn svg { width: 22px; height: 22px; fill: #fff; } .sw-btn.sw-on svg { fill: #3ea6ff; } .sw-btn:hover { opacity: 1; }';
    style.textContent = s;
    var root = document.head || document.documentElement;
    if (!style.isConnected && root) root.appendChild(style); // too early: added again on DOMContentLoaded
  }

  function player() { return document.getElementById('movie_player'); }
  function video() { var p = player(); return p ? p.querySelector('video') : null; }

  function applyQuality(p) {
    if (!C.quality || C.quality === 'auto' || !p.getAvailableQualityLevels) return true;
    var levels = p.getAvailableQualityLevels() || [];
    if (!levels.length) return false; // not ready yet
    var q = C.quality;
    if (q === 'max') q = levels[0];
    else if (levels.indexOf(q) < 0) {
      var want = ORDER.indexOf(q);
      q = levels.filter(function (l) { return ORDER.indexOf(l) >= want; })[0] || levels[levels.length - 1];
    }
    try { if (p.setPlaybackQualityRange) p.setPlaybackQualityRange(q, q); if (p.setPlaybackQuality) p.setPlaybackQuality(q); } catch (e) {}
    return true;
  }

  // ---- volume boost (Web Audio gain) and colour filters
  var audio = null;
  function applyBoost(v) {
    var want = C.on ? (C.boost || 100) / 100 : 1;
    if (!audio && want <= 1) return;
    try {
      if (!audio || audio.el !== v) {
        var ctx = new (window.AudioContext || window.webkitAudioContext)();
        var src = ctx.createMediaElementSource(v), gain = ctx.createGain();
        src.connect(gain); gain.connect(ctx.destination);
        audio = { el: v, ctx: ctx, gain: gain };
        v.addEventListener('play', function () { if (audio && audio.ctx.state !== 'running') audio.ctx.resume(); });
      }
      audio.gain.gain.value = want;
      if (audio.ctx.state !== 'running') audio.ctx.resume();
    } catch (e) {}
  }
  function applyFilters(v) {
    var b = C.on ? C.brightness : 100, c = C.on ? C.contrast : 100, s = C.on ? C.saturation : 100;
    v.style.filter = b === 100 && c === 100 && s === 100 ? '' : 'brightness(' + b + '%) contrast(' + c + '%) saturate(' + s + '%)';
  }

  function onNewVideo() {
    var p = player();
    if (!C.on || !p || !p.getVideoData || p.classList.contains('ad-showing')) return;
    var id = (p.getVideoData() || {}).video_id;
    if (!id) return;
    if (id !== lastVid) {
      lastVid = id; tries = 0;
      if (C.noAutostart && location.pathname === '/watch' && !userStarted) { try { p.pauseVideo(); } catch (e) {} }
      userStarted = false;
      if (C.expand) setTimeout(function () { var x = document.querySelector('#description-inline-expander #expand, tp-yt-paper-button#expand'); if (x) x.click(); }, 1500);
    }
    if (tries < 0) return;               // already done for this video
    tries++;
    var ok = applyQuality(p);
    var v = video();
    if (v) {
      if (C.speed && C.speed !== 1) v.playbackRate = C.speed;
      applyBoost(v); applyFilters(v);
    }
    if (C.volume >= 0) { try { if (C.volume > 0 && p.isMuted && p.isMuted()) p.unMute(); p.setVolume(C.volume); } catch (e) {} }
    if (C.theater && location.pathname === '/watch') {
      var f = document.querySelector('ytd-watch-flexy');
      if (f && !f.hasAttribute('theater')) { var b = document.querySelector('.ytp-size-button'); if (b) b.click(); }
    }
    autoplayOff();
    if (ok || tries > 20) tries = -1;     // done (or gave up waiting for quality levels)
  }

  // ---- autoplay of the next video
  function autoplayOff() {
    if (!C.on || !C.noAutoplay) return;
    var t = document.querySelector('.ytp-autonav-toggle-button[aria-checked=""true""]');
    if (t) t.click();
  }
  var userStarted = false;
  document.addEventListener('click', function (e) { if (e.target.closest && e.target.closest('a#thumbnail, a#video-title, ytd-thumbnail, .ytp-play-button')) userStarted = true; }, true);

  function ads() {
    var p = player(), v = video();
    if (!p || !v) return;
    var showing = p.classList.contains('ad-showing');
    if (C.on && C.skipAds && showing) {
      var skip = document.querySelector('.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern, .ytp-ad-skip-button-slot button');
      if (skip) skip.click();
      if (isFinite(v.duration) && v.duration > 0 && v.currentTime < v.duration - 0.2) {
        if (!v.muted) { v.muted = true; adMuted = true; }
        v.currentTime = v.duration - 0.1;
      }
    }
    if (!showing && adMuted) { v.muted = false; adMuted = false; }
    if (C.on && C.skipAds) { var ov = document.querySelector('.ytp-ad-overlay-close-button'); if (ov) ov.click(); }
    // the 'up next' countdown at the end: cancel it
    if (C.on && C.noAutoplay) { var c = document.querySelector('.ytp-autonav-endscreen-upnext-cancel-button'); if (c && c.offsetParent) c.click(); }
    // cinema mode while playing
    document.documentElement.classList.toggle('sw-cinema', !!(C.on && cinemaOn && location.pathname === '/watch' && !v.paused && !document.fullscreenElement));
  }

  // ---- Shorts as normal videos
  function shortsRedirect() {
    if (!C.on || !C.shortsAsVideos) return;
    var m = /^\/shorts\/([\w-]{6,})/.exec(location.pathname);
    if (m) location.replace('/watch?v=' + m[1]);
  }

  function showOsd(text) {
    var p = player(); if (!p) return;
    if (!osd) {
      osd = document.createElement('div');
      osd.style.cssText = 'position:absolute;top:12%;left:50%;transform:translateX(-50%);z-index:70;padding:8px 16px;border-radius:18px;' +
        'background:rgba(0,0,0,.65);color:#fff;font:500 15px Segoe UI,Roboto,sans-serif;pointer-events:none;transition:opacity .3s;';
    }
    if (osd.parentNode !== p) p.appendChild(osd);
    osd.textContent = text; osd.style.opacity = '1';
    clearTimeout(osdTimer); osdTimer = setTimeout(function () { osd.style.opacity = '0'; }, 900);
  }

  // ---- extra buttons in the player: loop, screenshot, picture-in-picture, cinema
  var ICONS = {
    loop: '<svg viewBox=""0 0 24 24""><path d=""M7 7h10v3l4-4-4-4v3H5v6h2V7zm10 10H7v-3l-4 4 4 4v-3h12v-6h-2v4z""/></svg>',
    shot: '<svg viewBox=""0 0 24 24""><path d=""M9 3 7.2 5H4a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2V7a2 2 0 0 0-2-2h-3.2L15 3H9zm3 15a5 5 0 1 1 0-10 5 5 0 0 1 0 10zm0-2a3 3 0 1 0 0-6 3 3 0 0 0 0 6z""/></svg>',
    pip: '<svg viewBox=""0 0 24 24""><path d=""M19 11h-8v6h8v-6zm4 8V5a2 2 0 0 0-2-2H3a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h18a2 2 0 0 0 2-2zm-2 0H3V5h18v14z""/></svg>',
    cinema: '<svg viewBox=""0 0 24 24""><path d=""M12 3a9 9 0 1 0 0 18V3zm0 2.1V19a7 7 0 0 1 0-13.9z""/></svg>'
  };
  function makeBtn(key, title, onClick) {
    var b = document.createElement('button');
    b.className = 'ytp-button sw-btn sw-' + key;
    b.setAttribute('aria-label', title);
    b.innerHTML = ICONS[key];
    b.addEventListener('click', function (e) { e.stopPropagation(); onClick(b); });
    return b;
  }
  function screenshot() {
    var v = video(); if (!v || !v.videoWidth) return;
    var c = document.createElement('canvas'); c.width = v.videoWidth; c.height = v.videoHeight;
    c.getContext('2d').drawImage(v, 0, 0);
    var t = Math.floor(v.currentTime), name = (document.title.replace(/ - YouTube$/, '') || 'YouTube').replace(/[\\/:*?""<>|]+/g, ' ').trim();
    c.toBlob(function (blob) {
      var a = document.createElement('a'); a.href = URL.createObjectURL(blob);
      a.download = name + ' ' + Math.floor(t / 60) + 'm' + ('0' + t % 60).slice(-2) + 's.png';
      document.body.appendChild(a); a.click(); a.remove();
      setTimeout(function () { URL.revokeObjectURL(a.href); }, 5000);
      showOsd('Screenshot saved');
    }, 'image/png');
  }
  function buttons() {
    var bar = document.querySelector('#movie_player .ytp-right-controls');
    var have = bar && bar.querySelector('.sw-btn');
    if (!C.on || !C.buttons) { if (have) bar.querySelectorAll('.sw-btn').forEach(function (b) { b.remove(); }); return; }
    if (!bar || have) { var lb = bar && bar.querySelector('.sw-loop'), v = video(); if (lb && v) lb.classList.toggle('sw-on', v.loop); return; }
    var first = bar.firstChild;
    [
      makeBtn('loop', 'Loop', function (b) { var v = video(); if (!v) return; v.loop = !v.loop; b.classList.toggle('sw-on', v.loop); showOsd(v.loop ? 'Loop on' : 'Loop off'); }),
      makeBtn('shot', 'Screenshot', screenshot),
      makeBtn('pip', 'Picture in picture', function () { var v = video(); if (!v) return; if (document.pictureInPictureElement) document.exitPictureInPicture(); else if (v.requestPictureInPicture) v.requestPictureInPicture().catch(function () {}); }),
      makeBtn('cinema', 'Cinema mode', function (b) { cinemaOn = !cinemaOn; b.classList.toggle('sw-on', cinemaOn); showOsd(cinemaOn ? 'Cinema mode on' : 'Cinema mode off'); })
    ].forEach(function (b) { bar.insertBefore(b, first); });
    var cb = bar.querySelector('.sw-cinema'); if (cb) cb.classList.toggle('sw-on', cinemaOn);
  }

  document.addEventListener('wheel', function (e) {
    if (!C.on || !C.wheelVolume) return;
    var p = player();
    if (!p || !p.contains(e.target) || e.target.closest('.ytp-settings-menu, .ytp-panel, .ytp-chrome-bottom .ytp-progress-bar')) return;
    e.preventDefault(); e.stopPropagation();
    var vol = p.getVolume ? p.getVolume() : 50;
    vol = Math.max(0, Math.min(100, Math.round((vol + (e.deltaY < 0 ? 5 : -5)) / 5) * 5));
    if (vol > 0 && p.isMuted && p.isMuted()) p.unMute();
    if (p.setVolume) p.setVolume(vol);
    showOsd('Volume ' + vol + '%');
  }, { passive: false, capture: true });

  window.addEventListener('yt-navigate-finish', function () { lastVid = null; shortsRedirect(); });
  setInterval(function () { ads(); onNewVideo(); buttons(); }, 400);
  document.addEventListener('DOMContentLoaded', css);
  shortsRedirect();
  css();

  window.__swYT = { apply: function (c) { C = c; cinemaOn = !!c.cinema; css(); lastVid = null; var v = video(); if (v) { applyBoost(v); applyFilters(v); } } };
}";
    }
}
