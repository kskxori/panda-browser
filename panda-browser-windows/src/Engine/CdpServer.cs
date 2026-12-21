using System.Net;
using System.Text;

namespace PandaBrowser.Engine;

public sealed class CdpServer(int port, string appVersion)
{
    public async Task RunAsync(CancellationToken ct)
    {
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        using var reg = ct.Register(() => listener.Stop());

        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync();
            }
            catch (HttpListenerException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            int status = 200;
            string body;

            if (path is "/json/list" or "/json")
            {
                body = $$"""
                    [{"id":"page-1","type":"page","title":"about:blank","url":"about:blank","webSocketDebuggerUrl":"ws://127.0.0.1:{{port}}/devtools/page/1"}]
                    """;
            }
            else if (path is "/json/version" or "/")
            {
                body = $$"""
                    {"Browser":"panda-browser/{{appVersion}} (.NET 8 + WebView2)","Protocol-Version":"1.3","User-Agent":"panda-browser/{{appVersion}}","webSocketDebuggerUrl":"ws://127.0.0.1:{{port}}/devtools/browser/1"}
                    """;
            }
            else
            {
                status = 404;
                body = """{"error":"not found"}""";
            }

            var bytes = Encoding.UTF8.GetBytes(body + "\n");
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes, ct);
            ctx.Response.Close();
        }
    }
}
