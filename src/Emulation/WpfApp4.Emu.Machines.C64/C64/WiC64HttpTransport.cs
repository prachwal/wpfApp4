using System.Net;
using WpfApp4.Emu.Abstractions;
using System.Net.Sockets;

namespace WpfApp4.Emu.Machines.C64;

/// <summary>HTTP WiC64 z kontrolą adresu faktycznego połączenia i ograniczeniem odpowiedzi.</summary>
public sealed class WiC64HttpTransport(bool allowLocalTargets = false)
{
    private const int MaxExtendedResponseBytes = 16 * 1024 * 1024;
    private const int MaxRedirects = 8;

    public async Task<byte[]> SendAsync(Uri uri, byte[]? postData, CancellationToken cancellationToken, bool extended = false, bool legacy = false)
    {
        int maxResponseBytes = extended ? MaxExtendedResponseBytes : 65535;
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            Credentials = null,
            ConnectCallback = ConnectAsync
        };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        for (int redirects = 0; ; redirects++)
        {
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                throw new HttpRequestException("Unsupported URL scheme.");
            using var request = new HttpRequestMessage(postData is null ? HttpMethod.Get : HttpMethod.Post, uri);
            request.Headers.UserAgent.ParseAdd(legacy ? "ESP32HTTPClient" : "WiC64/2.0.0 (ESP32)");
            if (postData is not null)
            {
                var part = new ByteArrayContent(postData);
                part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
                var form = new MultipartFormDataContent("WiC64-Binary-Data");
                form.Add(part, "data");
                request.Content = form;
            }
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                if (redirects >= MaxRedirects) throw new HttpRequestException("Too many redirects.");
                uri = new Uri(uri, location);
                if (response.StatusCode == HttpStatusCode.SeeOther ||
                    (postData is not null && response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect)) postData = null;
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > maxResponseBytes) throw new HttpRequestException("Response too large.");
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[4096];
            int count;
            while ((count = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) != 0)
            {
                if (buffer.Length + count > maxResponseBytes) throw new HttpRequestException("Response too large.");
                buffer.Write(chunk, 0, count);
            }
            return buffer.ToArray();
        }
    }

    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        Socket socket = await ConnectSocketAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, allowLocalTargets, cancellationToken).ConfigureAwait(false);
        return new NetworkStream(socket, ownsSocket: true);
    }

    internal static async Task<Socket> ConnectSocketAsync(string host, int port, bool allowLocalTargets, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
        HashSet<IPAddress> local = allowLocalTargets ? [] : HostNetworkPolicy.LocalAddresses();
        Exception? lastError = null;
        foreach (var original in addresses)
        {
            var address = HostNetworkPolicy.Normalize(original);
            if (!allowLocalTargets && HostNetworkPolicy.IsLocalTarget(address, local)) continue;
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken).ConfigureAwait(false);
                return socket;
            }
            catch (SocketException ex) { lastError = ex; socket.Dispose(); }
            catch { socket.Dispose(); throw; }
        }
        throw new HttpRequestException("No permitted address could be connected.", lastError);
    }

}
