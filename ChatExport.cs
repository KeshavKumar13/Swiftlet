using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Swiftlet
{
    /// <summary>Saves a whole ChatGPT / Claude / Grok conversation as PDF, a web page, Markdown or text.</summary>
    static class ChatExport
    {
        /// <summary>The AI chat site the address is on ("ChatGPT", "Claude", "Grok"), or null.</summary>
        public static string SiteOf(string url)
        {
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https") return null;
            string h = u.Host.ToLowerInvariant();
            bool Is(string d) => h == d || h.EndsWith("." + d);
            if (Is("chatgpt.com") || Is("chat.openai.com")) return "ChatGPT";
            if (Is("claude.ai")) return "Claude";
            if (Is("grok.com")) return "Grok";
            return null;
        }

        class Message { public string Role, Md, Html; }

        class Chat
        {
            public string Site, Title, Url, How;
            public List<Message> Messages = new List<Message>();
        }

        static string Str(Dictionary<string, object> m, string k) => m != null && m.TryGetValue(k, out var v) ? v as string : null;

        static Chat Parse(Dictionary<string, object> d)
        {
            var c = new Chat { Site = Str(d, "site") ?? "AI", Title = Str(d, "title") ?? "Chat", Url = Str(d, "url") ?? "", How = Str(d, "how") };
            if (d.TryGetValue("messages", out var ms) && ms is object[] arr)
                foreach (var o in arr)
                    if (o is Dictionary<string, object> m)
                        c.Messages.Add(new Message { Role = Str(m, "role") == "user" ? "user" : "assistant", Md = Str(m, "md") ?? "", Html = Str(m, "html") ?? "" });
            return c;
        }

        /// <summary>Asks for the format and where to save, then writes the file. Returns the saved path, or null.</summary>
        public static async Task<string> SaveAsync(Form owner, Dictionary<string, object> data)
        {
            var chat = Parse(data);
            if (chat.Messages.Count == 0) return null;
            int n = chat.Messages.Count;
            string text = "Save “" + chat.Title + "” (" + n + (n == 1 ? " message" : " messages") + ") as:";
            if (chat.How == "page") text += "\n\nSwiftlet read this chat from the page, so pictures and very old messages may be missing.";
            int pick = Msg.Choose(owner, text, "Save chat", MessageBoxIcon.Question, "PDF", "Web page", "Markdown", "Text", "Cancel");
            if (pick < 0 || pick > 3) return null;
            string[] ext = { ".pdf", ".html", ".md", ".txt" };
            string[] filter = { "PDF document|*.pdf", "Web page|*.html", "Markdown|*.md", "Text file|*.txt" };
            string path;
            using (var dlg = new SaveFileDialog
            {
                Title = "Save chat",
                Filter = filter[pick],
                FileName = SafeName(chat.Site + " - " + chat.Title) + ext[pick],
                InitialDirectory = Directory.Exists(Downloads.Folder) ? Downloads.Folder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                OverwritePrompt = true
            })
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return null;
                path = dlg.FileName;
            }
            switch (pick)
            {
                case 0: await SavePdfAsync(owner, BuildHtml(chat, true), path); break;
                case 1: File.WriteAllText(path, BuildHtml(chat, false), new UTF8Encoding(false)); break;
                case 2: File.WriteAllText(path, BuildMarkdown(chat), new UTF8Encoding(false)); break;
                default: File.WriteAllText(path, BuildText(chat), new UTF8Encoding(true)); break;
            }
            return path;
        }

        static string SafeName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, ' ');
            s = Regex.Replace(s, @"[^\p{L}\p{N} ._-]", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim().Trim('.');
            if (s.Length > 90) s = s.Substring(0, 90).Trim();
            return s.Length == 0 ? "Chat" : s;
        }

        static string Who(Chat c, Message m) => m.Role == "user" ? "You" : c.Site;
        static string Stamp => DateTime.Now.ToString("d MMMM yyyy, HH:mm");

        static string BuildMarkdown(Chat c)
        {
            var sb = new StringBuilder();
            sb.Append("# ").Append(c.Title).Append("\n\n");
            sb.Append("*").Append(c.Site).Append(" chat");
            if (!string.IsNullOrEmpty(c.Url)) sb.Append(" · <").Append(c.Url).Append(">");
            sb.Append(" · saved ").Append(Stamp).Append(" with Swiftlet*\n\n---\n\n");
            foreach (var m in c.Messages)
                sb.Append("## ").Append(Who(c, m)).Append("\n\n").Append(m.Md.Trim()).Append("\n\n---\n\n");
            return sb.ToString();
        }

        static string BuildText(Chat c)
        {
            var sb = new StringBuilder();
            sb.Append(c.Title).Append("\r\n").Append(c.Site).Append(" chat · saved ").Append(Stamp).Append("\r\n");
            if (!string.IsNullOrEmpty(c.Url)) sb.Append(c.Url).Append("\r\n");
            sb.Append("\r\n");
            foreach (var m in c.Messages)
            {
                string who = Who(c, m);
                sb.Append(who).Append(":\r\n").Append(new string('-', who.Length + 1)).Append("\r\n");
                sb.Append(m.Md.Trim().Replace("\r\n", "\n").Replace("\n", "\r\n")).Append("\r\n\r\n");
            }
            return sb.ToString();
        }

        static string BuildHtml(Chat c, bool forPdf)
        {
            string E(string s) => WebUtility.HtmlEncode(s ?? "");
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">\n");
            sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
            sb.Append("<meta name=\"color-scheme\" content=\"light\">\n");
            sb.Append("<title>").Append(E(c.Title)).Append("</title>\n<style>\n").Append(Css).Append("\n</style></head><body>\n");
            sb.Append("<header><h1>").Append(E(c.Title)).Append("</h1><div class=\"meta\">").Append(E(c.Site)).Append(" chat · ")
              .Append(c.Messages.Count).Append(" messages · saved ").Append(E(Stamp));
            if (!string.IsNullOrEmpty(c.Url) && c.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                sb.Append(" · <a href=\"").Append(E(c.Url)).Append("\">open the original</a>");
            sb.Append("</div></header>\n<main>\n");
            foreach (var m in c.Messages)
            {
                bool you = m.Role == "user";
                sb.Append("<section class=\"msg ").Append(you ? "you" : "ai").Append("\"><div class=\"who\">").Append(E(Who(c, m))).Append("</div>");
                sb.Append("<div class=\"body\">").Append(string.IsNullOrEmpty(m.Html) ? "<p>" + E(m.Md).Replace("\n", "<br>") + "</p>" : m.Html).Append("</div></section>\n");
            }
            sb.Append("</main>\n<footer>Saved with Swiftlet</footer>\n</body></html>");
            return sb.ToString();
        }

        const string Css = @"
:root{--fg:#1f2328;--muted:#656d76;--line:#d8dee4;--you:#eef2ff;--code:#f6f8fa}
*{box-sizing:border-box}
body{margin:0;background:#fff;color:var(--fg);font:15px/1.6 'Segoe UI',system-ui,-apple-system,sans-serif}
header{max-width:860px;margin:0 auto;padding:36px 24px 8px;border-bottom:1px solid var(--line)}
h1{font-size:26px;line-height:1.25;margin:0 0 6px}
.meta{color:var(--muted);font-size:13px}
.meta a{color:#0969da}
main{max-width:860px;margin:0 auto;padding:8px 24px 32px}
.msg{padding:18px 0;border-bottom:1px solid #eef0f2;break-inside:auto}
.who{font-weight:700;font-size:13px;letter-spacing:.02em;text-transform:uppercase;color:var(--muted);margin-bottom:6px}
.msg.you .body{background:var(--you);border-radius:14px;padding:10px 16px;display:inline-block;max-width:100%}
.msg.you .who{color:#3b5bdb}
.body > :first-child{margin-top:0}.body > :last-child{margin-bottom:0}
p{margin:.6em 0}
h1,h2,h3,h4,h5,h6{line-height:1.3;margin:1.1em 0 .5em}
.body h1{font-size:1.5em}.body h2{font-size:1.3em}.body h3{font-size:1.15em}
a{color:#0969da;word-break:break-word}
code{font-family:Consolas,'Cascadia Mono',monospace;font-size:.9em;background:var(--code);padding:.1em .35em;border-radius:5px}
pre{background:var(--code);border:1px solid var(--line);border-radius:10px;padding:12px 14px;overflow:auto;white-space:pre-wrap;word-break:break-word;break-inside:avoid-page}
pre code{background:none;padding:0;font-size:13px;line-height:1.5}
pre .lang{font:12px 'Segoe UI',sans-serif;color:var(--muted);margin-bottom:6px}
blockquote{margin:.6em 0;padding:.1em 1em;border-left:4px solid var(--line);color:#424a53}
table{border-collapse:collapse;margin:.8em 0;display:block;overflow:auto;max-width:100%}
th,td{border:1px solid var(--line);padding:6px 10px;text-align:left;vertical-align:top}
th{background:#f6f8fa}
ul,ol{padding-left:1.6em;margin:.5em 0}
li{margin:.2em 0}
hr{border:0;border-top:1px solid var(--line);margin:1.2em 0}
footer{max-width:860px;margin:0 auto;padding:12px 24px 40px;color:var(--muted);font-size:12px}
@media print{body{font-size:12.5px}header{padding-top:0}main{padding-bottom:0}.msg{padding:12px 0}a{color:inherit}footer{display:none}}
";

        static Task<CoreWebView2Environment> pdfEnv;

        /// <summary>Turns the HTML into a PDF with an invisible page engine (its own profile, so dark-mode settings don't apply).</summary>
        static async Task SavePdfAsync(Form owner, string html, string path)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "swiftlet-chat-" + Guid.NewGuid().ToString("N") + ".html");
            File.WriteAllText(tmp, html, new UTF8Encoding(false));
            var wv = new WebView2 { Location = new Point(-6000, -6000), Size = new Size(1000, 800), TabStop = false };
            owner.Controls.Add(wv);
            try
            {
                if (pdfEnv == null || pdfEnv.IsFaulted || pdfEnv.IsCanceled) // a failed start is tried again next time
                    pdfEnv = CoreWebView2Environment.CreateAsync(null, Path.Combine(AppEnv.DataDir, "PdfProfile"), new CoreWebView2EnvironmentOptions());
                await wv.EnsureCoreWebView2Async(await pdfEnv);
                var core = wv.CoreWebView2;
                var loaded = new TaskCompletionSource<bool>();
                core.NavigationCompleted += (s, e) => loaded.TrySetResult(e.IsSuccess);
                core.Navigate(new Uri(tmp).AbsoluteUri);
                await Task.WhenAny(loaded.Task, Task.Delay(30000));
                var ps = core.Environment.CreatePrintSettings();
                ps.ShouldPrintBackgrounds = true;
                ps.ShouldPrintHeaderAndFooter = false;
                ps.MarginTop = ps.MarginBottom = 0.55;
                ps.MarginLeft = ps.MarginRight = 0.5;
                if (!await core.PrintToPdfAsync(path, ps)) throw new Exception("The PDF couldn't be made.");
            }
            finally
            {
                owner.Controls.Remove(wv);
                wv.Dispose();
                try { File.Delete(tmp); } catch { }
            }
        }
    }
}
