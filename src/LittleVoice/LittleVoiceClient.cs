using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LittleVoice
{
    /// <summary>
    /// Client for the Little Voice API. Thread-safe; create one and reuse it.
    /// Scores support a teacher's judgment; they are not a diagnosis or placement decision.
    /// </summary>
    public sealed class LittleVoiceClient : IDisposable
    {
        /// <summary>SDK version.</summary>
        public const string Version = "0.1.0";

        internal const string UserAgent = "littlevoice-dotnet/" + Version;

        private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(60);

        private readonly HttpClient _http;
        private readonly bool _ownsHttp;
        private readonly string? _apiKey;
        private readonly TimeSpan _timeout;
        private readonly int _maxRetries;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;
        private readonly Func<double> _random;
        private bool _disposed;

        /// <summary>Creates a client. With no key, <c>LITTLEVOICE_API_KEY</c> is used if set.</summary>
        /// <param name="apiKey">API key, or null to use the environment (or no key).</param>
        public LittleVoiceClient(string? apiKey = null)
            : this(new LittleVoiceClientOptions { ApiKey = apiKey })
        {
        }

        /// <summary>Creates a client from options.</summary>
        public LittleVoiceClient(LittleVoiceClientOptions options)
        {
            if (options is null)
            {
                throw new ArgumentNullException(nameof(options));
            }
            if (options.Timeout <= TimeSpan.Zero && options.Timeout != Timeout.InfiniteTimeSpan)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "Timeout must be positive.");
            }
            if (options.MaxRetries < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxRetries must be 0 or more.");
            }

            // A key you set wins, even a blank one (which means no key); null falls back to the environment.
            var key = options.ApiKey ?? Environment.GetEnvironmentVariable("LITTLEVOICE_API_KEY");
            _apiKey = string.IsNullOrWhiteSpace(key) ? null : key!.Trim();

            var baseUrl = options.BaseUrl;
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                baseUrl = Environment.GetEnvironmentVariable("LITTLEVOICE_BASE_URL");
            }
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                baseUrl = LittleVoiceClientOptions.DefaultBaseUrl;
            }
            BaseUrl = baseUrl!.Trim().TrimEnd('/');

            _timeout = options.Timeout;
            _maxRetries = options.MaxRetries;
            _delay = options.Delay ?? Task.Delay;
            _random = options.Random ?? Random.Shared.NextDouble;

            if (options.HttpClient is not null)
            {
                _http = options.HttpClient;
                _ownsHttp = false;
            }
            else
            {
                // Each attempt has its own timeout (below), so the HttpClient's own is turned off.
                _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
                _ownsHttp = true;
            }
        }

        /// <summary>The API address requests go to (no trailing slash).</summary>
        public string BaseUrl { get; }

        /// <summary>
        /// The API key this client sends (<see cref="LittleVoiceClientOptions.ApiKey"/>, else the
        /// <c>LITTLEVOICE_API_KEY</c> environment variable), trimmed; <c>null</c> when it sends none.
        /// Keep it out of logs.
        /// </summary>
        public string? ApiKey => _apiKey;

        // ---- health / warmup / g2p ---------------------------------------------------------

        /// <summary>
        /// <c>GET /healthz</c>. Returns the body for 200 and for 503 (model loading or failed to load);
        /// check <see cref="HealthResult.Status"/>.
        /// </summary>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<HealthResult> HealthAsync(CancellationToken cancellationToken = default)
        {
            var url = Url("/healthz");
            return SendAsync<HealthResult>(() => new HttpRequestMessage(HttpMethod.Get, url), true, cancellationToken);
        }

        /// <summary>
        /// <c>POST /v1/warmup?source=sdk</c>. Starts the word model (used by read, transcribe and explain) so
        /// the first of those calls doesn't wait for a cold start. Returns at once; needs no API key and uses
        /// no minutes. Call it when a user is about to record.
        /// </summary>
        /// <remarks>
        /// <see cref="WarmupResult.Status"/> is <c>warming</c>, <c>warm</c> or <c>skipped</c> (see
        /// <see cref="WarmupStatuses"/>). Too many warm-ups from one address throw <see cref="RateLimitException"/>
        /// at once, without retrying (the server can ask to wait up to an hour); a server with warm-ups turned off throws <see cref="ApiException"/> (404).
        /// </remarks>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<WarmupResult> WarmupAsync(CancellationToken cancellationToken = default)
        {
            var url = Url("/v1/warmup?source=sdk");
            return SendAsync<WarmupResult>(() => new HttpRequestMessage(HttpMethod.Post, url), false, cancellationToken,
                RetryMode.No429);
        }

        /// <summary><c>GET /v1/g2p</c>: the expected IPA for some text, in the form the scorer compares.</summary>
        /// <param name="text">Words to convert.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<G2PResult> G2PAsync(string text, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new ArgumentException("text is required.", nameof(text));
            }
            var url = Url("/v1/g2p?text=" + Uri.EscapeDataString(text));
            return SendAsync<G2PResult>(() => new HttpRequestMessage(HttpMethod.Get, url), false, cancellationToken);
        }

        // ---- billing -----------------------------------------------------------------------

        /// <summary>
        /// <c>GET /v1/pricing</c>. Public prices: the packs on sale, their rates and the free minutes. Needs no API key.
        /// </summary>
        /// <remarks>Throws <see cref="ApiException"/> with <see cref="ErrorCodes.PricingUnavailable"/> (503, retried) when prices can't be loaded.</remarks>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<PricingResult> PricingAsync(CancellationToken cancellationToken = default)
        {
            var url = Url("/v1/pricing");
            return SendAsync<PricingResult>(() => new HttpRequestMessage(HttpMethod.Get, url), false, cancellationToken);
        }

        /// <summary><c>GET /v1/offers</c>. Your account's private custom offers that can be bought now.</summary>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<OffersResult> OffersAsync(CancellationToken cancellationToken = default)
        {
            var url = Url("/v1/offers");
            return SendAsync<OffersResult>(() => new HttpRequestMessage(HttpMethod.Get, url), false, cancellationToken);
        }

        /// <summary><c>GET /v1/purchases</c>. Your recent purchases, newest first, and their state.</summary>
        /// <remarks>Up to 20. <see cref="Purchase.Status"/> is one of <see cref="PurchaseStatuses"/>.</remarks>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<PurchasesResult> PurchasesAsync(CancellationToken cancellationToken = default)
        {
            var url = Url("/v1/purchases");
            return SendAsync<PurchasesResult>(() => new HttpRequestMessage(HttpMethod.Get, url), false, cancellationToken);
        }

        /// <summary>
        /// <c>POST /v1/checkout</c>. Starts a checkout for one pack (a code from <see cref="PricingAsync"/>) or one of
        /// your custom offers (an id from <see cref="OffersAsync"/>). Open <see cref="CheckoutResult.CheckoutUrl"/> in a
        /// browser to pay; the minutes are added once payment clears (see <see cref="PurchasesAsync"/>). Never retried,
        /// so a failure can't open a second checkout.
        /// </summary>
        /// <remarks>
        /// Errors: <see cref="ErrorCodes.UnknownPack"/> / <see cref="ErrorCodes.UnknownOffer"/> (404),
        /// <see cref="ErrorCodes.InvalidRequest"/> (422) and <see cref="ErrorCodes.BillingUnavailable"/> (503, buying
        /// isn't open or the payment provider failed), all as <see cref="ApiException"/>.
        /// </remarks>
        /// <param name="pack">A pack code from <see cref="PricingResult.Packs"/>, e.g. <c>starter</c>. Give this or <paramref name="offer"/>, not both.</param>
        /// <param name="offer">An offer id from <see cref="OffersResult.Offers"/>. Give this or <paramref name="pack"/>, not both.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<CheckoutResult> CheckoutAsync(string? pack = null, string? offer = null, CancellationToken cancellationToken = default)
        {
            // Validate before sending anything: exactly one, and not blank.
            if (pack is not null && string.IsNullOrWhiteSpace(pack))
            {
                throw new ArgumentException("pack must not be blank.", nameof(pack));
            }
            if (offer is not null && string.IsNullOrWhiteSpace(offer))
            {
                throw new ArgumentException("offer must not be blank.", nameof(offer));
            }
            if ((pack is null) == (offer is null))
            {
                throw new ArgumentException("Give exactly one of pack or offer.", pack is null ? nameof(pack) : nameof(offer));
            }
            var body = JsonSerializer.Serialize(pack is not null
                ? new Dictionary<string, string> { ["pack"] = pack }
                : new Dictionary<string, string> { ["offer"] = offer! });
            var url = Url("/v1/checkout");
            return SendAsync<CheckoutResult>(() => new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            }, false, cancellationToken, RetryMode.None);
        }

        // ---- audio inputs ------------------------------------------------------------------
        //
        // Every audio method takes a string (a file path, or an http(s):// URL), a Uri, a Stream or a byte[].
        // A URL is downloaded once, before the API request, without the API key or any Little Voice header.

        /// <summary>True when <paramref name="pathOrUrl"/> starts with http:// or https:// (any case).</summary>
        internal static bool IsUrl(string? pathOrUrl)
            => pathOrUrl is not null
               && (pathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                   || pathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

        private AudioSource FromPathOrUrl(string pathOrUrl, string? fileName)
        {
            if (IsUrl(pathOrUrl))
            {
                if (!Uri.TryCreate(pathOrUrl.Trim(), UriKind.Absolute, out var uri))
                {
                    throw new ArgumentException($"Not a valid URL: {pathOrUrl}", "path");
                }
                return FromUrl(uri, fileName);
            }
            return AudioSource.FromPath(pathOrUrl, fileName);
        }

        private AudioSource FromUrl(Uri url, string? fileName)
        {
            if (url is null)
            {
                throw new ArgumentNullException(nameof(url));
            }
            if (!url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            {
                throw new ArgumentException("url must be an absolute http:// or https:// address.", nameof(url));
            }
            return AudioSource.FromUrl(_http, _timeout, url, fileName);
        }

        // ---- phonemes ----------------------------------------------------------------------

        /// <summary><c>POST /v1/phonemes</c>: the IPA heard, with each symbol's timing.</summary>
        /// <param name="path">Path of an audio file (WAV, FLAC, MP3, M4A, OGG or WebM), or an http(s):// URL to download it from.</param>
        /// <param name="fileName">Upload file name; default the file's own name (or the URL's last segment). Only its last part is sent.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<PhonemesResult> PhonemesAsync(string path, string? fileName = null, CancellationToken cancellationToken = default)
            => LoadAndPostAsync<PhonemesResult>("/v1/phonemes", FromPathOrUrl(path, fileName), NoFields(), cancellationToken);

        /// <summary><c>POST /v1/phonemes</c>: the IPA heard, with each symbol's timing.</summary>
        /// <param name="url">An http(s) URL to download the audio from (no API key is sent to it).</param>
        /// <param name="fileName">Upload file name; default the URL's last path segment, else "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<PhonemesResult> PhonemesAsync(Uri url, string? fileName = null, CancellationToken cancellationToken = default)
            => LoadAndPostAsync<PhonemesResult>("/v1/phonemes", FromUrl(url, fileName), NoFields(), cancellationToken);

        /// <summary><c>POST /v1/phonemes</c>: the IPA heard, with each symbol's timing.</summary>
        /// <param name="audio">Audio stream; read to the end (not disposed).</param>
        /// <param name="fileName">Upload file name; default "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<PhonemesResult> PhonemesAsync(Stream audio, string? fileName = null, CancellationToken cancellationToken = default)
            => LoadAndPostAsync<PhonemesResult>("/v1/phonemes", AudioSource.FromStream(audio, fileName), NoFields(), cancellationToken);

        /// <summary><c>POST /v1/phonemes</c>: the IPA heard, with each symbol's timing.</summary>
        /// <param name="audio">Audio bytes.</param>
        /// <param name="fileName">Upload file name; default "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<PhonemesResult> PhonemesAsync(byte[] audio, string? fileName = null, CancellationToken cancellationToken = default)
            => LoadAndPostAsync<PhonemesResult>("/v1/phonemes", AudioSource.FromBytes(audio, fileName), NoFields(), cancellationToken);

        // ---- score -------------------------------------------------------------------------
        //
        // scores / passScore / allowedErrors come after cancellationToken so that every existing call,
        // positional or named, still compiles and means the same thing. The pre-0.2 signatures stay
        // (hidden) below so code compiled against them keeps binding.

        /// <summary><c>POST /v1/score</c>: expected vs heard sounds, per-word results and phone error rate.</summary>
        /// <param name="path">Path of an audio file, or an http(s):// URL to download it from.</param>
        /// <param name="text">Words the child was meant to say. Give this or <paramref name="expectedIpa"/>.</param>
        /// <param name="expectedIpa">Expected IPA; overrides the text lookup.</param>
        /// <param name="tolerance">Old name for <paramref name="allowedErrors"/>.</param>
        /// <param name="mode">Old form of <paramref name="scores"/>: <see cref="ScoreModes.Gop"/> is scores on, <see cref="ScoreModes.Match"/> off.</param>
        /// <param name="gopThreshold">Old name for <paramref name="passScore"/> (doesn't turn scores on by itself).</param>
        /// <param name="fileName">Upload file name; default the file's own name (or the URL's last segment). Only its last part is sent.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        /// <param name="scores">True adds a 0-100 score per word and per sound, and <c>SoundedLike</c>.</param>
        /// <param name="passScore">With scores: a word scoring at least this (0 &lt; x &lt;= 100, server default 50) is correct. Turns scores on.</param>
        /// <param name="allowedErrors">Without scores: sound errors allowed per word before it is marked wrong (0 or more, server default 0).</param>
        public Task<ScoreResult> ScoreAsync(string path, string? text = null, string? expectedIpa = null,
            int? tolerance = null, string? mode = null, double? gopThreshold = null, string? fileName = null,
            CancellationToken cancellationToken = default, bool? scores = null, double? passScore = null, int? allowedErrors = null)
            => ScoreCoreAsync(() => FromPathOrUrl(path, fileName), text, expectedIpa, tolerance, mode, gopThreshold,
                scores, passScore, allowedErrors, cancellationToken);

        /// <summary><c>POST /v1/score</c>: expected vs heard sounds, per-word results and phone error rate.</summary>
        /// <param name="url">An http(s) URL to download the audio from (no API key is sent to it).</param>
        /// <param name="text">Words the child was meant to say. Give this or <paramref name="expectedIpa"/>.</param>
        /// <param name="expectedIpa">Expected IPA; overrides the text lookup.</param>
        /// <param name="tolerance">Old name for <paramref name="allowedErrors"/>.</param>
        /// <param name="mode">Old form of <paramref name="scores"/>.</param>
        /// <param name="gopThreshold">Old name for <paramref name="passScore"/>.</param>
        /// <param name="fileName">Upload file name; default the URL's last path segment, else "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        /// <param name="scores">True adds a 0-100 score per word and per sound, and <c>SoundedLike</c>.</param>
        /// <param name="passScore">With scores: a word scoring at least this (0 &lt; x &lt;= 100, server default 50) is correct. Turns scores on.</param>
        /// <param name="allowedErrors">Without scores: sound errors allowed per word before it is marked wrong (0 or more, server default 0).</param>
        public Task<ScoreResult> ScoreAsync(Uri url, string? text = null, string? expectedIpa = null,
            int? tolerance = null, string? mode = null, double? gopThreshold = null, string? fileName = null,
            CancellationToken cancellationToken = default, bool? scores = null, double? passScore = null, int? allowedErrors = null)
            => ScoreCoreAsync(() => FromUrl(url, fileName), text, expectedIpa, tolerance, mode, gopThreshold,
                scores, passScore, allowedErrors, cancellationToken);

        /// <summary><c>POST /v1/score</c>: expected vs heard sounds, per-word results and phone error rate.</summary>
        /// <param name="audio">Audio stream; read to the end (not disposed).</param>
        /// <param name="text">Words the child was meant to say. Give this or <paramref name="expectedIpa"/>.</param>
        /// <param name="expectedIpa">Expected IPA; overrides the text lookup.</param>
        /// <param name="tolerance">Old name for <paramref name="allowedErrors"/>.</param>
        /// <param name="mode">Old form of <paramref name="scores"/>.</param>
        /// <param name="gopThreshold">Old name for <paramref name="passScore"/>.</param>
        /// <param name="fileName">Upload file name; default "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        /// <param name="scores">True adds a 0-100 score per word and per sound, and <c>SoundedLike</c>.</param>
        /// <param name="passScore">With scores: a word scoring at least this (0 &lt; x &lt;= 100, server default 50) is correct. Turns scores on.</param>
        /// <param name="allowedErrors">Without scores: sound errors allowed per word before it is marked wrong (0 or more, server default 0).</param>
        public Task<ScoreResult> ScoreAsync(Stream audio, string? text = null, string? expectedIpa = null,
            int? tolerance = null, string? mode = null, double? gopThreshold = null, string? fileName = null,
            CancellationToken cancellationToken = default, bool? scores = null, double? passScore = null, int? allowedErrors = null)
            => ScoreCoreAsync(() => AudioSource.FromStream(audio, fileName), text, expectedIpa, tolerance, mode, gopThreshold,
                scores, passScore, allowedErrors, cancellationToken);

        /// <summary><c>POST /v1/score</c>: expected vs heard sounds, per-word results and phone error rate.</summary>
        /// <param name="audio">Audio bytes.</param>
        /// <param name="text">Words the child was meant to say. Give this or <paramref name="expectedIpa"/>.</param>
        /// <param name="expectedIpa">Expected IPA; overrides the text lookup.</param>
        /// <param name="tolerance">Old name for <paramref name="allowedErrors"/>.</param>
        /// <param name="mode">Old form of <paramref name="scores"/>.</param>
        /// <param name="gopThreshold">Old name for <paramref name="passScore"/>.</param>
        /// <param name="fileName">Upload file name; default "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        /// <param name="scores">True adds a 0-100 score per word and per sound, and <c>SoundedLike</c>.</param>
        /// <param name="passScore">With scores: a word scoring at least this (0 &lt; x &lt;= 100, server default 50) is correct. Turns scores on.</param>
        /// <param name="allowedErrors">Without scores: sound errors allowed per word before it is marked wrong (0 or more, server default 0).</param>
        public Task<ScoreResult> ScoreAsync(byte[] audio, string? text = null, string? expectedIpa = null,
            int? tolerance = null, string? mode = null, double? gopThreshold = null, string? fileName = null,
            CancellationToken cancellationToken = default, bool? scores = null, double? passScore = null, int? allowedErrors = null)
            => ScoreCoreAsync(() => AudioSource.FromBytes(audio, fileName), text, expectedIpa, tolerance, mode, gopThreshold,
                scores, passScore, allowedErrors, cancellationToken);

        // The 0.1 signatures, kept for binary compatibility. They have no defaults, so source calls bind
        // to the overloads above unless they pass all eight arguments, which mean the same thing here.

        /// <summary>Binary-compatibility overload; use the overload with <c>scores</c>.</summary>
        /// <param name="path">Path or http(s) URL.</param>
        /// <param name="text">Words.</param>
        /// <param name="expectedIpa">Expected IPA.</param>
        /// <param name="tolerance">Errors allowed per word.</param>
        /// <param name="mode">match or gop.</param>
        /// <param name="gopThreshold">gop pass score.</param>
        /// <param name="fileName">Upload file name.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public Task<ScoreResult> ScoreAsync(string path, string? text, string? expectedIpa, int? tolerance, string? mode,
            double? gopThreshold, string? fileName, CancellationToken cancellationToken)
            => ScoreAsync(path, text, expectedIpa, tolerance, mode, gopThreshold, fileName, cancellationToken, null, null, null);

        /// <summary>Binary-compatibility overload; use the overload with <c>scores</c>.</summary>
        /// <param name="audio">Audio stream.</param>
        /// <param name="text">Words.</param>
        /// <param name="expectedIpa">Expected IPA.</param>
        /// <param name="tolerance">Errors allowed per word.</param>
        /// <param name="mode">match or gop.</param>
        /// <param name="gopThreshold">gop pass score.</param>
        /// <param name="fileName">Upload file name.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public Task<ScoreResult> ScoreAsync(Stream audio, string? text, string? expectedIpa, int? tolerance, string? mode,
            double? gopThreshold, string? fileName, CancellationToken cancellationToken)
            => ScoreAsync(audio, text, expectedIpa, tolerance, mode, gopThreshold, fileName, cancellationToken, null, null, null);

        /// <summary>Binary-compatibility overload; use the overload with <c>scores</c>.</summary>
        /// <param name="audio">Audio bytes.</param>
        /// <param name="text">Words.</param>
        /// <param name="expectedIpa">Expected IPA.</param>
        /// <param name="tolerance">Errors allowed per word.</param>
        /// <param name="mode">match or gop.</param>
        /// <param name="gopThreshold">gop pass score.</param>
        /// <param name="fileName">Upload file name.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public Task<ScoreResult> ScoreAsync(byte[] audio, string? text, string? expectedIpa, int? tolerance, string? mode,
            double? gopThreshold, string? fileName, CancellationToken cancellationToken)
            => ScoreAsync(audio, text, expectedIpa, tolerance, mode, gopThreshold, fileName, cancellationToken, null, null, null);

        /// <summary>
        /// Merges the plain option names with their old aliases. Throws <see cref="ArgumentException"/> when a new
        /// name and its alias disagree, or when <paramref name="passScore"/> is given with scores explicitly off.
        /// </summary>
        internal static (string? Mode, double? Threshold, int? Tolerance) ResolveScoreOptions(
            string? mode, double? gopThreshold, int? tolerance, bool? scores, double? passScore, int? allowedErrors)
        {
            if (mode is not null && string.IsNullOrWhiteSpace(mode))
            {
                throw new ArgumentException("mode must be \"match\" or \"gop\".", nameof(mode));
            }
            var effectiveMode = mode;
            if (scores is bool s)
            {
                var wanted = s ? ScoreModes.Gop : ScoreModes.Match;
                if (mode is not null && !string.Equals(mode.Trim(), wanted, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException(
                        $"scores: {(s ? "true" : "false")} conflicts with mode: \"{mode}\". Give only scores.", nameof(scores));
                }
                effectiveMode = wanted;
            }
            if (passScore is double p && gopThreshold is double g && p != g)
            {
                throw new ArgumentException(
                    $"passScore ({FormatNumber(p)}) conflicts with gopThreshold ({FormatNumber(g)}); gopThreshold is its old name. Give only passScore.",
                    nameof(passScore));
            }
            if (allowedErrors is int a && tolerance is int t && a != t)
            {
                throw new ArgumentException(
                    $"allowedErrors ({a}) conflicts with tolerance ({t}); tolerance is its old name. Give only allowedErrors.",
                    nameof(allowedErrors));
            }
            if (passScore is not null)
            {
                // A pass score only means something with scores, so it turns them on, unless they were turned off.
                if (effectiveMode is not null && string.Equals(effectiveMode.Trim(), ScoreModes.Match, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException("passScore needs scores; it can't be used with scores: false (mode \"match\").", nameof(passScore));
                }
                effectiveMode ??= ScoreModes.Gop;
            }
            return (effectiveMode, passScore ?? gopThreshold, allowedErrors ?? tolerance);
        }

        private Task<ScoreResult> ScoreCoreAsync(Func<AudioSource> source, string? text, string? expectedIpa,
            int? tolerance, string? mode, double? gopThreshold, bool? scores, double? passScore, int? allowedErrors,
            CancellationToken ct)
        {
            // Validate before reading the audio or sending anything.
            if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(expectedIpa))
            {
                throw new ArgumentException("Give text or expectedIpa.", nameof(text));
            }
            if (allowedErrors is < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(allowedErrors), allowedErrors, "allowedErrors must be 0 or more.");
            }
            if (tolerance is < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(tolerance), tolerance, "tolerance must be 0 or more.");
            }
            if (passScore is double ps && !(ps > 0 && ps <= 100))
            {
                throw new ArgumentOutOfRangeException(nameof(passScore), passScore, "passScore must be above 0 and at most 100.");
            }
            if (gopThreshold is double g && !(g > 0 && g <= 100))
            {
                throw new ArgumentOutOfRangeException(nameof(gopThreshold), gopThreshold, "gopThreshold must be above 0 and at most 100.");
            }
            var (wireMode, threshold, errors) = ResolveScoreOptions(mode, gopThreshold, tolerance, scores, passScore, allowedErrors);

            var fields = NoFields();
            if (text is not null)
            {
                fields.Add(new("text", text));
            }
            if (expectedIpa is not null)
            {
                fields.Add(new("expected_ipa", expectedIpa));
            }
            if (errors is int t)
            {
                fields.Add(new("tolerance", t.ToString(CultureInfo.InvariantCulture)));
            }
            if (wireMode is not null)
            {
                fields.Add(new("mode", wireMode));
            }
            if (threshold is double gt)
            {
                fields.Add(new("gop_threshold", FormatNumber(gt)));
            }
            return LoadAndPostAsync<ScoreResult>("/v1/score", source(), fields, ct);
        }

        // ---- read --------------------------------------------------------------------------

        /// <summary><c>POST /v1/read</c>: a passage reading, with per-word results, accuracy and words correct per minute.</summary>
        /// <param name="path">Path of an audio file (up to 2 minutes), or an http(s):// URL to download it from.</param>
        /// <param name="passage">The passage the child read.</param>
        /// <param name="misreadThreshold">Score (0 &lt; x &lt;= 100) below which a correct word is flagged possible_misread.</param>
        /// <param name="fileName">Upload file name; default the file's own name (or the URL's last segment). Only its last part is sent.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<ReadResult> ReadAsync(string path, string passage, double? misreadThreshold = null,
            string? fileName = null, CancellationToken cancellationToken = default)
            => ReadCoreAsync(() => FromPathOrUrl(path, fileName), passage, misreadThreshold, cancellationToken);

        /// <summary><c>POST /v1/read</c>: a passage reading, with per-word results, accuracy and words correct per minute.</summary>
        /// <param name="url">An http(s) URL to download the audio from (no API key is sent to it).</param>
        /// <param name="passage">The passage the child read.</param>
        /// <param name="misreadThreshold">Score (0 &lt; x &lt;= 100) below which a correct word is flagged possible_misread.</param>
        /// <param name="fileName">Upload file name; default the URL's last path segment, else "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<ReadResult> ReadAsync(Uri url, string passage, double? misreadThreshold = null,
            string? fileName = null, CancellationToken cancellationToken = default)
            => ReadCoreAsync(() => FromUrl(url, fileName), passage, misreadThreshold, cancellationToken);

        /// <summary><c>POST /v1/read</c>: a passage reading, with per-word results, accuracy and words correct per minute.</summary>
        /// <param name="audio">Audio stream; read to the end (not disposed).</param>
        /// <param name="passage">The passage the child read.</param>
        /// <param name="misreadThreshold">Score (0 &lt; x &lt;= 100) below which a correct word is flagged possible_misread.</param>
        /// <param name="fileName">Upload file name; default "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<ReadResult> ReadAsync(Stream audio, string passage, double? misreadThreshold = null,
            string? fileName = null, CancellationToken cancellationToken = default)
            => ReadCoreAsync(() => AudioSource.FromStream(audio, fileName), passage, misreadThreshold, cancellationToken);

        /// <summary><c>POST /v1/read</c>: a passage reading, with per-word results, accuracy and words correct per minute.</summary>
        /// <param name="audio">Audio bytes.</param>
        /// <param name="passage">The passage the child read.</param>
        /// <param name="misreadThreshold">Score (0 &lt; x &lt;= 100) below which a correct word is flagged possible_misread.</param>
        /// <param name="fileName">Upload file name; default "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<ReadResult> ReadAsync(byte[] audio, string passage, double? misreadThreshold = null,
            string? fileName = null, CancellationToken cancellationToken = default)
            => ReadCoreAsync(() => AudioSource.FromBytes(audio, fileName), passage, misreadThreshold, cancellationToken);

        private Task<ReadResult> ReadCoreAsync(Func<AudioSource> source, string passage, double? misreadThreshold, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(passage))
            {
                throw new ArgumentException("passage is required.", nameof(passage));
            }
            if (misreadThreshold is double m && !(m > 0 && m <= 100))
            {
                throw new ArgumentOutOfRangeException(nameof(misreadThreshold), misreadThreshold, "misreadThreshold must be above 0 and at most 100.");
            }
            var fields = NoFields();
            fields.Add(new("passage", passage));
            if (misreadThreshold is double mt)
            {
                fields.Add(new("misread_threshold", FormatNumber(mt)));
            }
            return LoadAndPostAsync<ReadResult>("/v1/read", source(), fields, ct);
        }

        // ---- explain ----------------------------------------------------------------------

        /// <summary>
        /// <c>POST /v1/explain</c>: a child explaining their thinking. Returns their exact words with timings,
        /// pauses, fillers, self-corrections, key terms and word confidence. Features, not scores.
        /// </summary>
        /// <param name="path">Path of an audio file (up to 2 minutes), or an http(s):// URL to download it from.</param>
        /// <param name="prompt">The question the child was asked (at most 2000 characters). Returned as
        /// <see cref="ExplainResult.Prompt"/>; never used for transcription.</param>
        /// <param name="keyTerms">Words or short phrases to look for (at most 50, each at most 6 words / 60
        /// characters). Sent as one form field holding a JSON list, so a term may contain a comma.</param>
        /// <param name="pauseThresholdMs">Shortest silence counted as a pause, 200-5000 ms (server default 700).</param>
        /// <param name="countLikeAsFiller">Count "like" as a filler (server default false).</param>
        /// <param name="fileName">Upload file name; default the file's own name. Only its last part is sent.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<ExplainResult> ExplainAsync(string path, string? prompt = null, IEnumerable<string>? keyTerms = null,
            int? pauseThresholdMs = null, bool? countLikeAsFiller = null, string? fileName = null,
            CancellationToken cancellationToken = default)
            => ExplainCoreAsync(() => FromPathOrUrl(path, fileName), prompt, keyTerms, pauseThresholdMs, countLikeAsFiller, cancellationToken);

        /// <summary>
        /// <c>POST /v1/explain</c>: a child explaining their thinking. Returns their exact words with timings,
        /// pauses, fillers, self-corrections, key terms and word confidence. Features, not scores.
        /// </summary>
        /// <param name="url">An http(s) URL to download the audio from (no API key is sent to it).</param>
        /// <param name="prompt">The question the child was asked (at most 2000 characters). Returned as
        /// <see cref="ExplainResult.Prompt"/>; never used for transcription.</param>
        /// <param name="keyTerms">Words or short phrases to look for (at most 50, each at most 6 words / 60
        /// characters). Sent as one form field holding a JSON list, so a term may contain a comma.</param>
        /// <param name="pauseThresholdMs">Shortest silence counted as a pause, 200-5000 ms (server default 700).</param>
        /// <param name="countLikeAsFiller">Count "like" as a filler (server default false).</param>
        /// <param name="fileName">Upload file name; default the URL's last path segment, else "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<ExplainResult> ExplainAsync(Uri url, string? prompt = null, IEnumerable<string>? keyTerms = null,
            int? pauseThresholdMs = null, bool? countLikeAsFiller = null, string? fileName = null,
            CancellationToken cancellationToken = default)
            => ExplainCoreAsync(() => FromUrl(url, fileName), prompt, keyTerms, pauseThresholdMs, countLikeAsFiller, cancellationToken);

        /// <summary>
        /// <c>POST /v1/explain</c>: a child explaining their thinking. Returns their exact words with timings,
        /// pauses, fillers, self-corrections, key terms and word confidence. Features, not scores.
        /// </summary>
        /// <param name="audio">Audio stream; read to the end (not disposed).</param>
        /// <param name="prompt">The question the child was asked (at most 2000 characters). Returned as
        /// <see cref="ExplainResult.Prompt"/>; never used for transcription.</param>
        /// <param name="keyTerms">Words or short phrases to look for (at most 50, each at most 6 words / 60
        /// characters). Sent as one form field holding a JSON list, so a term may contain a comma.</param>
        /// <param name="pauseThresholdMs">Shortest silence counted as a pause, 200-5000 ms (server default 700).</param>
        /// <param name="countLikeAsFiller">Count "like" as a filler (server default false).</param>
        /// <param name="fileName">Upload file name; default "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<ExplainResult> ExplainAsync(Stream audio, string? prompt = null, IEnumerable<string>? keyTerms = null,
            int? pauseThresholdMs = null, bool? countLikeAsFiller = null, string? fileName = null,
            CancellationToken cancellationToken = default)
            => ExplainCoreAsync(() => AudioSource.FromStream(audio, fileName), prompt, keyTerms, pauseThresholdMs, countLikeAsFiller, cancellationToken);

        /// <summary>
        /// <c>POST /v1/explain</c>: a child explaining their thinking. Returns their exact words with timings,
        /// pauses, fillers, self-corrections, key terms and word confidence. Features, not scores.
        /// </summary>
        /// <param name="audio">Audio bytes.</param>
        /// <param name="prompt">The question the child was asked (at most 2000 characters). Returned as
        /// <see cref="ExplainResult.Prompt"/>; never used for transcription.</param>
        /// <param name="keyTerms">Words or short phrases to look for (at most 50, each at most 6 words / 60
        /// characters). Sent as one form field holding a JSON list, so a term may contain a comma.</param>
        /// <param name="pauseThresholdMs">Shortest silence counted as a pause, 200-5000 ms (server default 700).</param>
        /// <param name="countLikeAsFiller">Count "like" as a filler (server default false).</param>
        /// <param name="fileName">Upload file name; default "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<ExplainResult> ExplainAsync(byte[] audio, string? prompt = null, IEnumerable<string>? keyTerms = null,
            int? pauseThresholdMs = null, bool? countLikeAsFiller = null, string? fileName = null,
            CancellationToken cancellationToken = default)
            => ExplainCoreAsync(() => AudioSource.FromBytes(audio, fileName), prompt, keyTerms, pauseThresholdMs, countLikeAsFiller, cancellationToken);

        private Task<ExplainResult> ExplainCoreAsync(Func<AudioSource> source, string? prompt, IEnumerable<string>? keyTerms,
            int? pauseThresholdMs, bool? countLikeAsFiller, CancellationToken ct)
        {
            // Validate before reading the audio or sending anything. Term counts and lengths are left to
            // the server, which drops blanks and duplicates before it checks them.
            if (pauseThresholdMs is int p && (p < 200 || p > 5000))
            {
                throw new ArgumentOutOfRangeException(nameof(pauseThresholdMs), pauseThresholdMs, "pauseThresholdMs must be from 200 to 5000.");
            }
            var terms = new List<string>();
            if (keyTerms is not null)
            {
                foreach (var term in keyTerms)
                {
                    if (term is null)
                    {
                        throw new ArgumentException("keyTerms must not contain null.", nameof(keyTerms));
                    }
                    terms.Add(term);
                }
            }

            var fields = NoFields();
            if (prompt is not null)
            {
                fields.Add(new("prompt", prompt));
            }
            if (terms.Count > 0)
            {
                // One field holding a JSON list: the server never splits it, so a term may contain a comma.
                fields.Add(new("key_terms", JsonSerializer.Serialize(terms)));
            }
            if (pauseThresholdMs is int pt)
            {
                fields.Add(new("pause_threshold_ms", pt.ToString(CultureInfo.InvariantCulture)));
            }
            if (countLikeAsFiller is bool like)
            {
                fields.Add(new("count_like_as_filler", like ? "true" : "false"));
            }
            return LoadAndPostAsync<ExplainResult>("/v1/explain", source(), fields, ct);
        }

        // ---- transcribe --------------------------------------------------------------------

        /// <summary><c>POST /v1/transcribe</c>: word transcript from the word model.</summary>
        /// <param name="path">Path of an audio file, or an http(s):// URL to download it from.</param>
        /// <param name="fileName">Upload file name; default the file's own name (or the URL's last segment). Only its last part is sent.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<TranscribeResult> TranscribeAsync(string path, string? fileName = null, CancellationToken cancellationToken = default)
            => LoadAndPostAsync<TranscribeResult>("/v1/transcribe", FromPathOrUrl(path, fileName), NoFields(), cancellationToken);

        /// <summary><c>POST /v1/transcribe</c>: word transcript from the word model.</summary>
        /// <param name="url">An http(s) URL to download the audio from (no API key is sent to it).</param>
        /// <param name="fileName">Upload file name; default the URL's last path segment, else "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<TranscribeResult> TranscribeAsync(Uri url, string? fileName = null, CancellationToken cancellationToken = default)
            => LoadAndPostAsync<TranscribeResult>("/v1/transcribe", FromUrl(url, fileName), NoFields(), cancellationToken);

        /// <summary><c>POST /v1/transcribe</c>: word transcript from the word model.</summary>
        /// <param name="audio">Audio stream; read to the end (not disposed).</param>
        /// <param name="fileName">Upload file name; default "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<TranscribeResult> TranscribeAsync(Stream audio, string? fileName = null, CancellationToken cancellationToken = default)
            => LoadAndPostAsync<TranscribeResult>("/v1/transcribe", AudioSource.FromStream(audio, fileName), NoFields(), cancellationToken);

        /// <summary><c>POST /v1/transcribe</c>: word transcript from the word model.</summary>
        /// <param name="audio">Audio bytes.</param>
        /// <param name="fileName">Upload file name; default "audio".</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        public Task<TranscribeResult> TranscribeAsync(byte[] audio, string? fileName = null, CancellationToken cancellationToken = default)
            => LoadAndPostAsync<TranscribeResult>("/v1/transcribe", AudioSource.FromBytes(audio, fileName), NoFields(), cancellationToken);

        // ---- transport ---------------------------------------------------------------------

        private static List<KeyValuePair<string, string>> NoFields() => new();

        private async Task<T> LoadAndPostAsync<T>(string path, AudioSource source, List<KeyValuePair<string, string>> fields,
            CancellationToken ct) where T : LittleVoiceResult
        {
            ThrowIfDisposed();
            var audio = await source.LoadAsync(ct).ConfigureAwait(false);
            var url = Url(path);
            return await SendAsync<T>(() =>
            {
                // A fresh body per attempt, from the bytes buffered once.
                var form = new MultipartFormDataContent();
                var file = new ByteArrayContent(audio.Bytes);
                file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                file.Headers.ContentDisposition = FileDisposition(audio.FileName);
                form.Add(file);
                foreach (var field in fields)
                {
                    var part = new ByteArrayContent(Encoding.UTF8.GetBytes(field.Value));
                    part.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = Quote(field.Key) };
                    form.Add(part);
                }
                return new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
            }, false, ct).ConfigureAwait(false);
        }

        /// <summary>Which failures SendAsync retries.</summary>
        internal enum RetryMode
        {
            /// <summary>Every retryable failure (the default).</summary>
            All,
            /// <summary>Everything but a 429 (warmup: the server may ask to wait an hour).</summary>
            No429,
            /// <summary>Nothing (checkout: a retry could open a second payment session).</summary>
            None,
        }

        private async Task<T> SendAsync<T>(Func<HttpRequestMessage> build, bool acceptServiceUnavailable,
            CancellationToken ct, RetryMode retry = RetryMode.All) where T : LittleVoiceResult
        {
            ThrowIfDisposed();
            for (var attempt = 0; ; attempt++)
            {
                var (result, failure, retryable, retryAfter) = await AttemptAsync<T>(build, acceptServiceUnavailable, ct)
                    .ConfigureAwait(false);
                if (result is not null)
                {
                    return result;
                }
                if (!retryable || attempt >= _maxRetries || retry == RetryMode.None
                    || (retry == RetryMode.No429 && failure is ApiException { StatusCode: 429 }))
                {
                    throw failure!;
                }
                await _delay(RetryDelay(attempt, retryAfter, _random()), ct).ConfigureAwait(false);
            }
        }

        private async Task<(T? Result, LittleVoiceException? Failure, bool Retryable, TimeSpan? RetryAfter)> AttemptAsync<T>(
            Func<HttpRequestMessage> build, bool acceptServiceUnavailable, CancellationToken ct) where T : LittleVoiceResult
        {
            using var request = build();
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            if (_apiKey is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            }

            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (_timeout != Timeout.InfiniteTimeSpan)
            {
                attemptCts.CancelAfter(_timeout);
            }

            HttpResponseMessage? response = null;
            try
            {
                string body;
                try
                {
                    response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attemptCts.Token)
                        .ConfigureAwait(false);
                    body = await response.Content.ReadAsStringAsync(attemptCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException ex)
                {
                    // Our per-attempt timeout, or a caller-supplied HttpClient's own Timeout.
                    return (null, new ApiTimeoutException($"Request timed out after {_timeout.TotalSeconds:0.###} s.", ex), true, null);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException)
                {
                    return (null, new ApiConnectionException($"Connection error: {ex.Message}", ex), true, null);
                }

                var status = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    return (Parse<T>(body, status), null, false, null);
                }
                if (acceptServiceUnavailable && status == 503 && TryParseObject(body, out var root)
                    && root.TryGetProperty("status", out _))
                {
                    return (Parse<T>(body, status), null, false, null);
                }

                var retryAfter = ParseRetryAfter(response);
                var error = Errors.FromResponse(status, body, retryAfter, _apiKey != null);
                return (null, error, IsRetryable(status, error.Code), retryAfter);
            }
            finally
            {
                response?.Dispose();
            }
        }

        private static T Parse<T>(string body, int status) where T : LittleVoiceResult
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                var result = doc.RootElement.Deserialize<T>(Json.Options)
                    ?? throw new LittleVoiceException($"Empty response body (HTTP {status}).");
                result.Raw = doc.RootElement.Clone();
                return result;
            }
            catch (JsonException ex)
            {
                throw new LittleVoiceException($"Could not parse the response (HTTP {status}): {ex.Message}", ex);
            }
        }

        internal static bool IsRetryable(int status, string code) => status switch
        {
            408 or 502 or 503 or 504 => true,
            429 => code is ErrorCodes.RateLimited or ErrorCodes.TooManyConcurrent,
            _ => false,
        };

        /// <summary>Retry-After honoured (capped at 60 s), else min(0.5 * 2^attempt, 8) s times jitter in [0.75, 1.25].</summary>
        internal static TimeSpan RetryDelay(int attempt, TimeSpan? retryAfter, double random)
        {
            if (retryAfter is TimeSpan ra)
            {
                return ra > MaxRetryAfter ? MaxRetryAfter : ra;
            }
            var seconds = Math.Min(0.5 * Math.Pow(2, attempt), 8.0);
            var jitter = 0.75 + (0.5 * random);
            return TimeSpan.FromSeconds(seconds * jitter);
        }

        private static TimeSpan? ParseRetryAfter(HttpResponseMessage response)
        {
            if (!response.Headers.TryGetValues("Retry-After", out var values))
            {
                return null;
            }
            foreach (var value in values)
            {
                if (double.TryParse(value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var s)
                    && s <= TimeSpan.MaxValue.TotalSeconds)
                {
                    return TimeSpan.FromSeconds(s);
                }
            }
            return null;
        }

        internal static bool TryParseObject(string body, out JsonElement root)
        {
            root = default;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }
                root = doc.RootElement.Clone();
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        /// <summary>Plain decimal, invariant culture, never an exponent ("50", "0.5").</summary>
        internal static string FormatNumber(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Number must be finite.");
            }
            return ((decimal)value).ToString(CultureInfo.InvariantCulture);
        }

        private Uri Url(string pathAndQuery) => new Uri(BaseUrl + pathAndQuery, UriKind.Absolute);

        private static string Quote(string value) => "\"" + value + "\"";

        private static ContentDispositionHeaderValue FileDisposition(string fileName)
        {
            var disposition = new ContentDispositionHeaderValue("form-data") { Name = Quote("audio") };
            var safe = new StringBuilder();
            var ascii = true;
            foreach (var c in fileName)
            {
                if (c is '"' or '\\' or '\r' or '\n')
                {
                    continue;
                }
                if (c < 0x20 || c > 0x7e)
                {
                    ascii = false;
                }
                safe.Append(c);
            }
            if (safe.Length == 0)
            {
                safe.Append("audio");
            }
            if (ascii)
            {
                disposition.FileName = Quote(safe.ToString());
            }
            else
            {
                disposition.FileName = Quote("audio");
                disposition.FileNameStar = safe.ToString();
            }
            return disposition;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(LittleVoiceClient));
            }
        }

        /// <summary>Disposes the HttpClient if this client created it.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (_ownsHttp)
            {
                _http.Dispose();
            }
        }
    }
}
