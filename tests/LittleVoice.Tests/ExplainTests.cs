using Xunit;

namespace LittleVoice.Tests;

public class ExplainTests
{
    // A realistic /v1/explain body: null times and confidences, optional word flags present on some
    // words and absent on others, an inferred filler, both self-correction types, a key term not said,
    // a usage block, and fields this SDK doesn't model.
    public const string Body = """
    {
      "models": {"word": {"id": "lv-word", "revision": "w1", "device": "gpu"},
                 "phonetic": {"id": "lv-phonetic", "revision": "p2", "quantized": "int8"}},
      "littlevoice_version": "0.9.3",
      "transcript": "um I I added the ten no the tens because twenty three",
      "words": [
        {"word": "um", "start": 0.2, "end": 0.45, "confidence": 0.91, "filler": true},
        {"word": "I", "start": 0.6, "end": 0.7, "confidence": 0.88},
        {"word": "I", "start": 0.75, "end": 0.84, "confidence": 0.86},
        {"word": "added", "start": 1.9, "end": 2.3, "confidence": 0.97, "filler_before": true},
        {"word": "the", "start": 2.31, "end": 2.4, "confidence": 0.95},
        {"word": "ten", "start": 2.41, "end": 2.7, "confidence": 0.42},
        {"word": "no", "start": 2.8, "end": 2.95, "confidence": 0.9},
        {"word": "the", "start": 3.0, "end": 3.1, "confidence": 0.93},
        {"word": "tens", "start": 3.1, "end": 3.5, "confidence": 0.89},
        {"word": "because", "start": null, "end": null, "confidence": null},
        {"word": "twenty", "start": 4.2, "end": 4.5, "confidence": 0.99, "timing_estimated": true},
        {"word": "three", "start": 4.5, "end": 4.8, "confidence": 0.98, "timing_estimated": true}
      ],
      "timing": {
        "duration_s": 5.12, "speech_s": 3.4, "words_per_minute": 194.1, "pause_threshold_ms": 700,
        "pauses": [
          {"start": 0.84, "end": 1.9, "duration_s": 1.06, "after_word": 2, "before_word": 3},
          {"start": 0.0, "end": 0.2, "duration_s": 0.2, "after_word": null, "before_word": 0}
        ],
        "longest_pause_s": 1.06
      },
      "fillers": {"count": 2, "words": ["um"], "inferred": [{"before_word": 3, "at": 1.9}, {"before_word": 9, "at": null}], "approximate": true},
      "self_corrections": [
        {"start": 0.6, "end": 0.84, "type": "repeat", "said": "I I", "words": [1, 2]},
        {"start": null, "end": 3.5, "type": "restart", "said": "the ten no the tens", "words": [4, 8]}
      ],
      "key_terms": [
        {"term": "tens", "said": true, "count": 1, "times": [3.1]},
        {"term": "regroup", "said": false, "count": 0, "times": []},
        {"term": "because", "said": true, "count": 1, "times": [null]}
      ],
      "low_confidence_words": [{"index": 5, "word": "ten", "start": 2.41, "confidence": 0.42}],
      "flags": ["confidence_unavailable", "a_flag_from_the_future"],
      "notes": ["Features, not scores: these describe how the child spoke and which terms they used."],
      "chunks": [{"index": 0, "start": 0.0, "end": 5.12, "forced_cut": false, "text": "um I I added the ten no the tens because twenty three"}],
      "audio_quality": {"snr_db": null, "speech_seconds": 4.1, "noisy": false},
      "duration_s": 5.12,
      "phonetic_s": 0.31,
      "phonetic_on": "cpu",
      "word_service_s": 1.4,
      "gpu_seconds": 1.2,
      "processing_s": 1.9,
      "prompt": "How did you solve 23 + 18?",
      "usage": {"tier": "payg", "price_plan": "payg-2026", "rate_usd_per_minute": 0.045, "this_call_seconds": 6,
                "this_call_cost_usd": 0.0045, "requests_per_minute_limit": 60, "requests_remaining_this_minute": 58,
                "minutes_used": 3.0, "minutes_used_period": "month", "minutes_remaining": 97.0},
      "some_future_field": {"nested": true}
    }
    """;

    [Fact]
    public async Task WebsiteExampleSendsPromptAndOneFieldPerKeyTerm()
    {
        var dir = Directory.CreateTempSubdirectory("lvtest");
        try
        {
            var path = Path.Combine(dir.FullName, "explanation.webm");
            await File.WriteAllBytesAsync(path, Bodies.Audio);
            using var t = new TestClient();
            t.Handler.RespondJson(200, Body);
            var lv = t.Client;

            // As on the website (oral-reasoning.html).
            var explanation = await lv.ExplainAsync(path,
                prompt: "How did you solve 23 + 18?",
                keyTerms: new[] { "tens", "regroup", "because" });

            var req = Assert.Single(t.Handler.Requests);
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Equal("http://lv.test/v1/explain", req.Uri.ToString());
            Assert.Equal("multipart/form-data", req.ContentType);
            Assert.Equal("Bearer lv_test_key", req.Headers.Authorization?.ToString());
            Assert.Equal("explanation.webm", req.Files["audio"].FileName);
            Assert.Equal(Bodies.Audio, req.Files["audio"].Bytes);
            Assert.Equal(new KeyValuePair<string, string>[]
            {
                new("prompt", "How did you solve 23 + 18?"),
                new("key_terms", "tens"),
                new("key_terms", "regroup"),
                new("key_terms", "because"),
            }, req.FieldList);
            Assert.Equal(3, explanation.KeyTerms.Count);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task SendsEveryFieldGiven()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Body);

        await t.Client.ExplainAsync(new MemoryStream(Bodies.Audio), prompt: "Why?",
            keyTerms: new List<string> { "add", "place value" }, pauseThresholdMs: 1200, countLikeAsFiller: true,
            fileName: "/home/me/students/jane/why.m4a");

        var req = Assert.Single(t.Handler.Requests);
        Assert.Equal(new KeyValuePair<string, string>[]
        {
            new("prompt", "Why?"),
            new("key_terms", "add"),
            new("key_terms", "place value"),
            new("pause_threshold_ms", "1200"),
            new("count_like_as_filler", "true"),
        }, req.FieldList);
        Assert.Equal("why.m4a", req.Files["audio"].FileName);
    }

    [Fact]
    public async Task SendsOnlyTheAudioWhenNothingElseIsSet()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Body).RespondJson(200, Body);

        await t.Client.ExplainAsync(Bodies.Audio);
        await t.Client.ExplainAsync(Bodies.Audio, keyTerms: Array.Empty<string>());

        Assert.All(t.Handler.Requests, r =>
        {
            Assert.Empty(r.FieldList);
            Assert.Equal("audio", r.Files["audio"].FileName);
            Assert.Equal(Bodies.Audio, r.Files["audio"].Bytes);
            Assert.Equal("/v1/explain", r.Uri.AbsolutePath);
        });
    }

    [Theory]
    [InlineData(false, "false")]
    [InlineData(true, "true")]
    public async Task CountLikeAsFillerIsSentAsTrueOrFalse(bool value, string wire)
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Body);

        await t.Client.ExplainAsync(Bodies.Audio, countLikeAsFiller: value, pauseThresholdMs: 200);

        Assert.Equal(new Dictionary<string, string>
        {
            ["pause_threshold_ms"] = "200",
            ["count_like_as_filler"] = wire,
        }, t.Handler.Requests[0].Fields);
    }

    [Fact]
    public async Task KeyTermsAreSentAsGivenAndEnumeratedOnce()
    {
        using var t = new TestClient(o => o.MaxRetries = 1);
        t.Handler.RespondJson(503, Bodies.Error("model_not_loaded", "Loading.")).RespondJson(200, Body);
        var enumerations = 0;
        IEnumerable<string> Terms()
        {
            enumerations++;
            yield return "Twenty Three";
            yield return "tens, ones";
        }

        await t.Client.ExplainAsync(Bodies.Audio, keyTerms: Terms());

        Assert.Equal(1, enumerations);
        Assert.Equal(2, t.Handler.Requests.Count);
        Assert.All(t.Handler.Requests, r => Assert.Equal(new KeyValuePair<string, string>[]
        {
            new("key_terms", "Twenty Three"),
            new("key_terms", "tens, ones"),
        }, r.FieldList));
    }

    [Fact]
    public async Task ValidatesBeforeSending()
    {
        using var t = new TestClient();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => t.Client.ExplainAsync(Bodies.Audio, pauseThresholdMs: 199));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => t.Client.ExplainAsync(Bodies.Audio, pauseThresholdMs: 5001));
        await Assert.ThrowsAsync<ArgumentException>(() => t.Client.ExplainAsync(Bodies.Audio, keyTerms: new[] { "tens", null! }));
        await Assert.ThrowsAsync<ArgumentException>(() => t.Client.ExplainAsync("  "));
        Assert.Empty(t.Handler.Requests);
    }

    [Fact]
    public async Task ParsesAFullResult()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Body);

        var r = await t.Client.ExplainAsync(Bodies.Audio, prompt: "How did you solve 23 + 18?");

        Assert.Equal("lv-word", r.Models.Word!.Id);
        Assert.Equal("p2", r.Models.Phonetic!.Revision);
        Assert.Equal("0.9.3", r.LittlevoiceVersion);
        Assert.StartsWith("um I I added", r.Transcript);

        Assert.Equal(12, r.Words.Count);
        var um = r.Words[0];
        Assert.True(um.Filler);
        Assert.False(um.FillerBefore);
        Assert.False(um.TimingEstimated);
        Assert.Equal(0.91, um.Confidence);
        Assert.False(r.Words[1].Filler); // absent flags are false
        Assert.True(r.Words[3].FillerBefore);
        var because = r.Words[9];
        Assert.Null(because.Start);
        Assert.Null(because.End);
        Assert.Null(because.Confidence);
        Assert.True(r.Words[10].TimingEstimated);

        Assert.Equal(5.12, r.Timing.DurationS);
        Assert.Equal(3.4, r.Timing.SpeechS);
        Assert.Equal(194.1, r.Timing.WordsPerMinute);
        Assert.Equal(700, r.Timing.PauseThresholdMs);
        Assert.Equal(1.06, r.Timing.LongestPauseS);
        Assert.Equal(2, r.Timing.Pauses[0].AfterWord);
        Assert.Equal(3, r.Timing.Pauses[0].BeforeWord);
        Assert.Equal(1.06, r.Timing.Pauses[0].DurationS);
        Assert.Null(r.Timing.Pauses[1].AfterWord);

        Assert.Equal(2, r.Fillers.Count);
        Assert.Equal(new[] { "um" }, r.Fillers.Words);
        Assert.Equal(3, r.Fillers.Inferred[0].BeforeWord);
        Assert.Equal(1.9, r.Fillers.Inferred[0].At);
        Assert.Null(r.Fillers.Inferred[1].At);
        Assert.True(r.Fillers.Approximate);

        Assert.Equal(SelfCorrectionTypes.Repeat, r.SelfCorrections[0].Type);
        Assert.Equal("I I", r.SelfCorrections[0].Said);
        Assert.Equal(new[] { 1, 2 }, r.SelfCorrections[0].Words);
        Assert.Equal(SelfCorrectionTypes.Restart, r.SelfCorrections[1].Type);
        Assert.Null(r.SelfCorrections[1].Start);
        Assert.Equal(3.5, r.SelfCorrections[1].End);

        Assert.Equal(new[] { "tens", "regroup", "because" }, r.KeyTerms.Select(k => k.Term));
        Assert.True(r.KeyTerms[0].Said);
        Assert.Equal(1, r.KeyTerms[0].Count);
        Assert.Equal(new double?[] { 3.1 }, r.KeyTerms[0].Times);
        Assert.False(r.KeyTerms[1].Said);
        Assert.Empty(r.KeyTerms[1].Times);
        Assert.Equal(new double?[] { null }, r.KeyTerms[2].Times);

        var low = Assert.Single(r.LowConfidenceWords);
        Assert.Equal(5, low.Index);
        Assert.Equal("ten", low.Word);
        Assert.Equal(0.42, low.Confidence);

        Assert.Contains(ExplainFlags.ConfidenceUnavailable, r.Flags);
        Assert.Contains("a_flag_from_the_future", r.Flags);
        Assert.Single(r.Notes);
        Assert.False(Assert.Single(r.Chunks).ForcedCut);
        Assert.Null(r.AudioQuality.SnrDb);
        Assert.Equal(4.1, r.AudioQuality.SpeechSeconds);
        Assert.Equal(5.12, r.DurationS);
        Assert.Equal(0.31, r.PhoneticS);
        Assert.Equal("cpu", r.PhoneticOn);
        Assert.Equal(1.4, r.WordServiceS);
        Assert.Equal(1.2, r.GpuSeconds);
        Assert.Equal(1.9, r.ProcessingS);
        Assert.Equal("How did you solve 23 + 18?", r.Prompt);
        Assert.Equal(97.0, r.Usage!.MinutesRemaining);
        Assert.Equal(6, r.Usage.ThisCallSeconds);
        Assert.True(r.Raw.GetProperty("some_future_field").GetProperty("nested").GetBoolean());
        Assert.Equal("int8", r.Raw.GetProperty("models").GetProperty("phonetic").GetProperty("quantized").GetString());
    }

    [Fact]
    public async Task ParsesAnEmptyResultWithNullsAndAbsentFields()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, """
        {"transcript": "", "words": [],
         "timing": {"duration_s": 1.0, "speech_s": null, "words_per_minute": null, "pause_threshold_ms": 700, "pauses": [], "longest_pause_s": 0.0},
         "fillers": {"count": 0, "words": [], "inferred": [], "approximate": true},
         "self_corrections": [], "key_terms": [], "low_confidence_words": [],
         "flags": ["no_words_recognised"], "notes": [], "chunks": [],
         "audio_quality": {"snr_db": 4.0, "speech_seconds": 0.0, "noisy": true},
         "duration_s": 1.0, "gpu_seconds": null, "prompt": null}
        """);

        var r = await t.Client.ExplainAsync(Bodies.Audio);

        Assert.Empty(r.Words);
        Assert.Null(r.Timing.SpeechS);
        Assert.Null(r.Timing.WordsPerMinute);
        Assert.Empty(r.Timing.Pauses);
        Assert.Equal(0, r.Fillers.Count);
        Assert.Equal(new[] { ExplainFlags.NoWordsRecognised }, r.Flags);
        Assert.Null(r.GpuSeconds);
        Assert.Null(r.Prompt);
        Assert.Null(r.Usage);
        Assert.Null(r.Models.Word);
        Assert.Equal("", r.PhoneticOn);
        Assert.True(r.AudioQuality.Noisy);
    }

    [Fact]
    public async Task MapsErrorsLikeRead()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(422, Bodies.Error("bad_request", "key term too long: 'a b c d e f g' (at most 6 words)"))
            .RespondJson(429, Bodies.Error("daily_passage_limit", "Daily passage limit reached."), retryAfter: "5");

        var bad = await Assert.ThrowsAsync<ApiException>(() => t.Client.ExplainAsync(Bodies.Audio, keyTerms: new[] { "a b c d e f g" }));
        var limit = await Assert.ThrowsAsync<RateLimitException>(() => t.Client.ExplainAsync(Bodies.Audio));

        Assert.Equal(422, bad.StatusCode);
        Assert.Equal(ErrorCodes.BadRequest, bad.Code);
        Assert.StartsWith("key term too long", bad.Message);
        Assert.Equal(ErrorCodes.DailyPassageLimit, limit.Code);
        Assert.Equal(2, t.Handler.Requests.Count); // neither retried
        Assert.Empty(t.Delays);
    }
}
