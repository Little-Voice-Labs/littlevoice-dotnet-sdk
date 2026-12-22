# Little Voice .NET SDK

The official .NET client for the [Little Voice](https://littlevoicelabs.com) API, which scores children's
speech: the sounds a child said, how each word was pronounced, how a passage was read, and how a child
explained their thinking.

- Targets .NET 8. Its only dependency is the .NET base library (`HttpClient`, `System.Text.Json`).
- Async throughout. Every method takes a `CancellationToken`.
- Retries rate limits and transient failures for you. Failed calls are never billed.

> Scores support a teacher's judgment; they are not a diagnosis or placement decision.
> Keep this sentence in any UI that shows the scores.

## Install

```sh
dotnet add package LittleVoice
```

## Quickstart: score a word

```csharp
using LittleVoice;

using var lv = new LittleVoiceClient(Environment.GetEnvironmentVariable("LITTLEVOICE_API_KEY"));

var result = await lv.ScoreAsync("ship.wav", text: "ship", mode: "gop");

Console.WriteLine($"{result.ExpectedIpa} -> {result.HeardIpa}  (phone error rate {result.PhoneErrorRate})");
foreach (var word in result.Words)
{
    Console.WriteLine($"{word.Word}: correct={word.Correct} score={word.Score}");
    foreach (var phone in word.PhoneScores)          // gop mode only
    {
        Console.WriteLine($"  {phone.Phone} {phone.Score}");
    }
}
```

`mode` is `"match"` (the default: counts sound errors per word against `tolerance`) or `"gop"` (also gives
each word and each expected sound a 0-100 goodness-of-pronunciation score; a word is correct when its score
is at least `gopThreshold`, default 50). Give `text` or `expectedIpa` (IPA overrides the text lookup); the
SDK throws `ArgumentException` before sending anything if you give neither.

## Read a passage

```csharp
var reading = await lv.ReadAsync("reading.webm", passage: "The horse ran to the barn.");

Console.WriteLine(reading.WordsCorrectPerMinute);
Console.WriteLine($"{reading.CorrectWords}/{reading.PassageWords} correct, accuracy {reading.Accuracy}");
foreach (var word in reading.Words)
{
    // correct, substitution, omission, self_correction, not_reached or possible_misread
    Console.WriteLine($"{word.Word}: {word.Result} {word.Said}");
}
```

Up to 2 minutes of audio. `misreadThreshold` (0-100) flags words the word model accepted but that scored low
on pronunciation as `possible_misread`.

## Explain your thinking (oral reasoning)

```csharp
var explanation = await lv.ExplainAsync("explanation.webm",
    prompt: "How did you solve 23 + 18?",
    keyTerms: new[] { "tens", "regroup", "because" });

Console.WriteLine(explanation.Transcript);
foreach (var term in explanation.KeyTerms)
{
    Console.WriteLine($"{term.Term}: said {term.Count} time(s)");
}
Console.WriteLine($"{explanation.Timing.WordsPerMinute} words/min, {explanation.Timing.Pauses.Count} pauses, " +
                  $"{explanation.Fillers.Count} fillers, {explanation.SelfCorrections.Count} self-corrections");
```

A child explaining their thinking, up to 2 minutes. Returns their exact words (`Words`: each with `Start`,
`End` and `Confidence`, which can be `null`, and `Filler`, `FillerBefore` and `TimingEstimated`), `Timing`
(speaking rate and every pause), `Fillers`, `SelfCorrections` (`repeat` or `restart`), `KeyTerms` (whether
and when each term was said), `LowConfidenceWords` and `Flags`. Indexes such as `Pause.AfterWord` point
into `Words`.

- `prompt` (optional, at most 2000 characters) is the question asked. It comes back as `Prompt` and is
  never used for transcription.
- `keyTerms` (optional, at most 50, each at most 6 words or 60 characters) go up as one form field holding
  a JSON list, so a term may contain a comma. Matching ignores case and simple word endings ("add" matches
  "added"); a multi-word term must be said in order.
- `pauseThresholdMs` (200-5000, server default 700) is the shortest silence counted as a pause.
- `countLikeAsFiller` (server default `false`) counts "like" as a filler.

These are features, not scores: they describe how the child spoke and which terms they used, not whether
the explanation is right.

## Audio input

Every audio method has three overloads: a file path, a `Stream` (read to the end, not disposed), or a
`byte[]`. Every overload takes `fileName:` to name the upload; without it, a path or a `FileStream` is
named after its file, and anything else is sent as `"audio"`. Only the last part of a name
is sent, never its directories, and you shouldn't put student names or IDs in it. WAV, FLAC, MP3, M4A, OGG
and WebM are accepted; the server detects the format.

```csharp
await lv.ScoreAsync("ship.wav", text: "ship");
await lv.ScoreAsync(stream, text: "ship", fileName: "ship.wav");
await lv.ScoreAsync(bytes, text: "ship");
```

## Other methods

| Method | Endpoint | Returns |
|---|---|---|
| `PhonemesAsync(audio)` | `POST /v1/phonemes` | `PhonemesResult`: heard IPA, each symbol with start/end times |
| `ScoreAsync(audio, text:, expectedIpa:, tolerance:, mode:, gopThreshold:)` | `POST /v1/score` | `ScoreResult` |
| `ReadAsync(audio, passage, misreadThreshold:)` | `POST /v1/read` | `ReadResult` |
| `ExplainAsync(audio, prompt:, keyTerms:, pauseThresholdMs:, countLikeAsFiller:)` | `POST /v1/explain` | `ExplainResult` |
| `TranscribeAsync(audio)` | `POST /v1/transcribe` | `TranscribeResult`: word transcript and chunks |
| `G2PAsync(text)` | `GET /v1/g2p` | `G2PResult`: the expected IPA the scorer compares against |
| `HealthAsync()` | `GET /healthz` | `HealthResult`; returned for 200 and for 503 (`Status` is `loading` or `error`) |

```csharp
var heard = await lv.PhonemesAsync("ship.wav");
Console.WriteLine(heard.HeardIpa);

var ipa = await lv.G2PAsync("ship red");
Console.WriteLine(ipa.ExpectedIpa);

var health = await lv.HealthAsync();
Console.WriteLine($"{health.Status}, word service {health.WordService}");
```

Every result has a `Raw` property (`JsonElement`) with the whole response, including fields newer than this
SDK. Keyed calls also return `Usage`: tier, this call's billed seconds, rate and cost, `MinutesUsed`
(`MinutesUsedPeriod` is `lifetime` on Free, `calendar_month` on Pay as you go and Custom), and
`MinutesRemaining`. Every plan is prepaid, Custom included, so `MinutesRemaining` is always a number;
`NextExpiry` (YYYY-MM-DD) is set on any tier when some minutes have an expiry date. `RateUsdPerMinute`
is the rate actually paid for the call and can be a blended value such as `0.04333`.

## Configuration

```csharp
using var lv = new LittleVoiceClient(new LittleVoiceClientOptions
{
    ApiKey = "lv_live_...",
    BaseUrl = "https://api.littlevoicelabs.com",
    Timeout = TimeSpan.FromSeconds(300),
    MaxRetries = 2,
    HttpClient = httpClientFromFactory,   // optional
});
```

| Option | Default | Notes |
|---|---|---|
| `ApiKey` | env `LITTLEVOICE_API_KEY` | Sent as `Authorization: Bearer <key>`, trimmed. A blank key, or none, sends no header. `client.ApiKey` gives the key in use. |
| `BaseUrl` | env `LITTLEVOICE_BASE_URL`, else `https://api.littlevoicelabs.com` | Trailing `/` is removed. |
| `Timeout` | 300 s | Per attempt: long enough for a 3-minute reading plus a GPU cold start. |
| `MaxRetries` | 2 | Up to 3 attempts in all. |
| `HttpClient` | created and owned by the client | Pass one from `IHttpClientFactory`; the SDK won't dispose it. Its own `Timeout` also applies. |

`LittleVoiceClient` is thread-safe; create one and reuse it. Disposing it disposes the `HttpClient` only if
the SDK created it.

## Errors and retries

Everything the SDK throws (apart from argument errors) derives from `LittleVoiceException`:

```
LittleVoiceException
├── ApiConnectionException          no HTTP response (DNS, refused, reset)
│   └── ApiTimeoutException         an attempt took longer than Timeout
└── ApiException                    non-2xx: StatusCode, Code, Message, DocsUrl, BuyUrl, RetryAfter, Usage, Body
    ├── AuthenticationException     401 invalid or missing key
    ├── InsufficientMinutesException 402 balance too low; see BuyUrl
    ├── PermissionDeniedException   403 e.g. account suspended
    └── RateLimitException          429; Code says which limit
```

**429 and 402 are different.** A 429 means *slow down*: `rate_limited` (requests per minute) and
`too_many_concurrent` are retried automatically, honouring `Retry-After` (up to 60 s). A 429 with
`daily_passage_limit` is not retried: the count resets at midnight UTC. A 402 means *out of minutes*: it is
never retried; send the account holder to `BuyUrl`.

The SDK also retries connection errors, timeouts and HTTP 408, 502, 503 and 504, waiting
`min(0.5 × 2^attempt, 8)` seconds with ±25% jitter unless the server sent `Retry-After`. Other 4xx and
500 are not retried. Failed calls are never billed, so retries are safe. Audio is buffered once and re-sent on
each attempt.

```csharp
try
{
    var result = await lv.ScoreAsync("ship.wav", text: "ship");
}
catch (RateLimitException e) when (e.Code == ErrorCodes.DailyPassageLimit)
{
    Console.WriteLine("Daily passage limit reached; try again tomorrow.");
}
catch (InsufficientMinutesException e)
{
    Console.WriteLine($"Out of minutes. Buy more at {e.BuyUrl}");
}
catch (ApiException e)
{
    Console.WriteLine($"{e.StatusCode} {e.Code}: {e.Message} ({e.DocsUrl})");
}
catch (ApiConnectionException e)
{
    Console.WriteLine($"Could not reach Little Voice: {e.Message}");
}
```

## Named values

Fields with a fixed set of values are plain strings, so a value a newer server adds never breaks
parsing. Compare them with these constants (and treat anything else as unknown):

| Class | Values of |
|---|---|
| `ScoreModes` | the `mode` you pass to `ScoreAsync`, and `ScoreResult.Mode` |
| `ReadWordResults` | `ReadWord.Result`: `Correct`, `Substitution`, `Omission`, `SelfCorrection`, `NotReached`, `PossibleMisread` |
| `InsertionTypes` | `Insertion.Type`: `Insertion`, `Repetition` |
| `ReadFlags` | `ReadResult.Flags`, e.g. `NoisyAudio`, `PossibleMisread`, `NoTiming` |
| `SelfCorrectionTypes` | `SelfCorrection.Type`: `Repeat`, `Restart` |
| `ExplainFlags` | `ExplainResult.Flags`: `NoisyAudio`, `ForcedChunkCut`, `NoWordsRecognised`, `ConfidenceUnavailable` |
| `PhoneErrorTypes` | `PhoneError.Type`: `Substitution`, `Deletion`, `Insertion` |
| `AlignmentOpTypes` | `AlignmentOp.Type`: `Match` plus the three above |
| `HealthStatuses`, `WordServiceStatuses` | `HealthResult.Status` and `HealthResult.WordService` |
| `ErrorCodes` | `ApiException.Code`, e.g. `NoSpeech`, `AudioTooLong`, `WordServiceUnavailable` |

```csharp
var reading = await lv.ReadAsync("reading.webm", passage: "The horse ran to the barn.");
foreach (var word in reading.Words.Where(w => w.Result != ReadWordResults.Correct))
    Console.WriteLine($"{word.Word}: {word.Result}");
if (reading.Flags.Contains(ReadFlags.NoisyAudio))
    Console.WriteLine("The recording was noisy: check the result by ear.");
```

## Local server

A Little Voice server running locally needs no key:

```csharp
using var lv = new LittleVoiceClient(new LittleVoiceClientOptions { BaseUrl = "http://127.0.0.1:8080" });
```

or set `LITTLEVOICE_BASE_URL=http://127.0.0.1:8080` and leave `LITTLEVOICE_API_KEY` unset.

## Example

[`examples/Quickstart`](examples/Quickstart/Program.cs) scores a clip from the command line:

```sh
export LITTLEVOICE_API_KEY=lv_live_...
dotnet run --project examples/Quickstart -- ship.wav "ship"
```

## Development

```sh
dotnet build
dotnet test
dotnet pack src/LittleVoice -c Release -o out
```

The unit tests use a fake `HttpMessageHandler` and never touch the network. Live smoke tests run only when
`LITTLEVOICE_LIVE_BASE_URL` is set (clip paths can be overridden with `LITTLEVOICE_LIVE_CLIP`); the read,
explain and transcribe live tests also need `LITTLEVOICE_LIVE_READ=1` (clip: `LITTLEVOICE_LIVE_READ_CLIP`).
