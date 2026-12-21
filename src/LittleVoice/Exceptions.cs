using System;

namespace LittleVoice
{
    /// <summary>Base class of every exception the Little Voice SDK throws (argument errors aside).</summary>
    public class LittleVoiceException : Exception
    {
        /// <summary>Creates the exception.</summary>
        public LittleVoiceException(string message, Exception? innerException = null)
            : base(message, innerException)
        {
        }
    }

    /// <summary>The request never got an HTTP response (DNS failure, refused connection, reset...).</summary>
    public class ApiConnectionException : LittleVoiceException
    {
        /// <summary>Creates the exception.</summary>
        public ApiConnectionException(string message, Exception? innerException = null)
            : base(message, innerException)
        {
        }
    }

    /// <summary>An attempt took longer than <see cref="LittleVoiceClientOptions.Timeout"/>.</summary>
    public class ApiTimeoutException : ApiConnectionException
    {
        /// <summary>Creates the exception.</summary>
        public ApiTimeoutException(string message, Exception? innerException = null)
            : base(message, innerException)
        {
        }
    }

    /// <summary>The server answered with a non-2xx status.</summary>
    public class ApiException : LittleVoiceException
    {
        /// <summary>Creates the exception.</summary>
        public ApiException(
            int statusCode,
            string code,
            string message,
            string? docsUrl = null,
            string? buyUrl = null,
            TimeSpan? retryAfter = null,
            Usage? usage = null,
            string? body = null)
            : base(message)
        {
            StatusCode = statusCode;
            Code = code;
            DocsUrl = docsUrl;
            BuyUrl = buyUrl;
            RetryAfter = retryAfter;
            Usage = usage;
            Body = body;
        }

        /// <summary>HTTP status code.</summary>
        public int StatusCode { get; }

        /// <summary>Machine-readable error code, e.g. <c>rate_limited</c>; <c>http_error</c> when the body had none. See <see cref="ErrorCodes"/>.</summary>
        public string Code { get; }

        /// <summary>Link to documentation about this error, when the server sent one.</summary>
        public string? DocsUrl { get; }

        /// <summary>Where to buy more minutes (on 402 insufficient_minutes).</summary>
        public string? BuyUrl { get; }

        /// <summary>The <c>Retry-After</c> header, when present.</summary>
        public TimeSpan? RetryAfter { get; }

        /// <summary>The account's usage report, when the server sent one (keyed calls).</summary>
        public Usage? Usage { get; }

        /// <summary>The raw response body text.</summary>
        public string? Body { get; }
    }

    /// <summary>401: the API key is missing, invalid or revoked.</summary>
    public class AuthenticationException : ApiException
    {
        /// <summary>Creates the exception.</summary>
        public AuthenticationException(int statusCode, string code, string message, string? docsUrl = null,
            string? buyUrl = null, TimeSpan? retryAfter = null, Usage? usage = null, string? body = null)
            : base(statusCode, code, message, docsUrl, buyUrl, retryAfter, usage, body)
        {
        }
    }

    /// <summary>402: the prepaid balance is too small for this clip. See <see cref="ApiException.BuyUrl"/>.</summary>
    public class InsufficientMinutesException : ApiException
    {
        /// <summary>Creates the exception.</summary>
        public InsufficientMinutesException(int statusCode, string code, string message, string? docsUrl = null,
            string? buyUrl = null, TimeSpan? retryAfter = null, Usage? usage = null, string? body = null)
            : base(statusCode, code, message, docsUrl, buyUrl, retryAfter, usage, body)
        {
        }
    }

    /// <summary>403: the account is suspended or the key may not make this call.</summary>
    public class PermissionDeniedException : ApiException
    {
        /// <summary>Creates the exception.</summary>
        public PermissionDeniedException(int statusCode, string code, string message, string? docsUrl = null,
            string? buyUrl = null, TimeSpan? retryAfter = null, Usage? usage = null, string? body = null)
            : base(statusCode, code, message, docsUrl, buyUrl, retryAfter, usage, body)
        {
        }
    }

    /// <summary>
    /// 429. <see cref="ApiException.Code"/> says which limit: <c>rate_limited</c>, <c>too_many_concurrent</c>
    /// (both retried automatically) or <c>daily_passage_limit</c> (not retried).
    /// </summary>
    public class RateLimitException : ApiException
    {
        /// <summary>Creates the exception.</summary>
        public RateLimitException(int statusCode, string code, string message, string? docsUrl = null,
            string? buyUrl = null, TimeSpan? retryAfter = null, Usage? usage = null, string? body = null)
            : base(statusCode, code, message, docsUrl, buyUrl, retryAfter, usage, body)
        {
        }
    }
}
