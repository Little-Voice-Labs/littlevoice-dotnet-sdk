using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace LittleVoice
{
    /// <summary>Settings for <see cref="LittleVoiceClient"/>.</summary>
    public sealed class LittleVoiceClientOptions
    {
        /// <summary>The default API address.</summary>
        public const string DefaultBaseUrl = "https://api.littlevoicelabs.com";

        /// <summary>
        /// API key, sent as <c>Authorization: Bearer &lt;key&gt;</c>. Defaults to the <c>LITTLEVOICE_API_KEY</c>
        /// environment variable when null. Surrounding whitespace is trimmed, and a blank key means no key, even if
        /// the variable is set. With no key, no Authorization header is sent (a local server runs keyless).
        /// </summary>
        public string? ApiKey { get; set; }

        /// <summary>
        /// API address. Defaults to the <c>LITTLEVOICE_BASE_URL</c> environment variable, else
        /// <see cref="DefaultBaseUrl"/>. For a local server use <c>http://127.0.0.1:8080</c>.
        /// </summary>
        public string? BaseUrl { get; set; }

        /// <summary>Time limit for each attempt. Default 300 seconds (a 3-minute reading plus a GPU cold start).</summary>
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(300);

        /// <summary>Retries after the first attempt on connection errors, timeouts, 408/502/503/504 and retryable 429s. Default 2.</summary>
        public int MaxRetries { get; set; } = 2;

        /// <summary>
        /// The HttpClient to send requests with (for example from <c>IHttpClientFactory</c>). The client does
        /// not dispose it. When null, the client creates and owns one.
        /// </summary>
        public HttpClient? HttpClient { get; set; }

        /// <summary>Waits between retries. Replaced in tests so they don't actually sleep.</summary>
        internal Func<TimeSpan, CancellationToken, Task>? Delay { get; set; }

        /// <summary>Jitter source in [0, 1). Replaced in tests.</summary>
        internal Func<double>? Random { get; set; }
    }
}
