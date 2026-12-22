using System;
using System.Net.Http;
using System.Threading.Tasks;

namespace ThreadPoolBench;

// A GET through SocketsHttpHandler over HTTP/1.1, reading the whole response. Each closed-loop worker keeps a
// connection of its own busy, since the handler opens as many as there are requests in flight. Over HTTPS it accepts
// any server certificate, since the servers it measures make theirs self-signed.
internal sealed class HttpScenario : IDisposable {
    private readonly HttpClient client;
    private readonly Uri url;

    public HttpScenario(Uri url) {
        this.url = url;
        var handler = new SocketsHttpHandler();
        if (url.Scheme == Uri.UriSchemeHttps) {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }
        this.client = new HttpClient(handler);
    }

    public Task RunOnceAsync() {
        return this.client.GetByteArrayAsync(this.url);
    }

    public void Dispose() {
        this.client.Dispose();
    }
}
