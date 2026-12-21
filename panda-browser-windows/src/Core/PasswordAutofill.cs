using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace PandaBrowser.Core;

public static class PasswordAutofill
{
    public const string CaptureScript = """
        (() => {
          if (window.__pandaPassHooked) return;
          window.__pandaPassHooked = true;

          const getOrigin = () => {
            try { return location.origin || ''; } catch (_) { return ''; }
          };

          const findUsername = (root, pwEl) => {
            const inputs = Array.from((root || document).querySelectorAll('input'));
            const pwIdx = inputs.indexOf(pwEl);
            let best = '';
            for (let i = (pwIdx >= 0 ? pwIdx - 1 : inputs.length - 1); i >= 0; --i) {
              const el = inputs[i];
              if (el.offsetParent === null && el.type !== 'hidden') continue;
              const t = (el.type || 'text').toLowerCase();
              if (t === 'email' || t === 'text' || t === 'tel') {
                const v = (el.value || '').trim();
                if (v) { best = v; break; }
              }
            }
            if (!best) {
              try { best = sessionStorage.getItem('__panda_last_user') || ''; } catch (_) {}
            }
            return best;
          };

          document.addEventListener('input', (e) => {
            const el = e.target;
            if (el && el.tagName === 'INPUT') {
              const t = (el.type || 'text').toLowerCase();
              if ((t === 'email' || t === 'text' || t === 'tel') &&
                  el.value && el.value.trim().length > 0 && el.value.length < 200) {
                try { sessionStorage.setItem('__panda_last_user', el.value.trim()); } catch (_) {}
              }
            }
          }, true);

          const tryCapture = (scope) => {
            const pws = Array.from((scope || document).querySelectorAll('input[type="password"]'));
            for (const pw of pws) {
              const pass = pw.value || '';
              if (!pass) continue;
              const origin = getOrigin();
              if (!origin.startsWith('http://') && !origin.startsWith('https://')) continue;
              const user = findUsername(pw.form || scope || document, pw);
              try {
                if (window.chrome && window.chrome.webview) {
                  window.chrome.webview.postMessage(JSON.stringify({
                    type: 'capture',
                    origin: origin,
                    username: user,
                    password: pass
                  }));
                  return;
                }
              } catch (_) {}
            }
          };

          document.addEventListener('submit', (e) => tryCapture(e.target), true);
          document.addEventListener('click', (e) => {
            const btn = e.target && e.target.closest
              ? e.target.closest('button, input[type="submit"], [role="button"]')
              : null;
            if (btn) tryCapture(btn.closest('form') || document);
          }, true);
          document.addEventListener('keydown', (e) => {
            if (e.key === 'Enter' && e.target && e.target.tagName === 'INPUT' &&
                (e.target.type || '').toLowerCase() === 'password') {
              tryCapture(e.target.closest('form') || document);
            }
          }, true);
        })();
        """;

    public static async Task TryAutofillAsync(CoreWebView2 core, string username, string password)
    {
        var userJson = JsonSerializer.Serialize(username);
        var passJson = JsonSerializer.Serialize(password);

        var script = $$"""
            (() => {
              const setNativeValue = (el, value) => {
                const proto = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value');
                if (proto && proto.set) proto.set.call(el, value);
                else el.value = value;
                el.dispatchEvent(new Event('input', { bubbles: true }));
                el.dispatchEvent(new Event('change', { bubbles: true }));
              };

              const pw = document.querySelector('input[type="password"]');
              if (!pw) return false;
              const inputs = Array.from((pw.form || document).querySelectorAll('input'));
              const pwIdx = inputs.indexOf(pw);
              for (let i = pwIdx - 1; i >= 0; --i) {
                const el = inputs[i];
                const t = (el.type || 'text').toLowerCase();
                if (t === 'email' || t === 'text' || t === 'tel') {
                  if (!el.value) setNativeValue(el, {{userJson}});
                  break;
                }
              }
              if (!pw.value) setNativeValue(pw, {{passJson}});
              return true;
            })();
            """;

        await core.ExecuteScriptAsync(script);
    }
}
