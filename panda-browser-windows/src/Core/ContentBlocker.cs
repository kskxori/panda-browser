using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace PandaBrowser.Core;

public static class ContentBlocker
{
    // Ported directly from src/content_blocker.cpp (15 ad & tracker domains)
    private static readonly string[] BlockedHosts =
    [
        "doubleclick.net",
        "googlesyndication.com",
        "googleadservices.com",
        "google-analytics.com",
        "googletagmanager.com",
        "scorecardresearch.com",
        "amazon-adsystem.com",
        "taboola.com",
        "outbrain.com",
        "criteo.com",
        "criteo.net",
        "pubmatic.com",
        "rubiconproject.com",
        "adnxs.com",
        "hotjar.com",
        "sentry.io",
    ];

    public const string ForceDarkCss = """
        html {
          filter: invert(0.92) hue-rotate(180deg) !important;
          background-color: #111317 !important;
        }
        img, video, picture, svg, canvas, [style*="background-image"] {
          filter: invert(1) hue-rotate(180deg) !important;
        }
        """;

    public const string ReaderModeScript = """
        (() => {
          if (document.getElementById('__panda_reader_root')) {
            location.reload();
            return;
          }
          const cand = document.querySelector('article, main, [role="main"], .post-content, .article-body') || document.body;
          const title = document.title || location.hostname;
          const clone = cand ? cand.cloneNode(true) : document.createElement('div');
          clone.querySelectorAll('script,style,noscript,iframe,nav,aside,footer,header,form').forEach(e => e.remove());
          document.head.innerHTML = `<meta charset="utf-8"><title>${title} — Reader</title><style>
            body{background:#12151b;color:#e5e7eb;font-family:Georgia,serif;line-height:1.72;margin:0;padding:36px 20px;}
            #__panda_reader_root{max-width:740px;margin:0 auto;}
            h1{font-family:system-ui,sans-serif;font-size:28px;line-height:1.25;margin-bottom:20px;color:#f9fafb;}
            img{max-width:100%;height:auto;border-radius:6px;}
            a{color:#60a5fa;}
            pre,code{background:#1d222c;padding:2px 6px;border-radius:4px;overflow-x:auto;}
            .panda-exit{font-family:system-ui,sans-serif;font-size:13px;background:#2563eb;color:#fff;border:none;border-radius:6px;padding:6px 12px;cursor:pointer;margin-bottom:20px;}
          </style>`;
          document.body.innerHTML = `<div id="__panda_reader_root"><button class="panda-exit" onclick="location.reload()">Exit Reader Mode</button><h1>${title}</h1></div>`;
          document.getElementById('__panda_reader_root').appendChild(clone);
        })();
        """;

    public static bool ShouldBlockUrl(string url)
    {
        if (string.IsNullOrEmpty(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host;
        if (string.IsNullOrEmpty(host)) return false;

        foreach (var blocked in BlockedHosts)
        {
            if (host.Equals(blocked, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + blocked, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static string BuildStyleInjectionScript(string elementId, string cssText, bool enabled)
    {
        var idJson = JsonSerializer.Serialize(elementId);
        if (!enabled || string.IsNullOrWhiteSpace(cssText))
        {
            return $"(() => {{ const el = document.getElementById({idJson}); if (el) el.remove(); }})();";
        }

        var cssJson = JsonSerializer.Serialize(cssText);
        return $$"""
            (() => {
              let el = document.getElementById({{idJson}});
              if (!el) {
                el = document.createElement('style');
                el.id = {{idJson}};
                (document.head || document.documentElement).appendChild(el);
              }
              el.textContent = {{cssJson}};
            })();
            """;
    }

    public static async Task ApplyDynamicStylesAsync(
        CoreWebView2 core,
        bool forceDark,
        string customUserCss)
    {
        await core.ExecuteScriptAsync(BuildStyleInjectionScript("__panda_force_dark", ForceDarkCss, forceDark));
        if (!string.IsNullOrWhiteSpace(customUserCss))
        {
            await core.ExecuteScriptAsync(BuildStyleInjectionScript("__panda_user_css", customUserCss, true));
        }
    }

    public static async Task TriggerReaderModeAsync(CoreWebView2 core)
    {
        await core.ExecuteScriptAsync(ReaderModeScript);
    }
}
