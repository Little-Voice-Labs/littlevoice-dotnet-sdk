using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace LittleVoice.Tests;

/// <summary>A captured request, snapshotted inside the handler (the client disposes the original).</summary>
public sealed class CapturedRequest
{
    public HttpMethod Method { get; init; } = HttpMethod.Get;
    public Uri Uri { get; init; } = new("http://x");
    public HttpRequestHeaders Headers { get; init; } = null!;
    public string? ContentType { get; init; }
    /// <summary>Text fields by name; a repeated field keeps its last value (see <see cref="FieldList"/>).</summary>
    public Dictionary<string, string> Fields { get; } = new();
    /// <summary>Every text field in the order sent, repeats included.</summary>
    public List<KeyValuePair<string, string>> FieldList { get; } = new();
    public Dictionary<string, (string? FileName, string? ContentType, byte[] Bytes)> Files { get; } = new();
    /// <summary>The body text of a non-multipart request (e.g. JSON); null when there is no body.</summary>
    public string? Body { get; set; }
}

/// <summary>Replays queued responses and records every request. No network.</summary>
public sealed class FakeHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _responses = new();

    public List<CapturedRequest> Requests { get; } = new();

    public FakeHandler Respond(int status, string body, Action<HttpResponseMessage>? configure = null)
    {
        _responses.Enqueue((_, _) =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            configure?.Invoke(response);
            return Task.FromResult(response);
        });
        return this;
    }

    public FakeHandler RespondJson(int status, string json, string? retryAfter = null)
        => Respond(status, json, r =>
        {
            if (retryAfter is not null)
            {
                r.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
            }
        });

    public FakeHandler Throw(Exception ex)
    {
        _responses.Enqueue((_, _) => Task.FromException<HttpResponseMessage>(ex));
        return this;
    }

    public FakeHandler Hang()
    {
        _responses.Enqueue(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        });
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var captured = new CapturedRequest
        {
            Method = request.Method,
            Uri = request.RequestUri!,
            Headers = request.Headers,
            ContentType = request.Content?.Headers.ContentType?.MediaType,
        };
        if (request.Content is MultipartFormDataContent form)
        {
            foreach (var part in form)
            {
                var disposition = part.Headers.ContentDisposition!;
                var name = disposition.Name!.Trim('"');
                var bytes = await part.ReadAsByteArrayAsync(cancellationToken);
                if (disposition.FileName is not null || disposition.FileNameStar is not null)
                {
                    captured.Files[name] = (disposition.FileName?.Trim('"'), part.Headers.ContentType?.MediaType, bytes);
                }
                else
                {
                    var value = Encoding.UTF8.GetString(bytes);
                    captured.Fields[name] = value;
                    captured.FieldList.Add(new(name, value));
                }
            }
        }
        else if (request.Content is not null)
        {
            captured.Body = await request.Content.ReadAsStringAsync(cancellationToken);
        }
        Requests.Add(captured);
        if (_responses.Count == 0)
        {
            throw new InvalidOperationException("No response queued for " + request.RequestUri);
        }
        return await _responses.Dequeue()(request, cancellationToken);
    }
}

/// <summary>A client wired to a <see cref="FakeHandler"/>, recording retry delays instead of sleeping.</summary>
public sealed class TestClient : IDisposable
{
    public TestClient(Action<LittleVoiceClientOptions>? configure = null)
    {
        Handler = new FakeHandler();
        Http = new HttpClient(Handler);
        var options = new LittleVoiceClientOptions
        {
            ApiKey = "lv_test_key",
            BaseUrl = "http://lv.test/",
            HttpClient = Http,
            Delay = (d, _) =>
            {
                Delays.Add(d);
                return Task.CompletedTask;
            },
            Random = () => 0.5, // jitter factor exactly 1.0
        };
        configure?.Invoke(options);
        Client = new LittleVoiceClient(options);
    }

    public FakeHandler Handler { get; }
    public HttpClient Http { get; }
    public LittleVoiceClient Client { get; }
    public List<TimeSpan> Delays { get; } = new();

    public void Dispose()
    {
        Client.Dispose();
        Http.Dispose();
    }
}

public static class Bodies
{
    public static readonly byte[] Audio = { 0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4 };

    public const string Score = """
    {
      "littlevoice_version": "0.9.0",
      "mode": "gop",
      "gop_threshold": 50.0,
      "mean_score": 71,
      "expected_ipa": "ʃ ɪ p",
      "heard_ipa": "s ɪ p",
      "heard_ipa_raw": "sɪp",
      "phone_error_rate": 0.3333,
      "counts": {"expected_phones": 3, "substitutions": 1, "deletions": 0, "insertions": 0},
      "tolerance": 0,
      "words": [{
        "word": "ship", "expected": "ʃ ɪ p", "heard": "s ɪ p", "correct": true, "start": 0.12, "end": 0.55,
        "errors": [{"type": "substitution", "expected": "ʃ", "heard": "s", "position": 0}],
        "match_correct": false, "score": 71, "sounded_like": {"ʃ": "s"},
        "phone_scores": [{"phone": "ʃ", "score": 32}, {"phone": "ɪ", "score": 90}, {"phone": "p", "score": 91}],
        "brand_new_word_field": [1, 2, 3]
      }],
      "alignment": [
        {"type": "substitution", "expected": "ʃ", "heard": "s", "word": 0, "position": 0, "start": 0.12, "end": 0.2},
        {"type": "match", "expected": "ɪ", "heard": "ɪ", "word": 0, "position": 1, "start": null, "end": null}
      ],
      "duration_s": 1.2, "inference_s": 0.08, "processing_s": 0.1,
      "notes": ["Scores support a teacher's judgment; they are not a diagnosis or placement decision."],
      "some_future_field": {"nested": true}
    }
    """;

    public static string Usage(string minutesRemaining) => $$"""
    {
      "tier": "payg", "price_plan": "payg-2026", "rate_usd_per_minute": 0.045, "this_call_seconds": 2,
      "this_call_cost_usd": 0.0015, "requests_per_minute_limit": 60, "requests_remaining_this_minute": 59,
      "minutes_used": 12.5, "minutes_used_period": "calendar_month", "minutes_remaining": {{minutesRemaining}},
      "next_expiry": "2027-06-01"
    }
    """;

    public static string Error(string code, string message, string extra = "", string? usage = null) => $$"""
    {
      "error": {"code": "{{code}}", "message": "{{message}}"{{extra}}},
      "littlevoice_version": "0.9.0"{{(usage is null ? "" : ", \"usage\": " + usage)}}
    }
    """;
}
