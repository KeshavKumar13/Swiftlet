using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Swiftlet
{
    /// <summary>Scripts that ship inside Swiftlet.exe (Assets\*.js).</summary>
    static class Scripts
    {
        static readonly Dictionary<string, string> cache = new Dictionary<string, string>();

        public static string Get(string name)
        {
            lock (cache)
            {
                if (cache.TryGetValue(name, out var s)) return s;
                try
                {
                    using (var st = typeof(Scripts).Assembly.GetManifestResourceStream(name))
                    using (var r = new StreamReader(st, Encoding.UTF8))
                        s = r.ReadToEnd();
                }
                catch { s = ""; }
                cache[name] = s;
                return s;
            }
        }

        public static string Translate => Get("translate.js");
        public static string ChatExport => Get("chatexport.js");
    }

    /// <summary>
    /// Translation to English. Uses Microsoft's translator (the one Edge uses) and falls back to Google's.
    /// Both are free and need no account. Never used in Tor windows (it would go around Tor).
    /// </summary>
    static class Translator
    {
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static readonly SemaphoreSlim tokenLock = new SemaphoreSlim(1, 1);
        static string msToken;
        static DateTime msTokenAt;
        static bool msDown;            // Microsoft failed: use Google for a while
        static DateTime msDownAt;

        public class Result
        {
            public List<string> Texts;
            public string Lang;        // detected source language code, e.g. "ja"
        }

        static Translator()
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0");
        }

        /// <summary>Translates each text. html = the texts contain markup to keep (the page translator's &lt;b id=N&gt; pieces).</summary>
        public static async Task<Result> TranslateAsync(IList<string> texts, bool html, string to = "en")
        {
            if (texts.Count == 0) return new Result { Texts = new List<string>(), Lang = "" };
            Exception first = null;
            if (!msDown || (DateTime.UtcNow - msDownAt).TotalMinutes > 10)
            {
                try { var r = await MicrosoftAsync(texts, html, to); msDown = false; return r; }
                catch (Exception ex) { first = ex; msDown = true; msDownAt = DateTime.UtcNow; }
            }
            try { return await GoogleAsync(texts, html, to); }
            catch (Exception ex)
            {
                if (first == null)
                {
                    try { return await MicrosoftAsync(texts, html, to); } catch { }
                }
                throw new Exception(ex is TaskCanceledException ? "The translation service took too long to answer." : "Check your internet connection and try again.");
            }
        }

        // ---------------------------------------------------------------- Microsoft
        static async Task<string> TokenAsync(bool fresh)
        {
            await tokenLock.WaitAsync();
            try
            {
                if (!fresh && msToken != null && (DateTime.UtcNow - msTokenAt).TotalMinutes < 8) return msToken;
                string t = (await http.GetStringAsync("https://edge.microsoft.com/translate/auth")).Trim().Trim('"');
                if (t.Length < 40 || t.Contains("<") || t.Contains(" ")) throw new Exception("no translator token");
                msToken = t;
                msTokenAt = DateTime.UtcNow;
                return t;
            }
            finally { tokenLock.Release(); }
        }

        static readonly string[] MsEndpoints =
        {
            "https://api-edge.cognitivetranslator.com/translate",
            "https://api.cognitive.microsofttranslator.com/translate",
        };

        static async Task<Result> MicrosoftAsync(IList<string> texts, bool html, string to)
        {
            var all = new List<string>();
            var langs = new Dictionary<string, int>();
            // the service takes up to 100 texts and 50,000 characters per call
            foreach (var chunk in Chunks(texts, 100, 40000))
            {
                string body = json.Serialize(chunk.Select(t => new Dictionary<string, string> { { "Text", t } }).ToList());
                object[] arr = null;
                Exception last = null;
                foreach (string ep in MsEndpoints)
                {
                    for (int attempt = 0; attempt < 2 && arr == null; attempt++)
                    {
                        try
                        {
                            string token = await TokenAsync(attempt > 0);
                            string url = ep + "?from=&to=" + to + "&api-version=3.0&includeSentenceLength=false" + (html ? "&textType=html" : "");
                            using (var req = new HttpRequestMessage(HttpMethod.Post, url))
                            {
                                req.Content = new StringContent(body, Encoding.UTF8, "application/json");
                                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                                using (var res = await http.SendAsync(req))
                                {
                                    if (res.StatusCode == HttpStatusCode.Unauthorized && attempt == 0) continue; // token expired: get a new one
                                    string text = await res.Content.ReadAsStringAsync();
                                    if (!res.IsSuccessStatusCode) throw new Exception("Microsoft translator: " + (int)res.StatusCode);
                                    arr = json.DeserializeObject(text) as object[];
                                    if (arr == null || arr.Length != chunk.Count) throw new Exception("Microsoft translator: unexpected answer");
                                }
                            }
                        }
                        catch (Exception ex) { last = ex; arr = null; break; }
                    }
                    if (arr != null) break;
                }
                if (arr == null) throw last ?? new Exception("Microsoft translator didn't answer");
                foreach (var o in arr)
                {
                    var d = o as Dictionary<string, object>;
                    string tr = null;
                    if (d != null && d.TryGetValue("translations", out var trs) && trs is object[] ta && ta.Length > 0 && ta[0] is Dictionary<string, object> t0)
                        tr = t0.TryGetValue("text", out var tx) ? tx as string : null;
                    if (d != null && d.TryGetValue("detectedLanguage", out var dl) && dl is Dictionary<string, object> dd && dd.TryGetValue("language", out var lg) && lg is string ls)
                        langs[ls] = (langs.TryGetValue(ls, out var c) ? c : 0) + 1;
                    all.Add(tr);
                }
            }
            return new Result { Texts = all, Lang = MostCommon(langs) };
        }

        // ---------------------------------------------------------------- Google
        static async Task<Result> GoogleAsync(IList<string> texts, bool html, string to)
        {
            var all = new List<string>();
            var langs = new Dictionary<string, int>();
            foreach (var chunk in Chunks(texts, 60, 12000))
            {
                string url = "https://translate.googleapis.com/translate_a/t?client=gtx&sl=auto&tl=" + to + "&format=" + (html ? "html" : "text");
                string body = string.Join("&", chunk.Select(t => "q=" + WebUtility.UrlEncode(t)));
                using (var content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded"))
                using (var res = await http.PostAsync(url, content))
                {
                    string text = await res.Content.ReadAsStringAsync();
                    if (!res.IsSuccessStatusCode) throw new Exception("Google translator: " + (int)res.StatusCode);
                    var parsed = json.DeserializeObject(text);
                    var items = new List<object>();
                    if (parsed is object[] arr)
                    {
                        if (chunk.Count == 1 && arr.Length >= 1 && arr[0] is string) items.Add(arr);   // ["text", "ja"]
                        else items.AddRange(arr);
                    }
                    else items.Add(parsed);
                    if (items.Count != chunk.Count) throw new Exception("Google translator: unexpected answer");
                    foreach (var it in items)
                    {
                        string tr = null, lang = null;
                        if (it is string s) tr = s;
                        else if (it is object[] pair && pair.Length > 0)
                        {
                            tr = pair[0] as string;
                            if (pair.Length > 1) lang = pair[1] as string;
                        }
                        if (tr != null && !html) tr = WebUtility.HtmlDecode(tr);
                        if (!string.IsNullOrEmpty(lang)) langs[lang] = (langs.TryGetValue(lang, out var c) ? c : 0) + 1;
                        all.Add(tr);
                    }
                }
            }
            return new Result { Texts = all, Lang = MostCommon(langs) };
        }

        static IEnumerable<List<string>> Chunks(IList<string> texts, int maxItems, int maxChars)
        {
            var cur = new List<string>();
            int chars = 0;
            foreach (var t in texts)
            {
                int len = (t ?? "").Length;
                if (cur.Count > 0 && (cur.Count >= maxItems || chars + len > maxChars)) { yield return cur; cur = new List<string>(); chars = 0; }
                cur.Add(t ?? "");
                chars += len;
            }
            if (cur.Count > 0) yield return cur;
        }

        static string MostCommon(Dictionary<string, int> langs)
        {
            if (langs.Count == 0) return "";
            var nonEn = langs.Where(kv => !kv.Key.StartsWith("en", StringComparison.OrdinalIgnoreCase)).OrderByDescending(kv => kv.Value).FirstOrDefault();
            return nonEn.Key ?? langs.OrderByDescending(kv => kv.Value).First().Key;
        }

        /// <summary>"ja" → "Japanese".</summary>
        public static string LanguageName(string code)
        {
            if (string.IsNullOrEmpty(code)) return "";
            try
            {
                string c = code.Equals("zh-Hans", StringComparison.OrdinalIgnoreCase) || code.Equals("zh-CN", StringComparison.OrdinalIgnoreCase) ? "zh-CHS"
                         : code.Equals("zh-Hant", StringComparison.OrdinalIgnoreCase) || code.Equals("zh-TW", StringComparison.OrdinalIgnoreCase) ? "zh-CHT"
                         : code.Equals("iw", StringComparison.OrdinalIgnoreCase) ? "he" : code;
                string n = CultureInfo.GetCultureInfo(c).EnglishName;
                int p = n.IndexOf(" (", StringComparison.Ordinal);
                if (p > 0 && !c.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, p);
                if (c.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) n = c.EndsWith("CHT", StringComparison.OrdinalIgnoreCase) ? "Chinese (Traditional)" : "Chinese";
                return n;
            }
            catch { return code; }
        }

        static readonly Regex Piece = new Regex(@"(\s*)<b\s+id\s*=\s*[""']?(\d+)[""']?\s*>([\s\S]*?)</b\s*>", RegexOptions.IgnoreCase);
        static readonly Regex Tag = new Regex(@"<[^>]+>");

        /// <summary>
        /// The page translator sends each paragraph as &lt;b id=0&gt;…&lt;/b&gt;&lt;b id=1&gt;…&lt;/b&gt; (one piece per text node).
        /// This splits the translation back into the pieces. A piece the translator dropped comes back null (left as it was);
        /// if it dropped all the markers, the whole translation goes into the first piece.
        /// </summary>
        public static string[] SplitPieces(string original, string translated)
        {
            int count = Piece.Matches(original ?? "").Count;
            if (count == 0) count = 1;
            var res = new string[count];
            if (translated == null) return res;
            int found = 0;
            foreach (Match m in Piece.Matches(translated))
            {
                if (!int.TryParse(m.Groups[2].Value, out int id) || id < 0 || id >= count) continue;
                string inner = WebUtility.HtmlDecode(Tag.Replace(m.Groups[3].Value, ""));
                string lead = m.Groups[1].Value.Length > 0 ? " " : "";
                res[id] = res[id] == null ? lead + inner : res[id] + " " + inner;
                found++;
            }
            if (found == 0)
            {
                res[0] = WebUtility.HtmlDecode(Tag.Replace(translated, "")).Trim();
                for (int i = 1; i < count; i++) res[i] = "";
            }
            return res;
        }

        static readonly Regex CjkGap = new Regex(@"(?<=[\p{IsCJKUnifiedIdeographs}\p{IsHiragana}\p{IsKatakana}\p{IsHangulSyllables}\p{IsCJKSymbolsandPunctuation}\p{IsHalfwidthandFullwidthForms}])\s+(?=[\p{IsCJKUnifiedIdeographs}\p{IsHiragana}\p{IsKatakana}\p{IsHangulSyllables}\p{IsCJKSymbolsandPunctuation}\p{IsHalfwidthandFullwidthForms}])");

        /// <summary>Windows' text recognition puts spaces between Japanese/Chinese/Korean characters; take them out.</summary>
        public static string TidyOcr(string s) => CjkGap.Replace(s ?? "", "").Trim();
    }

    /// <summary>A line of text found in a picture, in the picture's pixels.</summary>
    class OcrLine
    {
        public string Text;
        public RectangleF Box;
    }

    /// <summary>Reads text in pictures with Windows' own text recognition (Windows 10/11, offline).</summary>
    static class Ocr
    {
        /// <summary>The languages Windows can read on this PC, e.g. "English, Japanese".</summary>
        public static List<string> Languages()
        {
            try { return global::Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.Select(l => l.DisplayName).ToList(); }
            catch { return new List<string>(); }
        }

        public static bool OnlyEnglish()
        {
            try
            {
                var langs = global::Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages;
                return langs.All(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
            }
            catch { return true; }
        }

        /// <summary>
        /// Reads the picture with every language Windows has and keeps the best reading
        /// (a language that isn't English wins ties, since English recognition turns other scripts into gibberish).
        /// </summary>
        public static async Task<List<OcrLine>> ReadAsync(Bitmap bmp)
        {
            var sb = await ToSoftwareBitmapAsync(bmp);
            List<OcrLine> best = null;
            double bestScore = 0;
            var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var lang in global::Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.Take(6))
            {
                if (!tried.Add(lang.LanguageTag)) continue;
                var engine = global::Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(lang);
                if (engine == null) continue;
                var result = await engine.RecognizeAsync(sb);
                var lines = new List<OcrLine>();
                foreach (var line in result.Lines)
                {
                    float l = float.MaxValue, t = float.MaxValue, r = 0, b = 0;
                    foreach (var w in line.Words)
                    {
                        var wr = w.BoundingRect;
                        l = Math.Min(l, (float)wr.X); t = Math.Min(t, (float)wr.Y);
                        r = Math.Max(r, (float)(wr.X + wr.Width)); b = Math.Max(b, (float)(wr.Y + wr.Height));
                    }
                    string text = Translator.TidyOcr(line.Text);
                    if (text.Length == 0 || r <= l) continue;
                    lines.Add(new OcrLine { Text = text, Box = RectangleF.FromLTRB(l, t, r, b) });
                }
                double score = lines.Sum(x => x.Text.Count(char.IsLetter));
                if (!lang.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase)) score *= 1.5;
                if (best == null || score > bestScore) { best = lines; bestScore = score; }
            }
            return best ?? new List<OcrLine>();
        }

        static async Task<global::Windows.Graphics.Imaging.SoftwareBitmap> ToSoftwareBitmapAsync(Bitmap bmp)
        {
            byte[] png;
            using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); png = ms.ToArray(); }
            var stream = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            using (var writer = new global::Windows.Storage.Streams.DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(png);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            var decoder = await global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
            return await decoder.GetSoftwareBitmapAsync(global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
        }

        /// <summary>Cuts a part out of a screenshot and enlarges small text (recognition works better on bigger letters).</summary>
        public static Bitmap Crop(Bitmap shot, Rectangle area, out float enlarge)
        {
            area.Intersect(new Rectangle(0, 0, shot.Width, shot.Height));
            enlarge = 1f;
            if (area.Width < 4 || area.Height < 4) return null;
            if (Math.Max(area.Width, area.Height) < 1400) enlarge = 2f;
            uint max = 4000;
            try { max = global::Windows.Media.Ocr.OcrEngine.MaxImageDimension; } catch { }
            while (enlarge > 1f && Math.Max(area.Width, area.Height) * enlarge > max) enlarge -= 0.5f;
            var outBmp = new Bitmap((int)(area.Width * enlarge), (int)(area.Height * enlarge), PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(outBmp))
            {
                g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(shot, new Rectangle(0, 0, outBmp.Width, outBmp.Height), area, GraphicsUnit.Pixel);
            }
            return outBmp;
        }
    }
}
