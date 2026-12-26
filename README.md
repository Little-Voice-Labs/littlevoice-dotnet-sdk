# Little Voice .NET SDK

Score children's speech from .NET: the sounds a child said, how each word was pronounced, how a passage was
read, and how a child explained their thinking.

## Install

Coming to NuGet as `LittleVoice`. Until then, clone the repo and reference the project:

```sh
git clone https://github.com/Little-Voice-Labs/littlevoice-dotnet-sdk
dotnet add reference littlevoice-dotnet-sdk/src/LittleVoice/LittleVoice.csproj
```

.NET 8 or later, no other dependencies. Keep your API key on your server, never in an app you ship.

## Get an API key

1. Sign up at **[littlevoicelabs.com/signup](https://littlevoicelabs.com/signup)** with your work
   email (personal addresses like Gmail aren't accepted). We email you a 6-digit code to confirm it.
2. Your account starts with **30 free minutes** of audio, every endpoint included.
3. On your [dashboard](https://littlevoicelabs.com/dashboard), under **API keys**, name a key and
   click **Create key**. Copy it straight away: it's shown only once.
4. Put it in your server's environment:

   ```bash
   export LITTLEVOICE_API_KEY=lv_live_...
   ```

Already have an account? [Sign in](https://littlevoicelabs.com/signin). Pricing is at
[littlevoicelabs.com/pricing](https://littlevoicelabs.com/pricing). If a call is made without a
key, the error message says where to get one.

## Quickstart

```csharp
using LittleVoice;

using var lv = new LittleVoiceClient();   // reads LITTLEVOICE_API_KEY

var result = await lv.ScoreAsync(Samples.Word.Audio, Samples.Word.Text, scores: true);
foreach (var word in result.Words)
    Console.WriteLine($"{word.Word}: {word.Score}");   // ship: 100, red: 100
```

Your own recording works the same way: `await lv.ScoreAsync("ship.wav", "ship", scores: true);`

## What you can call

```csharp
// How each word was said, with a 0-100 score per word and per sound
var score = await lv.ScoreAsync("ship.wav", "ship red", scores: true);
// score.Words[0] → Word "ship", Correct true, Score 100, PhoneScores [ʃ:100 ɪ:100 p:100], SoundedLike {}

// A passage reading
var reading = await lv.ReadAsync(Samples.Reading.Audio, Samples.Reading.Passage);
// reading.Passage (as sent), Accuracy 0.95, WordsCorrectPerMinute; the word "mat" → Result "substitution", Said "hat"

// A child explaining their thinking (features, not scores)
var e = Samples.Explanation;
var explanation = await lv.ExplainAsync(e.Audio, e.Prompt, e.KeyTerms);
// explanation.Transcript, KeyTerms → tens/regroup/because all Said, Timing, Fillers, SelfCorrections

var heard = await lv.PhonemesAsync("ship.wav");        // heard.HeardIpa "ʃɪp ɹɛd", each sound with times
var text = await lv.TranscribeAsync("reading.webm");   // text.Text, the words heard
var ipa = await lv.G2PAsync("ship red");               // ipa.ExpectedIpa, what the scorer compares against
var warm = await lv.WarmupAsync();                     // warm.Status "warming"; call when a user is about to record

// Buying minutes
var prices = await lv.PricingAsync();                  // prices.Packs: Code "starter", Minutes 200, PriceUsd "10.00"
var offers = await lv.OffersAsync();                   // your private custom offers, if any
var checkout = await lv.CheckoutAsync(pack: "starter"); // open checkout.CheckoutUrl in a browser to pay
var bought = await lv.PurchasesAsync();                // bought.Purchases[0].Status "paid" once payment clears
```

`Samples.Word`, `Samples.Reading` and `Samples.Explanation` are bundled recordings so you can try every call
before you have audio of your own. Synthetic adult speech (Piper, public-domain LJSpeech voice), for trying
the API; not children's speech.

> **Scores support a teacher's judgment; they are not a diagnosis or placement decision.**
> Keep this sentence in any UI that shows the scores.

## Reference

### Audio inputs

Every audio method (`ScoreAsync`, `ReadAsync`, `ExplainAsync`, `PhonemesAsync`, `TranscribeAsync`) takes:

- a **file path** (`string`),
- an **http(s) URL**, as a `string` starting with `http://` or `https://` or as a `Uri`. It is downloaded
  once, before the API call, with the client's timeout and no retries; redirects are followed. Your API key
  and Little Voice headers are never sent to that host. A non-2xx answer or a body over 50 MB throws
  `LittleVoiceException` (`Could not download audio from https://host/path: HTTP 404`); no connection throws
  `ApiConnectionException`.
- a **`Stream`** (read to the end, not disposed) or **`byte[]`**.

Every overload takes `fileName:` to name the upload. Without it, a path or `FileStream` is named after its
file, a URL after its last path segment, and anything else is sent as `"audio"`. Only the last part of a
name is sent, never its directories; don't put student names or IDs in it. WAV, FLAC, MP3, M4A, OGG and WebM
are accepted; the server detects the format. Bundled samples have a `FileName` (`word.ogg`, ...) if you
want to pass it.

### Options

| Method | Options |
|---|---|
| `ScoreAsync(audio, text, ...)` | `text` or `expectedIpa:` (IPA overrides the text lookup; give one or the call throws `ArgumentException` before sending). `scores:` adds a 0-100 score per word and per sound, and `SoundedLike`. `passScore:` with scores, a word scoring at least this is correct (0 < x ≤ 100, server default 50); it turns scores on, and with `scores: false` throws. `allowedErrors:` without scores, sound errors allowed per word before it's marked wrong (≥ 0, server default 0). |
| `ReadAsync(audio, passage, ...)` | Up to 2 minutes of audio. `misreadThreshold:` (0-100) flags words the word model accepted but that scored low on pronunciation as `possible_misread`. Word results: `correct`, `substitution`, `omission`, `self_correction`, `not_reached`, `possible_misread`. |
| `ExplainAsync(audio, prompt, keyTerms, ...)` | Up to 2 minutes. `prompt` (≤ 2000 characters) comes back as `Prompt` and is never used for transcription. `keyTerms` (≤ 50, each ≤ 6 words or 60 characters) go up as one JSON-list field, so a term may contain a comma; matching ignores case and simple endings ("add" matches "added"); a multi-word term must be said in order. `pauseThresholdMs:` (200-5000, server default 700). `countLikeAsFiller:` (server default false). |
| `PhonemesAsync(audio)`, `TranscribeAsync(audio)` | `fileName:` only. |
| `G2PAsync(text)` | — |
| `HealthAsync()` | Returns `HealthResult` for 200 and for 503 (`Status` is `loading` or `error`). |
| `WarmupAsync()` | `POST /v1/warmup?source=sdk`. Starts the word model (used by read, transcribe and explain) so the first of those calls doesn't wait for a cold start. Returns at once; needs no API key and uses no minutes. Call it when a user is about to record. `WarmupResult.Status` is `warming`, `warm` or `skipped`; too many from one address throws `RateLimitException` at once (not retried), and a server with warm-ups off answers 404 (`ApiException`). |
| `PricingAsync()` | `GET /v1/pricing`. Public prices: the packs on sale, their rates and the free minutes. Needs no API key. `PricingResult`: `Currency`, `PriceBookVersion`, `FreeMinutes`, `FreeMinutesNeedCard`, `Billing` (`Unit`, `MinimumSeconds`, `RoundUpToSeconds`), `Packs` (`Code`, `Name`, `Minutes`, `PriceCents`, `PriceUsd`, `RateCentsPerMinute`, `RateUsdPerMinute`), `Expiry` (`Months`, `AppliesToFreeMinutes`). 503 `pricing_unavailable` is retried. |
| `OffersAsync()` | `GET /v1/offers`. Your account's private custom offers that can be bought now: `Offers` (`Id`, `Name`, `Minutes`, `RateUsdPerMinute`, `PriceUsd`, `LastBuyOn` or `null`) and `Usage`. |
| `PurchasesAsync()` | `GET /v1/purchases`. Your recent purchases, newest first (up to 20), and their state: `Purchases` (`CheckoutId`, `PackCode` or `OfferId`, `Name`, `Minutes`, `PriceUsd`, `Status` — see `PurchaseStatuses` —, `CreatedAt`, `PaidAt` or `null`) and `Usage`. |
| `CheckoutAsync(pack: ...)` or `CheckoutAsync(offer: ...)` | `POST /v1/checkout`. Starts a checkout for one pack (a code from `PricingAsync`) or one of your custom offers (an id from `OffersAsync`). Give exactly one, not blank, or it throws `ArgumentException` before sending. Open `CheckoutUrl` in a browser to pay; the minutes are added once payment clears (bank transfers show as `payment_pending` in `PurchasesAsync` until then). Returns `CheckoutId`, `CheckoutUrl`, `Purchase` (`PackCode`, `OfferId`, `Name`, `Minutes`, `PriceUsd`, `PriceBookVersion`). Never retried, so a failure can't open a second checkout. Errors (`ApiException`): 404 `unknown_pack` / `unknown_offer`, 422 `invalid_request`, 503 `billing_unavailable` (buying isn't open yet, or the payment provider failed). |

Every method also takes a `CancellationToken`. `ScoreAsync`'s `scores`, `passScore` and `allowedErrors` come
after `cancellationToken`, so pass them by name.

Old names still work: `mode: "gop"` / `"match"` (= `scores: true` / `false`, constants in `ScoreModes`),
`gopThreshold:` (= `passScore`, without turning scores on) and `tolerance:` (= `allowedErrors`). Giving a new
name and its old name with different values throws `ArgumentException` before any request.

`ExplainAsync` returns the child's exact words (`Words`, each with `Start`, `End`, `Confidence` (may be
`null`), `Filler`, `FillerBefore`, `TimingEstimated`), `Timing` (speaking rate and every pause),
`Fillers`, `SelfCorrections` (`repeat` or `restart`), `KeyTerms` (whether and when each was said),
`LowConfidenceWords` and `Flags`. Indexes such as `Pause.AfterWord` point into `Words`. These describe how
the child spoke, not whether the explanation is right.

Prices and rates in the billing results (`PriceUsd`, `RateUsdPerMinute`, `RateCentsPerMinute`) are decimal
strings exactly as the server sends them (`"10.00"`, `"0.045"`); parse them with
`decimal.Parse(value, CultureInfo.InvariantCulture)` if you need numbers. Dates are ISO 8601 strings.

### Results and usage

Every result has a `Raw` property (`JsonElement`) with the whole response, including fields newer than this
SDK. Keyed calls also return `Usage`: tier, this call's billed seconds, rate and cost, `MinutesUsed`
(`MinutesUsedPeriod` is `lifetime` on Free, `calendar_month` on Pay as you go and Custom), and
`MinutesRemaining`. Every plan is prepaid, Custom included, so `MinutesRemaining` is always a number;
`NextExpiry` (YYYY-MM-DD) is set on any tier when some minutes have an expiry date. `RateUsdPerMinute` is the
rate actually paid for the call and can be a blended value such as `0.04333`.

### Configuration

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

`new LittleVoiceClient("lv_live_...")` sets just the key. `LittleVoiceClient` is thread-safe; create one and
reuse it. Disposing it disposes the `HttpClient` only if the SDK created it.

### Errors and retries

Everything the SDK throws (apart from argument errors) derives from `LittleVoiceException`:

```
LittleVoiceException                 also: an audio URL couldn't be downloaded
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
`min(0.5 × 2^attempt, 8)` seconds with ±25% jitter unless the server sent `Retry-After`. Other 4xx and 500
are not retried. `CheckoutAsync` is the exception: it is never retried, for any error, so a failure can't
open a second checkout. Failed calls are never billed, so retries are safe. Audio is buffered once and re-sent on
each attempt.

```csharp
try
{
    var result = await lv.ScoreAsync("ship.wav", "ship");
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

### Named values

Fields with a fixed set of values are plain strings, so a value a newer server adds never breaks parsing.
Compare them with these constants (and treat anything else as unknown):

| Class | Values of |
|---|---|
| `ScoreModes` | the old `mode` option, and `ScoreResult.Mode` (`gop` with scores, `match` without) |
| `ReadWordResults` | `ReadWord.Result`: `Correct`, `Substitution`, `Omission`, `SelfCorrection`, `NotReached`, `PossibleMisread` |
| `InsertionTypes` | `Insertion.Type`: `Insertion`, `Repetition` |
| `ReadFlags` | `ReadResult.Flags`, e.g. `NoisyAudio`, `PossibleMisread`, `NoTiming` |
| `SelfCorrectionTypes` | `SelfCorrection.Type`: `Repeat`, `Restart` |
| `ExplainFlags` | `ExplainResult.Flags`: `NoisyAudio`, `ForcedChunkCut`, `NoWordsRecognised`, `ConfidenceUnavailable` |
| `PhoneErrorTypes` | `PhoneError.Type`: `Substitution`, `Deletion`, `Insertion` |
| `AlignmentOpTypes` | `AlignmentOp.Type`: `Match` plus the three above |
| `HealthStatuses`, `WordServiceStatuses` | `HealthResult.Status` and `HealthResult.WordService` |
| `WarmupStatuses` | `WarmupResult.Status`: `Warming`, `Warm`, `Skipped` |
| `PurchaseStatuses` | `Purchase.Status`: `Open`, `PaymentPending`, `Paid`, `Failed`, `Expired` |
| `ErrorCodes` | `ApiException.Code`, e.g. `NoSpeech`, `AudioTooLong`, `WordServiceUnavailable`; for buying: `BillingUnavailable`, `PricingUnavailable`, `UnknownPack`, `UnknownOffer`, `InvalidRequest` |

```csharp
foreach (var word in reading.Words.Where(w => w.Result != ReadWordResults.Correct))
    Console.WriteLine($"{word.Word}: {word.Result}");
if (reading.Flags.Contains(ReadFlags.NoisyAudio))
    Console.WriteLine("The recording was noisy: check the result by ear.");
```

### Local server

A Little Voice server running locally needs no key:

```csharp
using var lv = new LittleVoiceClient(new LittleVoiceClientOptions { BaseUrl = "http://127.0.0.1:8080" });
```

or set `LITTLEVOICE_BASE_URL=http://127.0.0.1:8080` and leave `LITTLEVOICE_API_KEY` unset.

### Example

[`examples/Quickstart`](examples/Quickstart/Program.cs) scores the bundled sample, or your own clip:

```sh
export LITTLEVOICE_API_KEY=lv_live_...
dotnet run --project examples/Quickstart
dotnet run --project examples/Quickstart -- ship.wav "ship"
```

### Development

```sh
dotnet build
dotnet test
dotnet pack src/LittleVoice -c Release -o out
```

The unit tests never touch the internet: most use a fake `HttpMessageHandler`, and the URL tests use a
local HTTP server on 127.0.0.1. Live smoke tests run only when `LITTLEVOICE_LIVE_BASE_URL` is set (with
`LITTLEVOICE_LIVE_API_KEY` for the hosted API); they use the bundled samples, and
`LITTLEVOICE_LIVE_CLIP` / `LITTLEVOICE_LIVE_TEXT` override the word clip. The read, explain and transcribe
live tests also need `LITTLEVOICE_LIVE_READ=1`. The live checkout test, which expects the server to refuse
with `billing_unavailable` while buying isn't open, also needs `LITTLEVOICE_LIVE_CHECKOUT=1`. The sample recordings live in
[`src/LittleVoice/Samples`](src/LittleVoice/Samples/README.md).

## License

MIT. See [LICENSE](LICENSE).
