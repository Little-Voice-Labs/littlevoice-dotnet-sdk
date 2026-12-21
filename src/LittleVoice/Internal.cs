using System;
using System.IO;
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

        public static AudioSource FromPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("path is required.", nameof(path));
            }
            return new AudioSource(async ct =>
            {
                var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
                var name = Path.GetFileName(path);
                return new AudioPayload(bytes, string.IsNullOrEmpty(name) ? DefaultName : name);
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
        public static ApiException FromResponse(int status, string body, TimeSpan? retryAfter)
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
