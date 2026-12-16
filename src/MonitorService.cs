using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace PinPulse
{
    internal sealed class MonitorService : IDisposable
    {
        private readonly Dictionary<string, CachedApiItem> cachedItems = new Dictionary<string, CachedApiItem>(StringComparer.OrdinalIgnoreCase);
        private readonly HardwareMonitor hardwareMonitor = new HardwareMonitor();

        public void Dispose() { hardwareMonitor.Dispose(); }

        public Task<MonitorContent> FetchAsync(AppConfig config, bool forceApiRefresh = false)
        {
            return Task.Factory.StartNew(delegate
            {
                return FetchConfiguredItems(config, forceApiRefresh);
            });
        }

        private const int MaxResponseBytes = 10 * 1024 * 1024;

        internal static byte[] DownloadBytes(ApiItemConfig item, int fallbackTimeoutSeconds, out string contentType)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            int timeoutSeconds = item.TimeoutSeconds > 0 ? item.TimeoutSeconds : fallbackTimeoutSeconds;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(item.Url);
            request.Method = String.IsNullOrEmpty(item.Method) ? "GET" : item.Method.ToUpperInvariant();
            request.Timeout = timeoutSeconds * 1000;
            request.ReadWriteTimeout = timeoutSeconds * 1000;
            request.UserAgent = "PinPulse/0.1";

            if (item.Headers != null)
            {
                foreach (KeyValuePair<string, string> pair in item.Headers)
                {
                    ApplyHeader(request, pair.Key, pair.Value);
                }
            }

            if (!String.IsNullOrEmpty(item.Body) && request.Method != "GET" && request.Method != "HEAD")
            {
                byte[] bytes = Encoding.UTF8.GetBytes(item.Body);
                if (String.IsNullOrEmpty(request.ContentType))
                {
                    request.ContentType = "application/json";
                }

                request.ContentLength = bytes.Length;
                using (Stream stream = request.GetRequestStream())
                {
                    stream.Write(bytes, 0, bytes.Length);
                }
            }

            WebResponse response;
            try
            {
                response = request.GetResponse();
            }
            catch (WebException ex)
            {
                if (ex.Response != null) ex.Response.Close();
                throw;
            }
            using (response)
            using (Stream stream = response.GetResponseStream())
            using (MemoryStream buffer = new MemoryStream())
            {
                contentType = response.ContentType ?? "";
                byte[] chunk = new byte[8192];
                int count;
                while ((count = stream.Read(chunk, 0, chunk.Length)) > 0)
                {
                    if (buffer.Length + count > MaxResponseBytes)
                        throw new InvalidOperationException("Response exceeds 10 MB.");
                    buffer.Write(chunk, 0, count);
                }
                return buffer.ToArray();
            }
        }

        private MonitorContent FetchConfiguredItems(AppConfig config, bool forceApiRefresh)
        {
            List<string> parts = new List<string>();
            MonitorContent result = new MonitorContent();
            DateTime now = DateTime.Now;
            List<ApiItemConfig> items = config.Items;
            List<string> layoutKeys = new List<string>();
            HashSet<string> activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Count; i++)
            {
                ApiItemConfig item = items[i];
                if (item == null || !item.Enabled)
                {
                    continue;
                }

                string id = item.EffectiveId(i);
                activeIds.Add(id);
                CachedApiItem cached;
                bool hasCache = cachedItems.TryGetValue(id, out cached);
                int intervalSeconds = item.IntervalSeconds > 0 ? item.IntervalSeconds : config.RefreshSeconds;
                bool shouldFetch = forceApiRefresh || !hasCache || cached.LastFetched.AddSeconds(intervalSeconds) <= now;
                if (shouldFetch)
                {
                    try
                    {
                        MonitorContent content = RenderItem(item, config.RequestTimeoutSeconds);
                        cached = new CachedApiItem();
                        content.RawResponse = "";
                        cached.Content = content;
                        cached.LastFetched = now;
                        cachedItems[id] = cached;
                        hasCache = true;
                    }
                    catch
                    {
                        if (!hasCache)
                        {
                            cached = new CachedApiItem();
                            cached.Content = new MonitorContent();
                            cached.Content.Text = item.DisplayName(i) + ": --";
                            cached.LastFetched = now;
                            cachedItems[id] = cached;
                            hasCache = true;
                        }
                        // Hardware can poll faster than API items. Rate-limit failed API attempts too.
                        cached.LastFetched = now;
                    }
                }

                if (hasCache && cached != null && cached.Content != null)
                {
                    parts.Add(cached.Content.Text);
                    layoutKeys.Add("item:" + id);
                    if (!config.IsDisplayFieldExcluded("item:" + id)) result.Images.AddRange(cached.Content.Images);
                }
            }

            if (cachedItems.Count != activeIds.Count)
            {
                List<string> removed = new List<string>();
                foreach (string id in cachedItems.Keys)
                    if (!activeIds.Contains(id)) removed.Add(id);
                foreach (string id in removed) cachedItems.Remove(id);
            }

            parts.AddRange(hardwareMonitor.Read(config));
            foreach (string key in HardwareConfig.Metrics)
                if (config.Hardware.IsEnabled(key)) layoutKeys.Add("hardware:" + key);
            if (parts.Count == 0)
            {
                throw new InvalidOperationException(Localization.Text(config, "ApiResponseNoItems"));
            }

            result.Text = DisplayLayout.Render(config.DisplayTemplate, config.ItemSeparator, config.DisplayRows, layoutKeys, parts, now, config.DisplayExcludedFields, result.GridRows);
            for (int i = 0; i < parts.Count; i++) if (!config.IsDisplayFieldExcluded(layoutKeys[i])) result.WrapItems.Add(parts[i]);
            return result;
        }

        internal static MonitorContent RenderItem(ApiItemConfig item, int fallbackTimeoutSeconds)
        {
            MonitorContent result = new MonitorContent();
            if (item == null) { result.Text = "--"; return result; }
            AppConfig.ApplyItemTypeDefaults(item);
            if (item.Type == ApiItemConfig.TypeHttpStatus)
            {
                result.Text = RenderHttpStatus(item, fallbackTimeoutSeconds, out result.RawResponse);
                return result;
            }
            string contentType;
            byte[] bytes = DownloadBytes(item, fallbackTimeoutSeconds, out contentType);
            if (contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || IsImage(bytes))
            {
                AddImage(result, bytes);
                result.RawResponse = contentType + " (" + bytes.Length + " bytes)";
                return result;
            }
            using (StreamReader reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true))
                result.RawResponse = reader.ReadToEnd();
            string rendered = JsonTemplateRenderer.Render(result.RawResponse, AppConfig.DecodeTextEscapes(item.Template));
            result.Text = Regex.Replace(rendered, @"!\[[^\]]*\]\(([^\s)]+)\)", delegate(Match match)
            {
                string source = match.Groups[1].Value;
                byte[] imageBytes;
                if (source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = source.IndexOf(',');
                    if (comma < 0 || !source.Substring(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase)
                        || source.Length > MaxResponseBytes * 4 / 3 + 1024)
                        throw new InvalidOperationException("Invalid image data URI.");
                    imageBytes = Convert.FromBase64String(source.Substring(comma + 1));
                }
                else
                {
                    Uri uri = new Uri(new Uri(item.Url), source);
                    if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                        throw new InvalidOperationException("Image URL must use HTTP or HTTPS.");
                    // Image hosts must not receive credentials from the API request.
                    ApiItemConfig imageItem = new ApiItemConfig();
                    imageItem.Url = uri.AbsoluteUri;
                    imageItem.Method = "GET";
                    imageItem.TimeoutSeconds = item.TimeoutSeconds;
                    imageBytes = DownloadBytes(imageItem, fallbackTimeoutSeconds, out contentType);
                }
                AddImage(result, imageBytes);
                return "";
            });
            return result;
        }

        private static bool IsImage(byte[] bytes)
        {
            return bytes.Length >= 12 &&
                ((bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4e && bytes[3] == 0x47) ||
                 (bytes[0] == 0xff && bytes[1] == 0xd8) ||
                 (bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F') ||
                 (bytes[0] == 'B' && bytes[1] == 'M'));
        }

        private static void AddImage(MonitorContent content, byte[] bytes)
        {
            if (bytes.Length > MaxResponseBytes) throw new InvalidOperationException("Image exceeds 10 MB.");
            using (System.Drawing.Bitmap image = MonitorContent.DecodeImage(bytes)) { }
            content.Images.Add(bytes);
        }

        private static string RenderHttpStatus(ApiItemConfig item, int fallbackTimeoutSeconds, out string rawResponse)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            int timeoutSeconds = item.TimeoutSeconds > 0 ? item.TimeoutSeconds : fallbackTimeoutSeconds;
            Stopwatch stopwatch = Stopwatch.StartNew();
            try
            {
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(item.Url);
                request.Method = "GET";
                request.Timeout = timeoutSeconds * 1000;
                request.ReadWriteTimeout = timeoutSeconds * 1000;
                request.UserAgent = "PinPulse/0.1";
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                {
                    stopwatch.Stop();
                    rawResponse = ((int)response.StatusCode).ToString() + " " + response.StatusDescription + " in " + stopwatch.ElapsedMilliseconds.ToString() + " ms";
                    return item.DisplayName(0) + " OK " + stopwatch.ElapsedMilliseconds.ToString() + "ms";
                }
            }
            catch (WebException ex)
            {
                stopwatch.Stop();
                HttpWebResponse response = ex.Response as HttpWebResponse;
                if (response != null)
                using (response)
                {
                    rawResponse = ((int)response.StatusCode).ToString() + " " + response.StatusDescription + " in " + stopwatch.ElapsedMilliseconds.ToString() + " ms";
                    return item.DisplayName(0) + " ERR " + ((int)response.StatusCode).ToString();
                }

                rawResponse = ex.Message;
                return item.DisplayName(0) + " ERR";
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                rawResponse = ex.Message;
                return item.DisplayName(0) + " ERR";
            }
        }

        private static void ApplyHeader(HttpWebRequest request, string key, string value)
        {
            if (String.IsNullOrEmpty(key) || value == null)
            {
                return;
            }

            if (String.Equals(key, "Accept", StringComparison.OrdinalIgnoreCase))
            {
                request.Accept = value;
            }
            else if (String.Equals(key, "Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                request.ContentType = value;
            }
            else if (String.Equals(key, "Referer", StringComparison.OrdinalIgnoreCase))
            {
                request.Referer = value;
            }
            else if (String.Equals(key, "User-Agent", StringComparison.OrdinalIgnoreCase))
            {
                request.UserAgent = value;
            }
            else
            {
                request.Headers[key] = value;
            }
        }


        private sealed class CachedApiItem
        {
            public MonitorContent Content;
            public DateTime LastFetched;
        }
    }
}
