using CommonLib.Core.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace WebHome.Helper
{
    public static class VirtualPathUtility
    {
        public static String ToAbsolute(this String path)
        {
            return path.Replace("~", Properties.Settings.Default.ApplicationPath);
        }

        // 將 imgSrc 檔案讀入並轉為 data URI (data:image/xxx;base64,...)；檔案不存在時退回原 URL 型式
        public static String GetImageMimeSrc(this String imgSrc)
        {
            try
            {
                var filePath = WebHome.Startup.MapPath("~/" + imgSrc);
                if (System.IO.File.Exists(filePath))
                {
                    var mime = System.IO.Path.GetExtension(filePath).ToLowerInvariant() switch
                    {
                        ".png" => "image/png",
                        ".jpg" or ".jpeg" => "image/jpeg",
                        ".gif" => "image/gif",
                        ".bmp" => "image/bmp",
                        ".svg" => "image/svg+xml",
                        ".webp" => "image/webp",
                        _ => "application/octet-stream",
                    };
                    return $"data:{mime};base64,{Convert.ToBase64String(System.IO.File.ReadAllBytes(filePath))}";
                }
            }
            catch (Exception ex)
            {
                FileLogger.Logger.Error(ex);
            }

            return ModelExtension.Properties.AppSettings.Default.HostUrl + ToAbsolute("~/" + imgSrc);
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<String, (DateTime LastWrite, String Css)> _styleCache = new();
        private static readonly System.Text.RegularExpressions.Regex _cssUrlPattern = new(
            @"url\(\s*(['""]?)(?!data:|https?:|//|/|#)([^'"")]+)\1\s*\)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

        // 將 <link href="..."> 指定的樣式檔讀入，輸出為 <style>...</style>；
        // href 可為 "../App_Themes/x.css?1.1"、"~/App_Themes/x.css"、"/App_Themes/x.css" 等型式，皆以 wwwroot 為根解析。
        // 檔案不存在或讀取失敗時退回原 <link> 輸出。
        public static Microsoft.AspNetCore.Html.IHtmlContent GetInlineStyle(this String href)
        {
            try
            {
                var relPath = ResolveWebRootRelative(href);
                if (relPath != null && relPath.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
                {
                    var webRoot = System.IO.Path.GetFullPath(WebHome.Startup.MapPath("~/"));
                    var filePath = System.IO.Path.GetFullPath(WebHome.Startup.MapPath("~/" + relPath));
                    // 防止 ../ 逃出 wwwroot
                    if (filePath.StartsWith(webRoot, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(filePath))
                    {
                        var lastWrite = System.IO.File.GetLastWriteTimeUtc(filePath);
                        if (!_styleCache.TryGetValue(filePath, out var cached) || cached.LastWrite != lastWrite)
                        {
                            cached = (lastWrite, RewriteCssUrls(System.IO.File.ReadAllText(filePath), relPath));
                            _styleCache[filePath] = cached;
                        }
                        return new Microsoft.AspNetCore.Html.HtmlString($"<style type=\"text/css\">\r\n{cached.Css}\r\n</style>");
                    }
                }
            }
            catch (Exception ex)
            {
                FileLogger.Logger.Error(ex);
            }

            return new Microsoft.AspNetCore.Html.HtmlString(
                $"<link href=\"{System.Net.WebUtility.HtmlEncode(href)}\" rel=\"stylesheet\" type=\"text/css\" />");
        }

        // 去除 query/fragment、~/、前導 ../ ./ /，以及 ApplicationPath 前綴，取得相對 wwwroot 的路徑
        private static String? ResolveWebRootRelative(String? href)
        {
            if (String.IsNullOrWhiteSpace(href))
                return null;

            var path = href.Trim();
            var cut = path.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0)
                path = path.Substring(0, cut);

            if (path.Contains("://"))
                return null;

            if (path.StartsWith("~/"))
                return path.Substring(2);

            var appPath = Properties.Settings.Default.ApplicationPath?.TrimEnd('/');
            if (!String.IsNullOrEmpty(appPath) && path.StartsWith(appPath + "/", StringComparison.OrdinalIgnoreCase))
                path = path.Substring(appPath.Length);

            while (true)
            {
                if (path.StartsWith("../")) path = path.Substring(3);
                else if (path.StartsWith("./")) path = path.Substring(2);
                else if (path.StartsWith("/")) path = path.Substring(1);
                else break;
            }

            return path.Length > 0 ? path : null;
        }

        // CSS 內相對 url(...) 原本相對於 css 檔所在目錄，內嵌後改為絕對網址；並避免內容提前關閉 </style>
        private static String RewriteCssUrls(String css, String cssRelPath)
        {
            var dir = cssRelPath.Contains('/') ? cssRelPath.Substring(0, cssRelPath.LastIndexOf('/') + 1) : "";
            var hostUrl = ModelExtension.Properties.AppSettings.Default.HostUrl;

            css = _cssUrlPattern.Replace(css, m =>
            {
                var segments = new List<String>();
                foreach (var seg in (dir + m.Groups[2].Value.Trim()).Split('/'))
                {
                    if (seg == "..") { if (segments.Count > 0) segments.RemoveAt(segments.Count - 1); }
                    else if (seg != "." && seg.Length > 0) segments.Add(seg);
                }
                return $"url('{hostUrl}{ToAbsolute("~/" + String.Join("/", segments))}')";
            });

            return css.Replace("</", "<\\/");
        }

    }
}
