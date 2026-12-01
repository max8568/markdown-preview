using Microsoft.Web.WebView2.Core;

namespace MdPreview;

static class DocumentImages
{
    public static string Register(CoreWebView2 core, string documentPath)
    {
        string origin = $"https://doc-{Guid.NewGuid():N}.local";
        core.AddWebResourceRequestedFilter(origin + "/*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.Document);
        core.WebResourceRequested += async (_, e) =>
        {
            using var deferral = e.GetDeferral();
            e.Response = await GetResponseAsync(core.Environment, e, documentPath);
        };
        return origin + "/image";
    }

    static async Task<CoreWebView2WebResourceResponse> GetResponseAsync(
        CoreWebView2Environment environment, CoreWebView2WebResourceRequestedEventArgs e, string documentPath)
    {
        try
        {
            var uri = new Uri(e.Request.Uri);
            const string queryPrefix = "?src=";
            if (e.ResourceContext == CoreWebView2WebResourceContext.Image && e.Request.Method == "GET" &&
                uri.AbsolutePath == "/image" && uri.Query.StartsWith(queryPrefix, StringComparison.Ordinal))
            {
                string source = Uri.UnescapeDataString(uri.Query[queryPrefix.Length..]);
                string? path = DocumentPaths.ResolveRelativeLocalPath(documentPath, source);
                string? mimeType = Path.GetExtension(path)?.ToLowerInvariant() switch
                {
                    ".avif" => "image/avif",
                    ".bmp" => "image/bmp",
                    ".gif" => "image/gif",
                    ".ico" => "image/x-icon",
                    ".jpg" or ".jpeg" or ".jfif" => "image/jpeg",
                    ".png" or ".apng" => "image/png",
                    ".svg" => "image/svg+xml",
                    ".webp" => "image/webp",
                    _ => null
                };
                if (path != null && mimeType != null)
                {
                    byte[] bytes = await File.ReadAllBytesAsync(path);
                    return environment.CreateWebResourceResponse(new MemoryStream(bytes, writable: false), 200, "OK",
                        $"Content-Type: {mimeType}\r\nX-Content-Type-Options: nosniff");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            // 缺少圖片或路徑無法讀取時，讓預覽顯示原本的替代文字。
        }
        return environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "");
    }
}
