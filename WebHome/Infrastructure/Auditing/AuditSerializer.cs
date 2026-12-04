using System.Collections;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace WebHome.Infrastructure.Auditing
{
    /// <summary>
    /// 將 Action 參數 / 結果轉成稽核用的字串：遮罩敏感欄位、略過檔案與串流內容、限制長度。
    /// </summary>
    public static partial class AuditSerializer
    {
        public const int MaxParametersLength = 4000;
        private const string Masked = "***";

        [GeneratedRegex(@"password|passwd|pwd|secret|token|captcha|codedigit|twofactor|privatekey|pkcs|pin$", RegexOptions.IgnoreCase)]
        private static partial Regex SensitiveName();

        /// <summary>欄位 / 參數名稱是否屬於須遮罩的敏感資料（密碼、金鑰、驗證碼等）。</summary>
        public static bool IsSensitive(string name) => SensitiveName().IsMatch(name);

        internal static JsonSerializerOptions JsonOptions => _options;

        private static readonly JsonSerializerOptions _options = new()
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // 中文直接可讀
            ReferenceHandler = ReferenceHandler.IgnoreCycles,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            MaxDepth = 16,
            Converters =
            {
                new FormFileConverter(),
                new FormFileCollectionConverter(),
                new FormCollectionConverter(),
                new SummaryConverter<Stream>(s => $"[stream]"),
                new SummaryConverter<byte[]>(b => $"[binary {b.Length} bytes]"),
                new SummaryConverter<XmlNode>(x => Truncate(x.OuterXml, 500)!),
            },
        };

        /// <summary>
        /// 序列化 Action 參數，敏感欄位以 *** 取代。
        /// </summary>
        public static string? SerializeArguments(IDictionary<string, object?> arguments)
        {
            var root = new JsonObject();
            foreach (var (name, value) in arguments)
            {
                if (value == null || value is CancellationToken)
                {
                    continue;
                }

                if (SensitiveName().IsMatch(name))
                {
                    root[name] = Masked;
                    continue;
                }

                try
                {
                    root[name] = JsonSerializer.SerializeToNode(value, value.GetType(), _options);
                }
                catch (Exception ex)
                {
                    root[name] = $"[{value.GetType().Name}: {ex.GetType().Name}]";
                }
            }

            if (root.Count == 0)
            {
                return null;
            }

            Mask(root);
            return Truncate(root.ToJsonString(_options), MaxParametersLength);
        }

        /// <summary>
        /// 描述 Action 結果，供 ResultInfo 欄位使用；<paramref name="failed"/> 回傳結果本身是否表示失敗
        /// （舊程式常以 200 + <c>Json(new { result = false, message })</c> 回報失敗）。
        /// </summary>
        public static string? DescribeResult(IActionResult? result, out bool failed, out string? failureMessage)
        {
            failed = false;
            failureMessage = null;

            switch (result)
            {
                case null:
                    return null;
                case FileResult file:
                    return Truncate($"File: {file.FileDownloadName}", 1024);
                // AlertMessage.cshtml 以字串 Model 顯示提示（成功或失敗皆有，如「資料錯誤!!」「資料已修改!!」），一併記下
                case ViewResult view:
                    return Truncate($"View: {view.ViewName}{(view.Model is string viewMessage ? $" ({viewMessage})" : null)}", 1024);
                case PartialViewResult partial:
                    return Truncate($"PartialView: {partial.ViewName}{(partial.Model is string partialMessage ? $" ({partialMessage})" : null)}", 1024);
                case RedirectResult redirect:
                    return Truncate($"Redirect: {redirect.Url}", 1024);
                case RedirectToActionResult redirectToAction:
                    return Truncate($"Redirect: {redirectToAction.ControllerName}/{redirectToAction.ActionName}", 1024);
                case JsonResult json:
                    return DescribeJson(json.Value, out failed, out failureMessage);
                case ContentResult content:
                    return Truncate($"Content: {content.Content}", 1024);
                case ObjectResult obj:
                    return DescribeJson(obj.Value, out failed, out failureMessage);
                default:
                    return result is IStatusCodeActionResult { StatusCode: not null } status
                        ? $"{result.GetType().Name}: {status.StatusCode}"
                        : result.GetType().Name;
            }
        }

        public static string? DescribeModelState(ModelStateDictionary modelState)
        {
            if (modelState.IsValid)
            {
                return null;
            }

            var errors = modelState
                .Where(s => s.Value?.Errors.Count > 0)
                .Select(s => $"{s.Key}: {String.Join(" / ", s.Value!.Errors.Select(e => e.ErrorMessage ?? e.Exception?.Message))}");
            return String.Join("; ", errors);
        }

        public static string? Truncate(string? value, int maxLength)
            => value == null || value.Length <= maxLength ? value : value[..(maxLength - 3)] + "...";

        private static string? DescribeJson(object? value, out bool failed, out string? failureMessage)
        {
            failed = false;
            failureMessage = null;

            // 查詢結果清單不需要記，也避免為了截斷而序列化大量資料
            if (value == null || (value is IEnumerable && value is not string && value is not IDictionary))
            {
                return value?.GetType().Name;
            }

            try
            {
                var node = JsonSerializer.SerializeToNode(value, value.GetType(), _options);
                if (node is JsonObject obj)
                {
                    var flag = obj.FirstOrDefault(p => p.Key.Equals("result", StringComparison.OrdinalIgnoreCase)
                                                    || p.Key.Equals("success", StringComparison.OrdinalIgnoreCase)).Value;
                    if (flag is JsonValue v && v.TryGetValue(out bool ok) && !ok)
                    {
                        failed = true;
                        failureMessage = obj.FirstOrDefault(p => p.Key.Equals("message", StringComparison.OrdinalIgnoreCase)).Value?.ToString();
                    }
                    Mask(obj);
                }
                return Truncate(node?.ToJsonString(_options), 1024);
            }
            catch (Exception ex)
            {
                return $"[{value.GetType().Name}: {ex.GetType().Name}]";
            }
        }

        private static void Mask(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var key in obj.Select(p => p.Key).ToList())
                    {
                        if (SensitiveName().IsMatch(key))
                        {
                            if (obj[key] != null)
                            {
                                obj[key] = Masked;
                            }
                        }
                        else
                        {
                            Mask(obj[key]);
                        }
                    }
                    break;
                case JsonArray array:
                    foreach (var item in array)
                    {
                        Mask(item);
                    }
                    break;
            }
        }

        private sealed class SummaryConverter<T>(Func<T, string> describe) : JsonConverter<T>
        {
            public override bool CanConvert(Type typeToConvert) => typeof(T).IsAssignableFrom(typeToConvert);
            public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(describe(value));
        }

        private sealed class FormFileConverter : JsonConverter<IFormFile>
        {
            public override bool CanConvert(Type typeToConvert) => typeof(IFormFile).IsAssignableFrom(typeToConvert);
            public override IFormFile Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
            public override void Write(Utf8JsonWriter writer, IFormFile value, JsonSerializerOptions options)
                => writer.WriteStringValue($"[file {value.FileName} {value.Length} bytes]");
        }

        private sealed class FormFileCollectionConverter : JsonConverter<IFormFileCollection>
        {
            public override bool CanConvert(Type typeToConvert) => typeof(IFormFileCollection).IsAssignableFrom(typeToConvert);
            public override IFormFileCollection Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
            public override void Write(Utf8JsonWriter writer, IFormFileCollection value, JsonSerializerOptions options)
            {
                writer.WriteStartArray();
                foreach (var file in value)
                {
                    writer.WriteStringValue($"[file {file.FileName} {file.Length} bytes]");
                }
                writer.WriteEndArray();
            }
        }

        private sealed class FormCollectionConverter : JsonConverter<IFormCollection>
        {
            public override bool CanConvert(Type typeToConvert) => typeof(IFormCollection).IsAssignableFrom(typeToConvert);
            public override IFormCollection Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
            public override void Write(Utf8JsonWriter writer, IFormCollection value, JsonSerializerOptions options)
            {
                writer.WriteStartObject();
                foreach (var (key, values) in value)
                {
                    writer.WriteString(key, values.ToString());
                }
                if (value.Files.Count > 0)
                {
                    writer.WritePropertyName("$files");
                    JsonSerializer.Serialize(writer, value.Files, options);
                }
                writer.WriteEndObject();
            }
        }
    }
}
