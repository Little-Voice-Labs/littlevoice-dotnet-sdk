using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace LittleVoice
{
    internal static class Json
    {
        public static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
            NumberHandling = JsonNumberHandling.AllowReadingFromString,
        };
    }

    /// <summary>Audio bytes buffered once, so a retried request can send them again.</summary>
    internal sealed record AudioPayload(byte[] Bytes, string FileName);

    internal sealed class AudioSource
    {
        private const string DefaultName = "audio";

        private readonly Func<CancellationToken, Task<AudioPayload>> _load;

        private AudioSource(Func<CancellationToken, Task<AudioPayload>> load) => _load = load;

        public Task<AudioPayload> LoadAsync(CancellationToken ct) => _load(ct);

        public static AudioSource FromPath(string path, string? fileName = null)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("path is required.", nameof(path));
            }
            return new AudioSource(async ct =>
            {
                var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
                return new AudioPayload(bytes, Name(string.IsNullOrWhiteSpace(fileName) ? path : fileName));
            });
        }

        public static AudioSource FromStream(Stream audio, string? fileName)
        {
            if (audio is null)
            {
                throw new ArgumentNullException(nameof(audio));
            }
            return new AudioSource(async ct =>
            {
                using var buffer = new MemoryStream();
                await audio.CopyToAsync(buffer, ct).ConfigureAwait(false);
                // A FileStream is named after its file unless the caller gave a name.
                var own = audio is FileStream file ? file.Name : null;
                return new AudioPayload(buffer.ToArray(), Name(string.IsNullOrWhiteSpace(fileName) ? own : fileName));
            });
        }

        public static AudioSource FromBytes(byte[] audio, string? fileName)
        {
            if (audio is null)
            {
                throw new ArgumentNullException(nameof(audio));
            }
            return new AudioSource(_ => Task.FromResult(new AudioPayload(audio, Name(fileName))));
        }

        /// <summary>Largest audio download accepted from a URL: 50 MB.</summary>
        internal const long MaxDownloadBytes = 50L * 1024 * 1024;

        /// <summary>
        /// Downloads the audio once, before the API request, with a plain GET: no API key, no Little Voice
        /// headers. Redirects are followed (by the HttpClient). No retries; the client's timeout applies.
        /// </summary>
        public static AudioSource FromUrl(HttpClient http, TimeSpan timeout, Uri url, string? fileName)
        {
            return new AudioSource(async ct =>
            {
                // Shown in errors without the query string, which may hold a signed token.
                var shown = url.GetLeftPart(UriPartial.Path);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (timeout != Timeout.InfiniteTimeSpan)
                {
                    cts.CancelAfter(timeout);
                }
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                        .ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new LittleVoiceException($"Could not download audio from {shown}: HTTP {(int)response.StatusCode}");
                    }
                    if (response.Content.Headers.ContentLength is long declared && declared > MaxDownloadBytes)
                    {
                        throw TooLarge(shown);
                    }
                    using var body = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
                    using var buffer = new MemoryStream();
                    var chunk = new byte[81920];
                    int read;
                    while ((read = await body.ReadAsync(chunk.AsMemory(), cts.Token).ConfigureAwait(false)) > 0)
                    {
                        if (buffer.Length + read > MaxDownloadBytes)
                        {
                            throw TooLarge(shown);
                        }
                        buffer.Write(chunk, 0, read);
                    }
                    var name = string.IsNullOrWhiteSpace(fileName) ? UrlName(url) : fileName;
                    return new AudioPayload(buffer.ToArray(), Name(name));
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException ex)
                {
                    throw new ApiTimeoutException(
                        $"Could not download audio from {shown}: timed out after {timeout.TotalSeconds:0.###} s.", ex);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException)
                {
                    throw new ApiConnectionException($"Could not download audio from {shown}: {ex.Message}", ex);
                }
            });
        }

        private static LittleVoiceException TooLarge(string shown)
            => new($"Could not download audio from {shown}: larger than 50 MB.");

        /// <summary>The URL's last path segment (no query or fragment), unescaped; null when there is none.</summary>
        internal static string? UrlName(Uri url)
        {
            var path = url.AbsolutePath;
            var slash = path.LastIndexOf('/');
            var last = slash >= 0 ? path.Substring(slash + 1) : path;
            return last.Length == 0 ? null : Uri.UnescapeDataString(last);
        }

        /// <summary>
        /// The name sent with the upload: only the last part of a path, so no directory names leave
        /// the machine; "audio" when there is none.
        /// </summary>
        internal static string Name(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return DefaultName;
            }
            var parts = fileName.Split('/', '\\');
            var last = parts[parts.Length - 1].Trim();
            return last.Length == 0 ? DefaultName : last;
        }
    }

    internal static class Errors
    {
        /// <summary>Maps a non-2xx response to the matching <see cref="ApiException"/> subclass.</summary>
        /// <summary>Where to get a key: added to a 401 when the client sent none.</summary>
        public const string SignupUrl = "https://littlevoicelabs.com/signup";

        public const string NoKeyHint = "No API key was sent: set LittleVoiceClientOptions.ApiKey or LITTLEVOICE_API_KEY. "
            + "Get a key at " + SignupUrl
            + " (30 free minutes; sign up with a work email, then create a key on your dashboard).";

        public static ApiException FromResponse(int status, string body, TimeSpan? retryAfter, bool hasKey = true)
        {
            string code = ErrorCodes.HttpError;
            string message;
            string? docsUrl = null, buyUrl = null;
            Usage? usage = null;

            if (LittleVoiceClient.TryParseObject(body, out var root)
                && root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                code = String(error, "code") ?? ErrorCodes.HttpError;
                message = String(error, "message") ?? $"HTTP {status}";
                docsUrl = String(error, "docs_url");
                buyUrl = String(error, "buy_url");
                if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
                {
                    try
                    {
                        usage = u.Deserialize<Usage>(Json.Options);
                    }
                    catch (JsonException)
                    {
                        usage = null; // never hide the real error behind a usage parse failure
                    }
                }
            }
            else
            {
                var snippet = body.Trim();
                if (snippet.Length > 200)
                {
                    snippet = snippet.Substring(0, 200);
                }
                message = snippet.Length == 0 ? $"HTTP {status}" : $"HTTP {status}: {snippet}";
            }

            if (status == 401 && !hasKey)
            {
                message = $"{message} {NoKeyHint}";
            }

            return status switch
            {
                401 => new AuthenticationException(status, code, message, docsUrl, buyUrl, retryAfter, usage, body),
                402 => new InsufficientMinutesException(status, code, message, docsUrl, buyUrl, retryAfter, usage, body),
                403 => new PermissionDeniedException(status, code, message, docsUrl, buyUrl, retryAfter, usage, body),
                429 => new RateLimitException(status, code, message, docsUrl, buyUrl, retryAfter, usage, body),
                _ => new ApiException(status, code, message, docsUrl, buyUrl, retryAfter, usage, body),
            };
        }

        private static string? String(JsonElement obj, string name)
            => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }
}
