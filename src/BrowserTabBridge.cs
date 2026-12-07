using System;
using System.Net;
using System.Threading.Tasks;

namespace YandexGamesGuard
{
    internal sealed class BrowserTabBridge : IDisposable
    {
        private readonly HttpListener _listener = new HttpListener();
        private readonly Func<string, bool> _shouldClose;

        public BrowserTabBridge(Func<string, bool> shouldClose)
        {
            _shouldClose = shouldClose;
            try
            {
                _listener.Prefixes.Add("http://127.0.0.1:47653/");
                _listener.IgnoreWriteExceptions = true;
                _listener.Start();
                ServeAsync();
            }
            catch (HttpListenerException ex)
            {
                Log.Write("Расширение браузера: не удалось открыть локальный порт. " + ex.Message);
                _listener.Close();
            }
        }

        private async void ServeAsync()
        {
            try
            {
                while (_listener.IsListening)
                {
                    HttpListenerContext context = await _listener.GetContextAsync().ConfigureAwait(false);
                    Reply(context);
                }
            }
            catch (ObjectDisposedException)
            {
                // The application is shutting down.
            }
            catch (HttpListenerException ex)
            {
                if (_listener.IsListening)
                    Log.Write("Расширение браузера: " + ex.Message);
            }
        }

        private void Reply(HttpListenerContext context)
        {
            HttpListenerRequest request = context.Request;
            HttpListenerResponse response = context.Response;
            try
            {
                if (request.HttpMethod != "GET" || request.Url.AbsolutePath != "/close-tab" ||
                    request.Headers["X-YGG-Extension"] != "1" ||
                    !IPAddress.IsLoopback(request.RemoteEndPoint.Address))
                {
                    response.StatusCode = 404;
                    return;
                }

                response.Headers["Cache-Control"] = "no-store";
                response.Headers["X-YGG-Bridge"] = "1";
                response.StatusCode = _shouldClose(request.QueryString["url"]) ? 204 : 403;
            }
            finally
            {
                response.ContentLength64 = 0;
                response.Close();
            }
        }

        public void Dispose()
        {
            _listener.Close();
        }
    }
}
