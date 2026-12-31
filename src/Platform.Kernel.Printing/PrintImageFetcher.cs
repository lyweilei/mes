using System.Net;
using System.Net.Sockets;

namespace Platform.Kernel.Printing;

/// <summary>
/// 打印图片组件「地址」来源的拉取（ADR 0098，SSRF 防护）：只允许 http / https；连接时解析并校验目标地址，内网、回环、链路本地等一律拒绝
/// （校验发生在建立连接的那一刻，DNS 重绑定也绕不过）；不跟随重定向；限制超时与大小；内容必须是图片。拒绝与失败都按「没有这张图」处理，不泄露原因。
/// </summary>
internal sealed class PrintImageFetcher : IDisposable
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    private readonly HttpClient _client;

    public PrintImageFetcher()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(4),
            UseProxy = false,
            ConnectCallback = ConnectAsync,
        };
        _client = new HttpClient(handler) { Timeout = Timeout };
    }

    /// <summary>拉取图片；拒绝、失败、超限或不是图片返回 <see langword="null"/>。</summary>
    public async Task<byte[]?> FetchAsync(string url, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return null;
        }

        // HttpClient.Timeout 只管到响应头；服务器发完头后拖着不发正文也要能超时，所以请求加正文读取整体用一个超时令牌
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        var token = timeout.Token;
        try
        {
            using var response = await _client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBytes)
            {
                return null;
            }

            var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                using var buffer = new MemoryStream();
                var chunk = new byte[16 * 1024];
                int read;
                while ((read = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) > 0)
                {
                    if (buffer.Length + read > MaxBytes)
                    {
                        return null;
                    }

                    buffer.Write(chunk, 0, read);
                }

                var bytes = buffer.ToArray();
                return LooksLikeImage(bytes) ? bytes : null;
            }
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>是否可以连接的公网地址：拒绝回环、内网、链路本地、CGNAT、组播、保留与未指定地址（含映射到 IPv6 的 IPv4）。</summary>
    public static bool IsPublicAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6Multicast)
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            var uniqueLocal = (bytes[0] & 0xFE) == 0xFC;
            return !uniqueLocal && !address.IsIPv6LinkLocal && !address.IsIPv6SiteLocal && !address.IsIPv6Teredo;
        }

        var octets = address.GetAddressBytes();
        return octets[0] switch
        {
            0 or 10 or 127 => false,
            100 when octets[1] is >= 64 and <= 127 => false,
            169 when octets[1] == 254 => false,
            172 when octets[1] is >= 16 and <= 31 => false,
            192 when octets[1] == 168 => false,
            192 when octets[1] == 0 && octets[2] is 0 or 2 => false,
            198 when octets[1] is 18 or 19 => false,
            198 when octets[1] == 51 && octets[2] == 100 => false,
            203 when octets[1] == 0 && octets[2] == 113 => false,
            >= 224 => false,
            _ => true,
        };
    }

    /// <summary>文件头确认是 PNG / JPEG / GIF / WebP / BMP / SVG。</summary>
    public static bool LooksLikeImage(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8)
        {
            return false;
        }

        ReadOnlySpan<byte> png = [0x89, 0x50, 0x4E, 0x47];
        ReadOnlySpan<byte> jpeg = [0xFF, 0xD8, 0xFF];
        ReadOnlySpan<byte> gif = "GIF8"u8;
        ReadOnlySpan<byte> bmp = "BM"u8;
        ReadOnlySpan<byte> riff = "RIFF"u8;
        if (bytes.StartsWith(png) || bytes.StartsWith(jpeg) || bytes.StartsWith(gif) || bytes.StartsWith(bmp))
        {
            return true;
        }

        if (bytes.StartsWith(riff) && bytes.Length >= 12 && bytes[8..12].SequenceEqual("WEBP"u8))
        {
            return true;
        }

        var head = System.Text.Encoding.UTF8.GetString(bytes[..Math.Min(bytes.Length, 256)]).TrimStart('﻿', ' ', '\r', '\n', '\t');
        return head.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) || (head.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) && head.Contains("<svg", StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose() => _client.Dispose();

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
        var allowed = addresses.Where(IsPublicAddress).ToArray();
        if (allowed.Length == 0 || allowed.Length != addresses.Length)
        {
            // 只要解析结果里混有内网地址就整体拒绝，避免被攻击者控制的 DNS 轮询绕过
            throw new HttpRequestException("目标地址不允许访问。");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
