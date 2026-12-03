using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VK_UI3.Services.Yandex
{
    /// <summary>
    /// Клиент API Яндекс.Музыки в режиме веб-клиента.
    /// <para>
    /// Веб-версия music.yandex.ru авторизуется в api.music.yandex.net через cookie
    /// сессии (<c>Session_id</c>/<c>sessionid2</c>), поэтому мы повторяем её запросы:
    /// заголовок <c>Cookie</c> + <c>x-yandex-music-client: YandexMusicWebNext/1.0.0</c>
    /// + <c>x-yandex-music-multi-auth-user-id</c>. Если есть OAuth-токен — дополнительно
    /// шлём <c>Authorization: OAuth ...</c>.
    /// </para>
    /// </summary>
    public class YandexMusicApi : IDisposable
    {
        private const string ApiHost = "api.music.yandex.net";
        private const string ApiBase = "https://" + ApiHost;
        private const string WebClientName = "YandexMusicWebNext/1.0.0";
        private const string WebUserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/158.0.0.0 Safari/537.36 Edg/158.0.0.0";

        private readonly YandexAuthService _auth;
        private readonly HttpClient _http;

        /// <summary>
        /// Диагностический лог HTTP-обмена: (метод, url, статус, тело-фрагмент).
        /// Подписывается тестовой страницей, чтобы видеть реальные ответы API.
        /// </summary>
        public event Action<string> RequestLogged;

        private void LogRequest(string method, string url, int status, string body)
        {
            try
            {
                // Полные ответы без обрезки — нужны для отладки API.
                RequestLogged?.Invoke($"{method} {url} → {status}\n{body}");
            }
            catch
            {
                // Логирование не должно ломать запросы.
            }
        }

        public YandexMusicApi(YandexAuthService auth)
        {
            _auth = auth ?? throw new ArgumentNullException(nameof(auth));

            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                AllowAutoRedirect = true
            };

            _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        }

        public sealed class YandexTrack
        {
            /// <summary>trackId в формате <c>id:albumId</c>.</summary>
            public string Id { get; init; }
            public string Title { get; init; }
            public string Artists { get; init; }
            public long? DurationMs { get; init; }
            /// <summary>Длительность превью (если трек недоступен без Плюса).</summary>
            public long? PreviewDurationMs { get; init; }
            /// <summary>Доступен ли трек полностью.</summary>
            public bool Available { get; init; }
            /// <summary>Только для подписчиков Плюс.</summary>
            public bool PremiumOnly { get; init; }

            public string Display => string.IsNullOrWhiteSpace(Artists)
                ? Title
                : $"{Artists} — {Title}";
        }

        public sealed class DownloadInfoVariant
        {
            public string Codec { get; init; }
            public int? BitrateKbps { get; init; }
            public string Container { get; init; }
            public string DownloadInfoUrl { get; init; }
        }

        public sealed class StreamResult
        {
            public string Url { get; init; }
            public string Codec { get; init; }
            public int? BitrateKbps { get; init; }
            public string Quality { get; init; }
            public IReadOnlyList<string> AllUrls { get; init; } = Array.Empty<string>();
        }

        /// <summary>
        /// Проверяет сессию через <c>/account/about</c>. Возвращает профиль.
        /// </summary>
        public async Task<YandexProfile> GetAccountAsync(CancellationToken ct = default)
        {
            var url = $"{ApiBase}/account/about";
            var json = await GetJsonAsync(url, referer: "https://music.yandex.ru/", ct: ct);
            var result = GetResult(json);

            var uid = TryGetLong(result, "uid")?.ToString() ?? TryGetString(result, "uid");
            var displayName = TryGetString(result, "displayName")
                              ?? TryGetString(result, "display_name")
                              ?? TryGetString(result, "login")
                              ?? _auth.Login;

            return new YandexProfile
            {
                Uid = uid,
                DisplayName = displayName
            };
        }

        /// <summary>Поиск треков.</summary>
        public async Task<IReadOnlyList<YandexTrack>> SearchTracksAsync(string query, int limit = 8, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(query))
                return Array.Empty<YandexTrack>();

            var url = $"{ApiBase}/search?text={Uri.EscapeDataString(query)}&type=track&page=0&nocorrect=false";
            var json = await GetJsonAsync(url, referer: "https://music.yandex.ru/", ct: ct);
            var result = GetResult(json);

            var tracks = new List<YandexTrack>();

            // Возможны две схемы:
            // 1) { tracks: { results: [ TrackDto... ] } }              (веб-API)
            // 2) { results: [ { type, track: TrackDto, ... } ] }        (azy.java / uxy.java)
            // Плюс общий случай: массив прямо в корне.
            JsonElement items;
            if (result.ValueKind == JsonValueKind.Object &&
                result.TryGetProperty("tracks", out var tracksNode) &&
                tracksNode.ValueKind == JsonValueKind.Object &&
                tracksNode.TryGetProperty("results", out var nested) &&
                nested.ValueKind == JsonValueKind.Array)
            {
                items = nested;
            }
            else if (result.ValueKind == JsonValueKind.Object &&
                     result.TryGetProperty("results", out var rootResults) &&
                     rootResults.ValueKind == JsonValueKind.Array)
            {
                items = rootResults;
            }
            else if (result.ValueKind == JsonValueKind.Array)
            {
                items = result;
            }
            else
            {
                return tracks;
            }

            foreach (var item in items.EnumerateArray())
            {
                if (tracks.Count >= Math.Max(1, limit))
                    break;

                if (item.ValueKind != JsonValueKind.Object)
                    continue;

                // Вариант 2: обёртка с полем "track".
                JsonElement trackNode = item;
                if (item.TryGetProperty("track", out var t) && t.ValueKind == JsonValueKind.Object)
                    trackNode = t;

                // Не трек (артист/альбом/плейлист) — пропускаем: у него нет albums+title одновременно.
                if (!trackNode.TryGetProperty("title", out _) ||
                    !trackNode.TryGetProperty("id", out _))
                {
                    continue;
                }

                var track = ParseTrack(trackNode);
                if (track != null)
                    tracks.Add(track);
            }

            return tracks;
        }

        /// <summary>
        /// Список вариантов потока трека: <c>GET tracks/{trackId}/download-info</c>.
        /// <para>
        /// Как в оригинале (<see href="DownloadInfoApi">DownloadInfoApi.java</see>):
        /// путь <c>tracks/{trackId}/download-info</c>, query <c>direct</c>/<c>preview</c>.
        /// Формат trackId — <c>id:albumId</c> (для чистого id сервер тоже принимает).
        /// </para>
        /// </summary>
        public async Task<IReadOnlyList<DownloadInfoVariant>> GetDownloadInfoAsync(string trackId, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(trackId))
                throw new ArgumentException("Не задан trackId", nameof(trackId));

            var url = $"{ApiBase}/tracks/{Uri.EscapeDataString(trackId)}/download-info?direct=false&preview=false";
            var json = await GetJsonAsync(url, referer: "https://music.yandex.ru/", ct: ct);
            var result = GetResult(json);

            // Ответ: массив { codec, bitrateInKbps, downloadInfoUrl, container, gain }
            if (result.ValueKind != JsonValueKind.Array)
                return Array.Empty<DownloadInfoVariant>();

            var list = new List<DownloadInfoVariant>();
            foreach (var item in result.EnumerateArray())
            {
                list.Add(new DownloadInfoVariant
                {
                    Codec = TryGetString(item, "codec"),
                    BitrateKbps = (int?)TryGetLong(item, "bitrateInKbps"),
                    Container = TryGetString(item, "container"),
                    DownloadInfoUrl = TryGetString(item, "downloadInfoUrl")
                });
            }

            return list;
        }

        /// <summary>
        /// Диагностика: показывает, какие ключи/заголовки реально уйдут в API.
        /// <para>
        /// Повторяет логику <c>wj4.j()</c> + <c>lg8.B()</c> из Android-клиента:
        /// cookie сессии (или <c>Authorization: OAuth ...</c>) + заголовки веб-клиента.
        /// Значения cookie и токена маскируются.
        /// </para>
        /// </summary>
        public YandexRequestDiagnostics DescribeRequest(string url = null, string referer = "https://music.yandex.ru/")
        {
            url ??= $"{ApiBase}/account/about";

            var cookies = _auth.GetCookies();
            var oauth = _auth.GetAuthorizationHeader();
            var uid = _auth.MultiAuthUid;

            var headers = new List<KeyValuePair<string, string>>
            {
                new("Accept", "*/*"),
                new("Accept-Language", "ru"),
                new("User-Agent", WebUserAgent),
                new("X-Yandex-Music-Client", WebClientName),
                new("X-Yandex-Music-Without-Invocation-Info", "1")
            };

            if (!string.IsNullOrWhiteSpace(uid))
                headers.Add(new("X-Yandex-Music-Multi-Auth-User-Id", uid));

            if (!string.IsNullOrWhiteSpace(referer))
            {
                headers.Add(new("Referer", referer));
                headers.Add(new("Origin", "https://music.yandex.ru"));
                headers.Add(new("X-Retpath-Y", referer));
            }

            if (!string.IsNullOrWhiteSpace(oauth))
                headers.Add(new("Authorization", MaskSecret(oauth)));

            // Cookie показываем как список имён + маскированные значения.
            var cookieParts = new List<string>(cookies.Count);
            foreach (var kv in cookies)
                cookieParts.Add($"{kv.Key}={MaskSecret(kv.Value)}");

            return new YandexRequestDiagnostics
            {
                Url = url,
                HasCookieSession = _auth.IsAuthorized,
                CookieCount = cookies.Count,
                HasOAuthToken = !string.IsNullOrWhiteSpace(oauth),
                MultiAuthUid = uid,
                Headers = headers,
                CookieHeaderMasked = cookieParts.Count == 0 ? "(нет cookie)" : string.Join("; ", cookieParts)
            };
        }

        /// <summary>
        /// Возвращает «сырой» вариант запроса в виде curl (для отладки в консоли).
        /// Значения cookie/токена маскируются, чтобы не утекали в лог.
        /// </summary>
        public string BuildCurl(string url, string referer = "https://music.yandex.ru/")
        {
            var diag = DescribeRequest(url, referer);
            var sb = new System.Text.StringBuilder();
            sb.Append("curl -s \"").Append(diag.Url).Append("\"");

            if (diag.CookieCount > 0)
                sb.Append(" \\\n  -H \"Cookie: ").Append(diag.CookieHeaderMasked).Append('"');

            foreach (var h in diag.Headers)
                sb.Append(" \\\n  -H \"").Append(h.Key).Append(": ").Append(h.Value).Append('"');

            return sb.ToString();
        }

        /// <summary>
        /// Проверяет, что download-info возвращает подписанные сервером ссылки,
        /// и показывает, какие параметры подписи пришли (key/sign/expires).
        /// </summary>
        public async Task<YandexDownloadInfoDiagnostics> InspectDownloadInfoAsync(string trackId, CancellationToken ct = default)
        {
            var variants = await GetDownloadInfoAsync(trackId, ct);
            var result = new YandexDownloadInfoDiagnostics
            {
                TrackId = trackId,
                VariantCount = variants.Count
            };

            var best = variants
                .Where(v => !string.IsNullOrWhiteSpace(v.DownloadInfoUrl))
                .OrderByDescending(v => v.BitrateKbps ?? 0)
                .FirstOrDefault();

            if (best == null)
                return result;

            result.Codec = best.Codec;
            result.BitrateKbps = best.BitrateKbps;
            result.Container = best.Container;
            result.DownloadInfoUrl = best.DownloadInfoUrl;

            try
            {
                // downloadInfoUrl — подписанная storage/CDN-ссылка, авторизация ей не нужна.
                using var request = new HttpRequestMessage(HttpMethod.Get, best.DownloadInfoUrl);
                request.Headers.TryAddWithoutValidation("User-Agent", WebUserAgent);
                request.Headers.TryAddWithoutValidation("Accept", "*/*");
                using var response = await _http.SendAsync(request, ct);
                var body = await response.Content.ReadAsStringAsync(ct);

                result.DownloadInfoStatus = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    var urls = ExtractUrls(body);
                    result.UrlCount = urls.Count;
                    result.SampleUrl = urls.FirstOrDefault();
                    result.SignatureKeys = ExtractSignatureKeys(result.SampleUrl);
                    if (urls.Count == 0)
                        result.Error = "downloadInfoUrl вернул 200, но ссылок <url> нет. Тело: " + Truncate(body, 300);
                }
                else
                {
                    result.Error = $"downloadInfoUrl → {(int)response.StatusCode}: " + Truncate(body, 300);
                }
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
            }

            return result;
        }

        /// <summary>
        /// Резолвит прямую ссылку на аудио.
        /// <para>
        /// Путь как в оригинале (<c>OldFileInfoApi</c>/<c>FileInfoApi</c>):
        /// </para>
        /// <list type="number">
        ///   <item><c>GET tracks/{trackId}/download-info</c> → массив вариантов с <c>downloadInfoUrl</c>;</item>
        ///   <item>из <c>downloadInfoUrl</c> берём готовые <c>ts</c> (hex unix) и <c>sign</c> — они уже подписаны сервером;</item>
        ///   <item><c>GET get-file-info</c> с этими <c>ts</c>/<c>sign</c> → <c>downloadInfo.url</c> (прямой незашифрованный URL).</item>
        /// </list>
        /// <para>
        /// Именно так работает Android-клиент: <c>downloadInfoUrl</c> отдаёт XML с <b>зашифрованным</b>
        /// <c>path</c> (OpenSSL «Salted__»), который без ключа не открыть, поэтому настоящий файл
        /// запрашивается через <c>get-file-info</c>.
        /// </para>
        /// </summary>
        public async Task<StreamResult> ResolveStreamAsync(string trackId, CancellationToken ct = default)
        {
            Exception lastError = null;

            // 0) Самый надёжный путь без Плюса: download-info?direct=true отдаёт
            //    готовую ссылку на strm.yandex.net (mp3, отдаётся по Range без авторизации).
            try
            {
                var viaDirect = await ResolveViaDirectAsync(trackId, ct);
                if (viaDirect != null)
                    return viaDirect;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            try
            {
                var viaFileInfo = await ResolveViaFileInfoAsync(trackId, ct);
                if (viaFileInfo != null)
                    return viaFileInfo;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            // Резерв: если get-file-info не сработал — пробуем «сырой» downloadInfoUrl (XML host+path).
            try
            {
                var viaDownloadInfo = await ResolveViaDownloadInfoAsync(trackId, ct);
                if (viaDownloadInfo != null)
                    return viaDownloadInfo;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            throw lastError ?? new InvalidOperationException(
                "Не удалось получить ссылку на аудио (download-info не вернул downloadInfoUrl; " +
                "проверьте сессию/Плюс и формат trackId id:albumId)");
        }

        /// <summary>
        /// Резервный путь: читает «сырой» <c>downloadInfoUrl</c> (XML с host+path).
        /// <para>
        /// Внимание: <c>path</c> в этом XML <b>зашифрован</b> (OpenSSL AES, префикс «Salted__»),
        /// поэтому прямая ссылка по нему обычно отдаёт 401. Метод оставлен для диагностики
        /// и на случай, если сервер начнёт возвращать незашифрованный путь.
        /// </para>
        /// </summary>
        /// <summary>
        /// Прямой путь без Плюса: <c>GET tracks/{id}/download-info?direct=true&preview=false</c>
        /// возвращает готовую ссылку на <c>strm.yandex.net/music-v2/raw/...</c>.
        /// Файл отдаётся по Range без авторизации (HTTP 206), но с
        /// <c>Content-Type: application/octet-stream</c> — поэтому для MediaPlayer его
        /// нужно сохранять в локальный файл с расширением (см. страницу), а не давать URL напрямую.
        /// </summary>
        private async Task<StreamResult> ResolveViaDirectAsync(string trackId, CancellationToken ct)
        {
            var url = $"{ApiBase}/tracks/{Uri.EscapeDataString(trackId)}/download-info?direct=true&preview=false";
            var json = await GetJsonAsync(url, referer: "https://music.yandex.ru/", ct: ct);
            var result = GetResult(json);

            if (result.ValueKind != JsonValueKind.Array)
                return null;

            var urls = new List<string>();
            string codec = null;
            int? bitrate = null;
            string container = null;

            foreach (var item in result.EnumerateArray())
            {
                var u = TryGetString(item, "downloadInfoUrl");
                if (string.IsNullOrWhiteSpace(u))
                    continue;

                if (!urls.Contains(u))
                    urls.Add(u);

                if (codec == null) codec = TryGetString(item, "codec");
                if (bitrate == null) bitrate = (int?)TryGetLong(item, "bitrateInKbps");
                if (container == null) container = TryGetString(item, "container");
            }

            if (urls.Count == 0)
                return null;

            return new StreamResult
            {
                Url = urls[0],
                Codec = codec,
                BitrateKbps = bitrate,
                Quality = container,
                AllUrls = urls
            };
        }

        private async Task<StreamResult> ResolveViaDownloadInfoAsync(string trackId, CancellationToken ct)
        {
            var variants = await GetDownloadInfoAsync(trackId, ct);
            var variant = variants
                .Where(v => !string.IsNullOrWhiteSpace(v.DownloadInfoUrl))
                .OrderByDescending(v => v.BitrateKbps ?? 0)
                .FirstOrDefault();

            if (variant == null)
                return null;

            // downloadInfoUrl — уже подписанная сервером ссылка (storage/CDN).
            // Ей не нужны наши cookie/OAuth: шлём только UA.
            using var request = new HttpRequestMessage(HttpMethod.Get, variant.DownloadInfoUrl);
            request.Headers.TryAddWithoutValidation("User-Agent", WebUserAgent);
            request.Headers.TryAddWithoutValidation("Accept", "*/*");
            using var response = await _http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            LogRequest("GET(downloadInfoUrl)", variant.DownloadInfoUrl, (int)response.StatusCode, body);

            if (!response.IsSuccessStatusCode)
                return null;

            // Ответ — XML: <download-info><host>mds.storage.yandex.net</host><path>/rmusic/...</path>...
            // Готовый URL аудио = https://<host><path>. (Как в оригинале: host+path → storage.)
            var urls = ExtractUrls(body);

            var host = ExtractXmlTag(body, "host");
            var path = ExtractXmlTag(body, "path");
            if (!string.IsNullOrWhiteSpace(host) && !string.IsNullOrWhiteSpace(path))
            {
                var fileUrl = path.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? path
                    : $"https://{host}{path}";
                if (!urls.Contains(fileUrl))
                    urls.Insert(0, fileUrl);
            }

            if (urls.Count == 0)
                return null;

            return new StreamResult
            {
                Url = urls[0],
                Codec = variant.Codec,
                BitrateKbps = variant.BitrateKbps,
                Quality = variant.Container,
                AllUrls = urls
            };
        }

        /// <summary>MD5 в hex-нижнем регистре (для sign в get-file-info).</summary>
        private static string Md5Hex(string input)
        {
            using var md5 = MD5.Create();
            var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(input));
            var sb = new StringBuilder(hash.Length * 2);
            foreach (var b in hash)
                sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        /// <summary>Достаёт значение простого XML-тега, например <c><host>...</c>.</summary>
        private static string ExtractXmlTag(string body, string tag)
        {
            if (string.IsNullOrWhiteSpace(body))
                return null;

            var open = "<" + tag + ">";
            var close = "</" + tag + ">";
            var start = body.IndexOf(open, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
                return null;

            start += open.Length;
            var end = body.IndexOf(close, start, StringComparison.OrdinalIgnoreCase);
            if (end < 0)
                return null;

            return WebUtility.HtmlDecode(body.Substring(start, end - start)).Trim();
        }

        /// <summary>
        /// Основной путь — <c>GET get-file-info</c> (как <c>OldFileInfoApi</c> в Android-клиенте).
        /// <para>
        /// Параметры: <c>trackId</c>, <c>codecs</c>, <c>transports</c>, <c>quality</c>,
        /// <c>ts</c> (long, unix-секунды) и <c>sign</c>. Ключевой момент:
        /// <c>ts</c> и <c>sign</c> <b>не вычисляются</b> — они уже приходят в query
        /// <c>downloadInfoUrl</c> (например <c>...&sign=0941...&ts=6b1160b7</c>,
        /// где <c>6b1160b7</c> — hex-представление unix-времени). Мы их переиспользуем.
        /// </para>
        /// <para>
        /// Ответ: <c>{ "downloadInfo": { "quality","codec","bitrate","transport","key","url","urls":[...] } }</c>.
        /// <c>url</c> — прямой незашифрованный адрес файла на storage (в отличие от
        /// зашифрованного <c>path</c> из XML downloadInfoUrl).
        /// </para>
        /// </summary>
        /// <summary>
        /// Ключ подписи file-info из Android-клиента (<c>config.secretStorageKey</c>,
        /// подтверждено байткодом <c>x69.A</c>: const-string "p93jhgh689SBReK6ghtw62").
        /// </summary>
        public const string FileInfoSecretKey = "p93jhgh689SBReK6ghtw62";

        /// <summary>
        /// Набор кодеков, который запрашивает Android-клиент.
        /// <para>
        /// Порядок взят из лога рабочего веб-запроса и подтверждён подписью:
        /// <c>flac,aac,he-aac,mp3,flac-mp4,aac-mp4,he-aac-mp4</c>.
        /// В <c>sign</c> кодеки склеиваются <b>без запятых</b>, в этом же порядке.
        /// </para>
        /// </summary>
        public const string FileInfoCodecs = "flac,aac,he-aac,mp3,flac-mp4,aac-mp4,he-aac-mp4";

        /// <summary>Транспорт, который запрашивает Android-клиент для file-info.</summary>
        public const string FileInfoTransport = "encraw";

        /// <summary>OAuth client_id Яндекс.Музыки (из Android-клиента).</summary>
        public const string MusicClientId = "23cabbbdc6cd418abb4b39c32c41195d";

        /// <summary>Значение качества по умолчанию для file-info (не требует Плюс).</summary>
        public const string FileInfoDefaultQuality = "lq";

        /// <summary>
        /// Основной путь — как в Android-клиенте (<c>x69.A</c> + <c>FileInfoApi</c>):
        /// <c>GET resources/v2/file-info</c> с <b>самостоятельно вычисленной</b> подписью.
        /// <para>
        /// Подпись (<c>sign</c>) считается так (восстановлено из байткода <c>x69.A</c>):
        /// <code>
        /// data = ts + trackId + quality + codecs.Replace(",", "") + "encraw";
        /// sign = Base64(HMACSHA256(key = "p93jhgh689SBReK6ghtw62", data)).TrimEnd('=');
        /// </code>
        /// Ответ — <c>{ trackId, quality, codec, bitrate, transport, key, urls:[...] }</c>.
        /// Ссылки из <c>urls</c> отдаются по Range без авторизации.
        /// </para>
        /// </summary>
        private async Task<StreamResult> ResolveViaFileInfoAsync(string trackId, CancellationToken ct)
        {
            // quality: Android-клиент шлёт "auto"/"lq"/"nq"/"hq" (см. x69.n0). Для веб-API
            // рабочий и не требующий Плюс вариант — "lq". Берём его по умолчанию.
            const string quality = "lq";

            var unixTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var sign = BuildFileInfoSign(trackId, quality, FileInfoCodecs, unixTs);

            // Новый endpoint (resources/v2/file-info) — как у веба и Android.
            // Порядок параметров в query не важен — sign считается по значениям.
            var newUrl = $"{ApiBase}/resources/v2/file-info?ts={unixTs}" +
                         $"&trackId={Uri.EscapeDataString(trackId)}" +
                         $"&quality={Uri.EscapeDataString(quality)}" +
                         $"&codecs={Uri.EscapeDataString(FileInfoCodecs)}" +
                         "&transports=encraw" +
                         $"&sign={Uri.EscapeDataString(sign)}";

            // Старый endpoint get-file-info — та же подпись и параметры.
            var oldUrl = $"{ApiBase}/get-file-info?trackId={Uri.EscapeDataString(trackId)}" +
                         $"&codecs={Uri.EscapeDataString(FileInfoCodecs)}" +
                         "&transports=encraw" +
                         $"&quality={Uri.EscapeDataString(quality)}" +
                         $"&ts={unixTs}" +
                         $"&sign={Uri.EscapeDataString(sign)}";

            // Сервер может ограничивать endpoint по клиенту (web vs android),
            // поэтому пробуем оба профиля заголовков на обоих endpoint'ах.
            foreach (var androidClient in new[] { true, false })
            {
                foreach (var url in new[] { newUrl, oldUrl })
                {
                    var res = await TryFileInfoRequestAsync(url, androidClient, ct);
                    if (res != null)
                        return res;
                }
            }

            return null;
        }

        /// <summary>
        /// Считает <c>sign</c> для file-info: HMAC-SHA256(base64) от
        /// <c>ts + trackId + quality + codecs(без запятых) + "encraw"</c>, хвостовые '=' убираются.
        /// </summary>
        public static string BuildFileInfoSign(string trackId, string quality, string codecsCsv, long unixTs)
        {
            var codecs = (codecsCsv ?? string.Empty).Replace(",", string.Empty);
            var data = unixTs.ToString(System.Globalization.CultureInfo.InvariantCulture)
                       + trackId + quality + codecs + "encraw";

            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(FileInfoSecretKey));
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
            var b64 = Convert.ToBase64String(hash);
            return b64.TrimEnd('=');
        }

        /// <summary>
        /// Выполняет запрос file-info и разбирает ответ (urls/url + codec/bitrate/quality).
        /// <para>
        /// <paramref name="androidClient"/> = true — шлём профиль заголовков Android-клиента
        /// (<c>X-Yandex-Music-Client: YandexMusicAndroid</c>), иначе — веб-профиль.
        /// </para>
        /// </summary>
        private async Task<StreamResult> TryFileInfoRequestAsync(
            string url, bool androidClient, CancellationToken ct)
        {
            try
            {
                var json = await GetJsonAsync(url, referer: "https://music.yandex.ru/",
                    ct: ct, androidClient: androidClient);
                var result = GetResult(json);
                if (result.ValueKind != JsonValueKind.Object)
                    return null;

                // Ответ: { trackId, quality, codec, bitrate, transport, key, urls:[...] }
                // либо { downloadInfo: { ... } }.
                var info = result;
                if (result.TryGetProperty("downloadInfo", out var di) && di.ValueKind == JsonValueKind.Object)
                    info = di;

                var urls = new List<string>();

                var directUrl = TryGetString(info, "url");
                if (!string.IsNullOrWhiteSpace(directUrl))
                    urls.Add(directUrl);

                if (info.TryGetProperty("urls", out var urlsArr) && urlsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var u in urlsArr.EnumerateArray())
                    {
                        if (u.ValueKind == JsonValueKind.String)
                        {
                            var s = u.GetString();
                            if (!string.IsNullOrWhiteSpace(s) && !urls.Contains(s))
                                urls.Add(s);
                        }
                    }
                }

                if (urls.Count == 0)
                    CollectJsonUrls(result, urls);

                if (urls.Count == 0)
                    return null;

                return new StreamResult
                {
                    Url = urls[0],
                    Codec = TryGetString(info, "codec"),
                    BitrateKbps = (int?)TryGetLong(info, "bitrate"),
                    Quality = TryGetString(info, "quality"),
                    AllUrls = urls
                };
            }
            catch (Exception ex)
            {
                LogRequest("file-info error", url, 0, ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Приводит <c>ts</c> из downloadInfoUrl к unix-секундам.
        /// Обычно это hex (напр. <c>6b1160b7</c> → 1796300983); если hex-разбор не даёт
        /// правдоподобного времени — пробуем как десятичное число.
        /// </summary>
        private static long ParseUnixTs(string tsRaw)
        {
            tsRaw = tsRaw?.Trim() ?? string.Empty;

            // hex → long
            if (long.TryParse(tsRaw, System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var hex) &&
                hex > 1_000_000_000 && hex < 10_000_000_000)
                return hex;

            // decimal → long
            if (long.TryParse(tsRaw, out var dec))
                return dec;

            // fallback: текущее время
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        private static Dictionary<string, string> ParseQuery(string url)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(url))
                return map;

            var q = url.IndexOf('?');
            if (q < 0)
                return map;

            var end = url.IndexOf('#', q);
            var query = end > q ? url.Substring(q + 1, end - q - 1) : url.Substring(q + 1);

            foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=');
                if (eq <= 0)
                    continue;
                map[pair.Substring(0, eq)] = Uri.UnescapeDataString(pair.Substring(eq + 1));
            }

            return map;
        }

        private async Task<JsonElement> GetJsonAsync(string url, string referer, CancellationToken ct,
            bool androidClient = false)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            ApplyCookies(request, referer, androidClient);
            if (!androidClient)
                request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");

            using var response = await _http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            LogRequest("GET", url, (int)response.StatusCode, body);

            if (!response.IsSuccessStatusCode)
            {
                var code = (int)response.StatusCode;
                var hint = code == 401
                    ? "Сессия недействительна — войдите заново."
                    : code == 403
                        ? "Доступ запрещён (возможно, нужна подписка Плюс)."
                        : null;

                throw new YandexApiException(
                    $"{(url.Contains("/account/about") ? "account/about" : url)} → {code} {(hint ?? string.Empty)} {Truncate(body, 240)}",
                    code);
            }

            try
            {
                using var doc = JsonDocument.Parse(body);
                return doc.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new YandexApiException($"Ответ не JSON: {Truncate(body, 200)}", 200);
            }
        }

        /// <summary>
        /// Добавляет к запросу заголовки авторизации как в оригинале:
        /// при наличии OAuth-токена — <c>Authorization: OAuth ...</c> (как <c>lg8.B()</c> из <c>wj4.j()</c>),
        /// иначе — cookie веб-сессии. Смешивать не нужно: невалидная веб-сессия ломает токен-запрос.
        /// </summary>
        private void ApplyCookies(HttpRequestMessage request, string referer, bool androidClient = false)
        {
            // Шлём И cookie, И OAuth-токен (если есть). Раньше был "или/или", из-за чего
            // премиум-аккаунт получал 403 not-allowed: Плюс проверяется по cookie-сессии
            // (Session_id/sessionid2), а не только по токену.
            var cookieHeader = _auth.GetCookieHeader();
            if (!string.IsNullOrWhiteSpace(cookieHeader))
                request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);

            var oauth = _auth.GetAuthorizationHeader();
            if (!string.IsNullOrWhiteSpace(oauth))
                request.Headers.TryAddWithoutValidation("Authorization", oauth);

            request.Headers.TryAddWithoutValidation("Accept", "*/*");
            request.Headers.TryAddWithoutValidation("Accept-Language", "ru");
            request.Headers.TryAddWithoutValidation("User-Agent", WebUserAgent);
            request.Headers.TryAddWithoutValidation("X-Yandex-Music-Client",
                androidClient ? "YandexMusicAndroid" : WebClientName);
            if (!androidClient)
                request.Headers.TryAddWithoutValidation("X-Yandex-Music-Without-Invocation-Info", "1");

            var uid = _auth.MultiAuthUid;
            if (!string.IsNullOrWhiteSpace(uid))
                request.Headers.TryAddWithoutValidation("X-Yandex-Music-Multi-Auth-User-Id", uid);

            if (!string.IsNullOrWhiteSpace(referer))
            {
                request.Headers.TryAddWithoutValidation("Referer", referer);
                request.Headers.TryAddWithoutValidation("Origin", "https://music.yandex.ru");
                request.Headers.TryAddWithoutValidation("X-Retpath-Y", referer);
            }
        }

        private static JsonElement GetResult(JsonElement root)
        {
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("result", out var result))
                return result;
            return root;
        }

        /// <summary>
        /// Разбирает TrackDto (см. <c>TrackDto.java</c>): <c>id</c>, <c>title</c>, <c>albums[].id</c>,
        /// <c>artists[].name</c>, <c>durationMs</c>, <c>available</c>, <c>availableForPremiumUsers</c>.
        /// </summary>
        private static YandexTrack ParseTrack(JsonElement item)
        {
            // id в TrackDto — строка (или число); берём оба варианта.
            var id = TryGetString(item, "id") ?? TryGetLong(item, "id")?.ToString();

            var albumId = TryGetFirstAlbumId(item);

            // API принимает "trackId:albumId". Собираем, если оба известны.
            string fullId;
            if (!string.IsNullOrWhiteSpace(id) && albumId.HasValue)
                fullId = $"{id}:{albumId.Value}";
            else
                fullId = id;

            if (string.IsNullOrWhiteSpace(fullId))
                return null;

            var title = TryGetString(item, "title") ?? TryGetString(item, "titleShort") ?? "(без названия)";

            // artists — массив объектов { id, name, ... } (or1.java)
            var artists = TryGetString(item, "artists");
            if (string.IsNullOrWhiteSpace(artists) &&
                item.TryGetProperty("artists", out var artistsArr) &&
                artistsArr.ValueKind == JsonValueKind.Array)
            {
                artists = string.Join(", ", artistsArr.EnumerateArray()
                    .Select(a => TryGetString(a, "name"))
                    .Where(n => !string.IsNullOrWhiteSpace(n)));
            }

            // available=false означает полную недоступность; availableForPremiumUsers — ограничение Плюсом.
            var available = !item.TryGetProperty("available", out var avail) || avail.ValueKind != JsonValueKind.False;
            var premiumOnly = item.TryGetProperty("availableForPremiumUsers", out var prem) && prem.ValueKind == JsonValueKind.True;

            return new YandexTrack
            {
                Id = fullId,
                Title = title,
                Artists = artists,
                DurationMs = TryGetLong(item, "durationMs"),
                PreviewDurationMs = TryGetLong(item, "previewDurationMs"),
                Available = available,
                PremiumOnly = premiumOnly
            };
        }

        private static long? TryGetFirstAlbumId(JsonElement item)
        {
            if (!item.TryGetProperty("albums", out var albums) || albums.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var album in albums.EnumerateArray())
            {
                var id = TryGetLong(album, "id");
                if (id.HasValue)
                    return id;
            }

            return null;
        }

        private static List<string> ExtractUrls(string body)
        {
            var urls = new List<string>();
            if (string.IsNullOrWhiteSpace(body))
                return urls;

            var trimmed = body.TrimStart();
            if (trimmed.StartsWith("{"))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    CollectJsonUrls(doc.RootElement, urls);
                    return urls;
                }
                catch (JsonException)
                {
                    // ниже XML
                }
            }

            const string open = "<url>";
            const string close = "</url>";
            var index = 0;
            while (true)
            {
                var start = body.IndexOf(open, index, StringComparison.Ordinal);
                if (start < 0)
                    break;

                start += open.Length;
                var end = body.IndexOf(close, start, StringComparison.Ordinal);
                if (end < 0)
                    break;

                var value = WebUtility.HtmlDecode(body.Substring(start, end - start)).Trim();
                if (value.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !urls.Contains(value))
                    urls.Add(value);

                index = end + close.Length;
            }

            return urls;
        }

        private static void CollectJsonUrls(JsonElement node, List<string> urls)
        {
            switch (node.ValueKind)
            {
                case JsonValueKind.String:
                    var s = node.GetString();
                    if (!string.IsNullOrWhiteSpace(s) && s.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !urls.Contains(s))
                        urls.Add(s);
                    break;
                case JsonValueKind.Array:
                    foreach (var item in node.EnumerateArray())
                        CollectJsonUrls(item, urls);
                    break;
                case JsonValueKind.Object:
                    foreach (var prop in node.EnumerateObject())
                    {
                        if (prop.Name.Equals("url", StringComparison.OrdinalIgnoreCase) ||
                            prop.Name.Equals("urls", StringComparison.OrdinalIgnoreCase))
                            CollectJsonUrls(prop.Value, urls);
                    }
                    break;
            }
        }

        private static string TryGetString(JsonElement obj, params string[] path)
        {
            var current = obj;
            foreach (var key in path)
            {
                if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(key, out current))
                    return null;
            }

            return current.ValueKind == JsonValueKind.String ? current.GetString() : null;
        }

        private static long? TryGetLong(JsonElement obj, string key)
        {
            if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out var value))
                return null;

            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var l))
                return l;

            if (value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), out var parsed))
                return parsed;

            return null;
        }

        private static string Truncate(string text, int max)
            => string.IsNullOrEmpty(text) ? string.Empty : (text.Length <= max ? text : text.Substring(0, max) + "…");

        /// <summary>Маскирует секрет: показывает только начало, длину и хвост.</summary>
        private static string MaskSecret(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            if (value.Length <= 8)
                return new string('*', value.Length);

            return value.Substring(0, 4) + "…(" + value.Length + ")…" + value.Substring(value.Length - 2);
        }

        /// <summary>Вытаскивает из CDN-ссылки параметры подписи (key/sign/expires/id).</summary>
        private static IReadOnlyList<KeyValuePair<string, string>> ExtractSignatureKeys(string url)
        {
            var list = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrWhiteSpace(url))
                return list;

            var q = url.IndexOf('?');
            if (q < 0)
                return list;

            var query = url.Substring(q + 1);
            foreach (var pair in query.Split('&'))
            {
                if (string.IsNullOrEmpty(pair))
                    continue;

                var eq = pair.IndexOf('=');
                if (eq <= 0)
                    continue;

                var name = pair.Substring(0, eq);
                if (name.Equals("key", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("sign", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("signature", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("expires", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("id", StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(new KeyValuePair<string, string>(name, MaskSecret(pair.Substring(eq + 1))));
                }
            }

            return list;
        }

        public void Dispose() => _http.Dispose();
    }

    /// <summary>Диагностика заголовков запроса к api.music.yandex.net.</summary>
    public sealed class YandexRequestDiagnostics
    {
        public string Url { get; init; }
        public bool HasCookieSession { get; init; }
        public int CookieCount { get; init; }
        public bool HasOAuthToken { get; init; }
        public string MultiAuthUid { get; init; }
        public string CookieHeaderMasked { get; init; }
        public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = Array.Empty<KeyValuePair<string, string>>();
    }

    /// <summary>Диагностика download-info: какие подписанные ссылки вернул сервер.</summary>
    public sealed class YandexDownloadInfoDiagnostics
    {
        public string TrackId { get; init; }
        public int VariantCount { get; set; }
        public string Codec { get; set; }
        public int? BitrateKbps { get; set; }
        public string Container { get; set; }
        public string DownloadInfoUrl { get; set; }
        public int DownloadInfoStatus { get; set; }
        public int UrlCount { get; set; }
        public string SampleUrl { get; set; }
        public IReadOnlyList<KeyValuePair<string, string>> SignatureKeys { get; set; } = Array.Empty<KeyValuePair<string, string>>();
        public string Error { get; set; }
    }

    public sealed class YandexProfile
    {
        public string Uid { get; init; }
        public string DisplayName { get; init; }
    }

    public class YandexApiException : Exception
    {
        public int StatusCode { get; }

        public YandexApiException(string message, int statusCode) : base(message)
        {
            StatusCode = statusCode;
        }
    }
}
