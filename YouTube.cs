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
            });
        }

        /// <summary>Script registered on every page; it does nothing outside YouTube.</summary>
        public static string Script() => "(" + Body + ")(" + ConfigJson() + ");";

        /// <summary>Pushes new settings into YouTube pages that are already open.</summary>
        public static string UpdateScript() => "window.__swYT && window.__swYT.apply(" + ConfigJson() + ");";

        const string Body = @"function (cfg) {
  if (!/(^|\.)youtube(-nocookie)?\.com$/.test(location.hostname)) return;
  if (window.__swYT) { window.__swYT.apply(cfg); return; }
  var C = cfg, lastVid = null, tries = 0, adMuted = false, osd = null, osdTimer = 0;
  var style = document.createElement('style');
  var ORDER = ['highres', 'hd2880', 'hd2160', 'hd1440', 'hd1080', 'hd720', 'large', 'medium', 'small', 'tiny'];

  function css() {
    var s = '';
    if (C.on && C.hideShorts) s += 'ytd-reel-shelf-renderer, ytd-rich-shelf-renderer[is-shorts], ytd-rich-section-renderer:has(ytd-rich-shelf-renderer[is-shorts]),' +
      'ytd-video-renderer:has(a[href^=""/shorts/""]), ytd-grid-video-renderer:has(a[href^=""/shorts/""]), ytd-rich-item-renderer:has(a[href^=""/shorts/""]),' +
      'ytd-guide-entry-renderer:has(a[title=""Shorts""]), ytd-mini-guide-entry-renderer[aria-label=""Shorts""], yt-tab-shape[tab-title=""Shorts""],' +
      'ytm-shorts-lockup-view-model, ytm-shorts-lockup-view-model-v2, grid-shelf-view-model:has(ytm-shorts-lockup-view-model) { display: none !important; }';
    if (C.on && C.hideEndCards) s += '.ytp-ce-element, .ytp-cards-teaser, .ytp-endscreen-content, .ytp-ce-covering-overlay { display: none !important; }';
    style.textContent = s;
    if (!style.isConnected) (document.head || document.documentElement).appendChild(style);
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

  function onNewVideo() {
    var p = player();
    if (!C.on || !p || !p.getVideoData || p.classList.contains('ad-showing')) return;
    var id = (p.getVideoData() || {}).video_id;
    if (!id) return;
    if (id !== lastVid) { lastVid = id; tries = 0; }
    if (tries < 0) return;               // already done for this video
    tries++;
    var ok = applyQuality(p);
    var v = video();
    if (v && C.speed && C.speed !== 1) v.playbackRate = C.speed;
    if (C.volume >= 0) { try { if (C.volume > 0 && p.isMuted && p.isMuted()) p.unMute(); p.setVolume(C.volume); } catch (e) {} }
    if (C.theater && location.pathname === '/watch') {
      var f = document.querySelector('ytd-watch-flexy');
      if (f && !f.hasAttribute('theater')) { var b = document.querySelector('.ytp-size-button'); if (b) b.click(); }
    }
    if (C.noAutoplay) {
      var t = document.querySelector('.ytp-autonav-toggle-button[aria-checked=""true""]');
      if (t) t.click();
    }
    if (ok || tries > 20) tries = -1;     // done (or gave up waiting for quality levels)
  }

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

  window.addEventListener('yt-navigate-finish', function () { lastVid = null; });
  setInterval(function () { ads(); onNewVideo(); }, 400);
  document.addEventListener('DOMContentLoaded', css);
  css();

  window.__swYT = { apply: function (c) { C = c; css(); lastVid = null; } };
}";
    }
}
