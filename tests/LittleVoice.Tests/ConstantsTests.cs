using Xunit;

namespace LittleVoice.Tests;

public class ConstantsTests
{
    // The constants must equal the strings the server sends: pin every one.
    [Fact]
    public void ValuesMatchTheWire()
    {
        Assert.Equal(new[] { "match", "gop" }, new[] { ScoreModes.Match, ScoreModes.Gop });
        Assert.Equal(
            new[] { "correct", "substitution", "omission", "self_correction", "not_reached", "possible_misread" },
            new[]
            {
                ReadWordResults.Correct, ReadWordResults.Substitution, ReadWordResults.Omission,
                ReadWordResults.SelfCorrection, ReadWordResults.NotReached, ReadWordResults.PossibleMisread,
            });
        Assert.Equal(new[] { "insertion", "repetition" }, new[] { InsertionTypes.Insertion, InsertionTypes.Repetition });
        Assert.Equal(
            new[] { "noisy_audio", "forced_chunk_cut", "no_words_recognised", "self_correction_heuristic", "possible_misread", "no_timing" },
            new[]
            {
                ReadFlags.NoisyAudio, ReadFlags.ForcedChunkCut, ReadFlags.NoWordsRecognised,
                ReadFlags.SelfCorrectionHeuristic, ReadFlags.PossibleMisread, ReadFlags.NoTiming,
            });
        Assert.Equal(new[] { "repeat", "restart" }, new[] { SelfCorrectionTypes.Repeat, SelfCorrectionTypes.Restart });
        Assert.Equal(
            new[] { "noisy_audio", "forced_chunk_cut", "no_words_recognised", "confidence_unavailable" },
            new[]
            {
                ExplainFlags.NoisyAudio, ExplainFlags.ForcedChunkCut, ExplainFlags.NoWordsRecognised,
                ExplainFlags.ConfidenceUnavailable,
            });
        Assert.Equal(
            new[] { "substitution", "deletion", "insertion" },
            new[] { PhoneErrorTypes.Substitution, PhoneErrorTypes.Deletion, PhoneErrorTypes.Insertion });
        Assert.Equal(
            new[] { "match", "substitution", "deletion", "insertion" },
            new[] { AlignmentOpTypes.Match, AlignmentOpTypes.Substitution, AlignmentOpTypes.Deletion, AlignmentOpTypes.Insertion });
        Assert.Equal(new[] { "ok", "loading", "error" }, new[] { HealthStatuses.Ok, HealthStatuses.Loading, HealthStatuses.Error });
        Assert.Equal(
            new[] { "warming", "warm", "skipped" },
            new[] { WarmupStatuses.Warming, WarmupStatuses.Warm, WarmupStatuses.Skipped });
        Assert.Equal(
            new[] { "open", "payment_pending", "paid", "failed", "expired" },
            new[]
            {
                PurchaseStatuses.Open, PurchaseStatuses.PaymentPending, PurchaseStatuses.Paid,
                PurchaseStatuses.Failed, PurchaseStatuses.Expired,
            });
        Assert.Equal(
            new[] { "up", "down", "configured" },
            new[] { WordServiceStatuses.Up, WordServiceStatuses.Down, WordServiceStatuses.Configured });
        Assert.Equal(
            new[]
            {
                "invalid_api_key", "insufficient_minutes", "account_suspended", "rate_limited", "too_many_concurrent",
                "daily_passage_limit", "audio_too_long", "audio_too_short", "unsupported_format", "no_speech", "bad_ipa",
                "bad_request", "word_service_unavailable", "service_unavailable", "model_not_loaded", "invalid_request",
                "unknown_pack", "unknown_offer", "billing_unavailable", "pricing_unavailable", "not_found", "http_error",
            },
            new[]
            {
                ErrorCodes.InvalidApiKey, ErrorCodes.InsufficientMinutes, ErrorCodes.AccountSuspended, ErrorCodes.RateLimited,
                ErrorCodes.TooManyConcurrent, ErrorCodes.DailyPassageLimit, ErrorCodes.AudioTooLong, ErrorCodes.AudioTooShort,
                ErrorCodes.UnsupportedFormat, ErrorCodes.NoSpeech, ErrorCodes.BadIpa, ErrorCodes.BadRequest,
                ErrorCodes.WordServiceUnavailable, ErrorCodes.ServiceUnavailable, ErrorCodes.ModelNotLoaded,
                ErrorCodes.InvalidRequest, ErrorCodes.UnknownPack, ErrorCodes.UnknownOffer, ErrorCodes.BillingUnavailable,
                ErrorCodes.PricingUnavailable, ErrorCodes.NotFound, ErrorCodes.HttpError,
            });
    }

    [Fact]
    public async Task ModeConstantIsSentAsIs()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Bodies.Score);
        await t.Client.ScoreAsync(Bodies.Audio, text: "ship", mode: ScoreModes.Gop);
        Assert.Equal("gop", t.Handler.Requests[0].Fields["mode"]);
    }

    [Fact]
    public async Task ParsedReadValuesCompareWithTheConstants()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, """
        {"passage_words": 3, "attempted_words": 3, "correct_words": 1, "possible_misread_words": 0,
         "words": [
           {"index": 0, "word": "The", "result": "correct"},
           {"index": 1, "word": "dog", "result": "omission"},
           {"index": 2, "word": "ran", "result": "a_result_from_the_future"}
         ],
         "insertions": [{"after_index": 0, "said": "the", "type": "repetition"}],
         "flags": ["noisy_audio", "no_timing"], "notes": [], "transcript": "the the ran", "chunks": [],
         "audio_quality": {"snr_db": 9.5, "speech_seconds": 2.9, "noisy": true}}
        """);

        var r = await t.Client.ReadAsync(Bodies.Audio, "The dog ran");

        Assert.Equal(ReadWordResults.Correct, r.Words[0].Result);
        Assert.Equal(ReadWordResults.Omission, r.Words[1].Result);
        Assert.Equal(InsertionTypes.Repetition, r.Insertions[0].Type);
        Assert.Contains(ReadFlags.NoisyAudio, r.Flags);
        Assert.Contains(ReadFlags.NoTiming, r.Flags);
        // A value a newer server adds still parses; it just matches no constant.
        Assert.DoesNotContain(r.Words[2].Result, new[]
        {
            ReadWordResults.Correct, ReadWordResults.Substitution, ReadWordResults.Omission,
            ReadWordResults.SelfCorrection, ReadWordResults.NotReached, ReadWordResults.PossibleMisread,
        });
    }

    [Fact]
    public async Task ErrorCodeCanBeMatchedWithAConstant()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(422, Bodies.Error("no_speech", "No speech was found in the audio."));
        var e = await Assert.ThrowsAsync<ApiException>(() => t.Client.ScoreAsync(Bodies.Audio, text: "ship"));
        Assert.Equal(ErrorCodes.NoSpeech, e.Code);
    }
}
