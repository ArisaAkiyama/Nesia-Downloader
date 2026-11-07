using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace NesiaDownloader.Services;

public interface IImageCacheService
{
    Task<Stream?> GetImageStreamAsync(string url, CancellationToken ct = default);
    Task<byte[]?> GetImageBytesAsync(string url, CancellationToken ct = default);
    Task<string?> GetBase64DataUrlAsync(string url, CancellationToken ct = default);
    string? GetCachedFilePath(string url);
}

public sealed class ImageCacheService : IImageCacheService
{
    private readonly string _cacheDir;
    private readonly HttpClient _httpClient;
    private readonly ConcurrentDictionary<string, Task<byte[]?>> _inFlightDownloads = new();

    public ImageCacheService()
    {
        _cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NesiaDownloader",
            "Thumbnails"
        );
        Directory.CreateDirectory(_cacheDir);

        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            SslOptions = new System.Net.Security.SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, _, _, _) => true
            },
            ConnectCallback = async (context, cancellationToken) =>
            {
                var entry = await System.Net.Dns.GetHostEntryAsync(context.DnsEndPoint.Host, System.Net.Sockets.AddressFamily.InterNetwork, cancellationToken);
                var ip = entry.AddressList.FirstOrDefault() ?? throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound);
                var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
                socket.NoDelay = true;
                try
                {
                    await socket.ConnectAsync(ip, context.DnsEndPoint.Port, cancellationToken);
                    return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };

        _httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        _httpClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        _httpClient.DefaultRequestHeaders.Add("Accept", "image/avif,image/webp,image/apng,image/svg+xml,image/*,*/*;q=0.8");
    }

    private string GetCacheFileName(string url)
    {
        var hashBytes = MD5.HashData(Encoding.UTF8.GetBytes(url));
        var hex = Convert.ToHexString(hashBytes).ToLowerInvariant();
        return Path.Combine(_cacheDir, $"{hex}.jpg");
    }

    public string? GetCachedFilePath(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var path = GetCacheFileName(url);
        return File.Exists(path) && new FileInfo(path).Length > 0 ? path : null;
    }

    public async Task<byte[]?> GetImageBytesAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        var cachedPath = GetCacheFileName(url);
        if (File.Exists(cachedPath))
        {
            try
            {
                var fi = new FileInfo(cachedPath);
                if (fi.Length > 0)
                {
                    return await File.ReadAllBytesAsync(cachedPath, ct);
                }
            }
            catch
            {
                // Fall through to download if reading file failed
            }
        }

        // Deduplicate concurrent requests for the exact same URL safely with byte[]
        return await _inFlightDownloads.GetOrAdd(url, async targetUrl =>
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, targetUrl);
                if (targetUrl.Contains("instagram.com", StringComparison.OrdinalIgnoreCase) || 
                    targetUrl.Contains("cdninstagram.com", StringComparison.OrdinalIgnoreCase) || 
                    targetUrl.Contains("fbcdn.net", StringComparison.OrdinalIgnoreCase))
                {
                    request.Headers.TryAddWithoutValidation("Referer", "https://www.instagram.com/");
                }
                else if (targetUrl.Contains("tiktokcdn.com", StringComparison.OrdinalIgnoreCase) || 
                         targetUrl.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase))
                {
                    request.Headers.TryAddWithoutValidation("Referer", "https://www.tiktok.com/");
                }
                else if (targetUrl.Contains("twimg.com", StringComparison.OrdinalIgnoreCase) || 
                         targetUrl.Contains("twitter.com", StringComparison.OrdinalIgnoreCase) || 
                         targetUrl.Contains("x.com", StringComparison.OrdinalIgnoreCase))
                {
                    request.Headers.TryAddWithoutValidation("Referer", "https://x.com/");
                }

                using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                byte[] bytes;

                if (response.IsSuccessStatusCode)
                {
                    bytes = await response.Content.ReadAsByteArrayAsync(ct);
                }
                else if (response.StatusCode == System.Net.HttpStatusCode.Forbidden || 
                         response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    // Retry once with clean headers and no Referer
                    using var retryReq = new HttpRequestMessage(HttpMethod.Get, targetUrl);
                    using var retryRes = await _httpClient.SendAsync(retryReq, HttpCompletionOption.ResponseHeadersRead, ct);
                    if (!retryRes.IsSuccessStatusCode)
                    {
                        return null;
                    }
                    bytes = await retryRes.Content.ReadAsByteArrayAsync(ct);
                }
                else
                {
                    return null;
                }

                if (bytes.Length == 0) return null;

                try
                {
                    await File.WriteAllBytesAsync(cachedPath, bytes, ct);
                }
                catch
                {
                    // Ignore disk cache write failure
                }

                return bytes;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ImageCacheService] Failed to load image from {targetUrl}: {ex.Message}");
                return null;
            }
            finally
            {
                _inFlightDownloads.TryRemove(targetUrl, out _);
            }
        });
    }

    public async Task<Stream?> GetImageStreamAsync(string url, CancellationToken ct = default)
    {
        var bytes = await GetImageBytesAsync(url, ct);
        return bytes != null && bytes.Length > 0 ? new MemoryStream(bytes) : null;
    }

    public async Task<string?> GetBase64DataUrlAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        // If already base64 data url or file url, return directly
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return url;
        }

        var bytes = await GetImageBytesAsync(url, ct);
        if (bytes == null || bytes.Length == 0) return null;

        return $"data:image/jpeg;base64,{Convert.ToBase64String(bytes)}";
    }
}
