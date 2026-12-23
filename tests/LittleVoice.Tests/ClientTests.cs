using Xunit;

namespace LittleVoice.Tests;

public class RequestTests
{
    [Fact]
    public async Task SendsAuthUserAgentAndAcceptHeaders()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Bodies.Score);

        await t.Client.ScoreAsync(Bodies.Audio, text: "ship");

        var req = Assert.Single(t.Handler.Requests);
        Assert.Equal("Bearer", req.Headers.Authorization!.Scheme);
        Assert.Equal("lv_test_key", req.Headers.Authorization.Parameter);
        Assert.Equal("littlevoice-dotnet/0.1.0", string.Join(" ", req.Headers.GetValues("User-Agent")));
        Assert.Contains(req.Headers.Accept, a => a.MediaType == "application/json");
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("http://lv.test/v1/score", req.Uri.ToString());
        Assert.Equal("multipart/form-data", req.ContentType);
    }

    [Fact]
    public async Task NoAuthorizationHeaderWithoutKey()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LITTLEVOICE_API_KEY")))
        {
            return; // the environment supplies a key; nothing to check
        }
        using var t = new TestClient(o => o.ApiKey = null);
        t.Handler.RespondJson(200, """{"status":"ok","littlevoice_version":"1","word_service":"up"}""");

        await t.Client.HealthAsync();

        Assert.Null(Assert.Single(t.Handler.Requests).Headers.Authorization);
    }

    [Fact]
    public async Task ApiKeyIsTrimmedAndExposed()
    {
        using var t = new TestClient(o => o.ApiKey = "  lv_test_x \n");
        t.Handler.RespondJson(200, """{"status":"ok","littlevoice_version":"1","word_service":"up"}""");

        await t.Client.HealthAsync();

        Assert.Equal("lv_test_x", t.Client.ApiKey);
        Assert.Equal("Bearer lv_test_x", Assert.Single(t.Handler.Requests).Headers.Authorization?.ToString());
    }

    [Fact]
    public async Task BlankApiKeyMeansNoKey()
    {
        using var t = new TestClient(o => o.ApiKey = "   ");
        t.Handler.RespondJson(200, """{"status":"ok","littlevoice_version":"1","word_service":"up"}""");

        await t.Client.HealthAsync();

        Assert.Null(t.Client.ApiKey);
        Assert.Null(Assert.Single(t.Handler.Requests).Headers.Authorization);
    }

    [Fact]
    public void BaseUrlTrailingSlashIsStripped()
    {
        using var t = new TestClient(o => o.BaseUrl = "http://127.0.0.1:8080///");
        Assert.Equal("http://127.0.0.1:8080", t.Client.BaseUrl);
    }

    [Fact]
    public void DefaultBaseUrl()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LITTLEVOICE_BASE_URL")))
        {
            return;
        }
        using var client = new LittleVoiceClient("k");
        Assert.Equal("https://api.littlevoicelabs.com", client.BaseUrl);
    }

    [Fact]
    public async Task ScoreSendsOnlyTheFieldsGiven()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Bodies.Score).RespondJson(200, Bodies.Score);

        await t.Client.ScoreAsync(Bodies.Audio, text: "ship");
        await t.Client.ScoreAsync(Bodies.Audio, expectedIpa: "ʃ ɪ p", tolerance: 1, mode: "gop", gopThreshold: 50, fileName: "ship.wav");

        var first = t.Handler.Requests[0];
        Assert.Equal(new Dictionary<string, string> { ["text"] = "ship" }, first.Fields);
        var audio = first.Files["audio"];
        Assert.Equal("audio", audio.FileName);
        Assert.Equal("application/octet-stream", audio.ContentType);
        Assert.Equal(Bodies.Audio, audio.Bytes);

        var second = t.Handler.Requests[1];
        Assert.Equal(new Dictionary<string, string>
        {
            ["expected_ipa"] = "ʃ ɪ p",
            ["tolerance"] = "1",
            ["mode"] = "gop",
            ["gop_threshold"] = "50",
        }, second.Fields);
        Assert.Equal("ship.wav", second.Files["audio"].FileName);
    }

    [Theory]
    [InlineData("/home/me/students/jane/clip.wav", "clip.wav")]
    [InlineData("C:\\Users\\me\\clip.wav", "clip.wav")]
    [InlineData("clip.wav", "clip.wav")]
    [InlineData("  ", "audio")]
    [InlineData("/tmp/dir/", "audio")]
    [InlineData(null, "audio")]
    public void UploadNameIsTheLastPartOfThePath(string? given, string sent)
    {
        Assert.Equal(sent, AudioSource.Name(given));
    }

    [Fact]
    public async Task FileNameNeverSendsDirectories()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Bodies.Score).RespondJson(200, Bodies.Score);

        await t.Client.ScoreAsync(Bodies.Audio, text: "ship", fileName: "/home/me/students/jane/clip.wav");
        await t.Client.ScoreAsync(new MemoryStream(Bodies.Audio), text: "ship", fileName: "C:\\rec\\take1.webm");

        Assert.Equal("clip.wav", t.Handler.Requests[0].Files["audio"].FileName);
        Assert.Equal("take1.webm", t.Handler.Requests[1].Files["audio"].FileName);
    }

    [Fact]
    public async Task FileStreamIsNamedAfterItsFileUnlessAFileNameIsGiven()
    {
        var dir = Directory.CreateTempSubdirectory("lvtest");
        try
        {
            var path = Path.Combine(dir.FullName, "reading.webm");
            await File.WriteAllBytesAsync(path, Bodies.Audio);
            using var t = new TestClient();
            t.Handler.RespondJson(200, Bodies.Score).RespondJson(200, Bodies.Score);

            await using (var stream = File.OpenRead(path))
            {
                await t.Client.ScoreAsync(stream, text: "ship");
            }
            await using (var stream = File.OpenRead(path))
            {
                await t.Client.ScoreAsync(stream, text: "ship", fileName: "renamed.webm");
            }

            Assert.Equal("reading.webm", t.Handler.Requests[0].Files["audio"].FileName);
            Assert.Equal(Bodies.Audio, t.Handler.Requests[0].Files["audio"].Bytes);
            Assert.Equal("renamed.webm", t.Handler.Requests[1].Files["audio"].FileName);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task PathOverloadUsesTheFileName()
    {
        var dir = Directory.CreateTempSubdirectory("lvtest");
        try
        {
            var path = Path.Combine(dir.FullName, "ship.wav");
            await File.WriteAllBytesAsync(path, Bodies.Audio);
            using var t = new TestClient();
            t.Handler.RespondJson(200, Bodies.Score);

            await t.Client.ScoreAsync(path, text: "ship");

            var file = t.Handler.Requests[0].Files["audio"];
            Assert.Equal("ship.wav", file.FileName);
            Assert.Equal(Bodies.Audio, file.Bytes);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task PathOverloadsTakeAFileName()
    {
        var dir = Directory.CreateTempSubdirectory("lvtest");
        try
        {
            var path = Path.Combine(dir.FullName, "ship.wav");
            await File.WriteAllBytesAsync(path, Bodies.Audio);
            using var t = new TestClient();
            for (var i = 0; i < 5; i++) t.Handler.RespondJson(200, Bodies.Score);

            await t.Client.PhonemesAsync(path, fileName: "p.wav");
            await t.Client.ScoreAsync(path, text: "ship", fileName: "/home/me/students/jane/s.wav");
            await t.Client.ReadAsync(path, "The dog.", fileName: "r.webm");
            await t.Client.TranscribeAsync(path, fileName: "t.ogg");
            await t.Client.TranscribeAsync(path, fileName: "  ");

            var names = t.Handler.Requests.Select(r => r.Files["audio"].FileName).ToArray();
            Assert.Equal(new[] { "p.wav", "s.wav", "r.webm", "t.ogg", "ship.wav" }, names);
            Assert.All(t.Handler.Requests, r => Assert.Equal(Bodies.Audio, r.Files["audio"].Bytes));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task ReadSendsPassageAndDecimalThreshold()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, """{"passage_words": 6, "words_correct_per_minute": 42.5}""")
            .RespondJson(200, """{"passage_words": 6}""");

        var reading = await t.Client.ReadAsync(new MemoryStream(Bodies.Audio), "The horse ran to the barn.", misreadThreshold: 0.5);
        await t.Client.ReadAsync(Bodies.Audio, "The horse ran to the barn.");

        Assert.Equal(42.5, reading.WordsCorrectPerMinute);
        Assert.Equal("/v1/read", t.Handler.Requests[0].Uri.AbsolutePath);
        Assert.Equal(new Dictionary<string, string>
        {
            ["passage"] = "The horse ran to the barn.",
            ["misread_threshold"] = "0.5",
        }, t.Handler.Requests[0].Fields);
        Assert.Equal(new Dictionary<string, string> { ["passage"] = "The horse ran to the barn." }, t.Handler.Requests[1].Fields);
    }

    [Fact]
    public async Task PhonemesAndTranscribeSendAudioOnly()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, """{"heard_ipa": "ʃ ɪ p", "symbols": [{"symbol": "ʃ", "start": 0.1, "end": 0.2}]}""")
            .RespondJson(200, """{"text": "the horse ran", "chunks": [{"index": 0, "start": 0, "end": 1.5, "forced_cut": false, "text": "the horse ran"}], "audio_quality": {"snr_db": null, "speech_seconds": 1.2, "noisy": false}}""");

        var phonemes = await t.Client.PhonemesAsync(Bodies.Audio);
        var transcript = await t.Client.TranscribeAsync(new MemoryStream(Bodies.Audio), "clip.webm");

        Assert.Equal("ʃ", phonemes.Symbols[0].Symbol);
        Assert.Equal("the horse ran", transcript.Text);
        Assert.False(transcript.Chunks[0].ForcedCut);
        Assert.Null(transcript.AudioQuality.SnrDb);
        Assert.Equal("/v1/phonemes", t.Handler.Requests[0].Uri.AbsolutePath);
        Assert.Equal("/v1/transcribe", t.Handler.Requests[1].Uri.AbsolutePath);
        Assert.Empty(t.Handler.Requests[0].Fields);
        Assert.Empty(t.Handler.Requests[1].Fields);
        Assert.Equal("clip.webm", t.Handler.Requests[1].Files["audio"].FileName);
    }

    [Fact]
    public async Task G2PEncodesText()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, """{"text": "ship & shore", "expected_ipa": "ʃ ɪ p", "words": [{"word": "ship", "ipa": ["ʃ ɪ p"], "source": "dict"}]}""");

        var result = await t.Client.G2PAsync("ship & shore");

        var req = Assert.Single(t.Handler.Requests);
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Equal("/v1/g2p", req.Uri.AbsolutePath);
        Assert.Equal("?text=ship%20%26%20shore", req.Uri.Query);
        Assert.Equal(new[] { "ʃ ɪ p" }, result.Words[0].Ipa);
    }
}

public class ValidationTests
{
    [Fact]
    public async Task ScoreNeedsTextOrExpectedIpa()
    {
        using var t = new TestClient();
        await Assert.ThrowsAsync<ArgumentException>(() => t.Client.ScoreAsync(Bodies.Audio));
        await Assert.ThrowsAsync<ArgumentException>(() => t.Client.ScoreAsync(Bodies.Audio, text: " "));
        // validated before the file is even read
        await Assert.ThrowsAsync<ArgumentException>(() => t.Client.ScoreAsync("/does/not/exist.wav"));
        Assert.Empty(t.Handler.Requests);
    }

    [Theory]
    [InlineData(-1, null)]
    [InlineData(null, 0.0)]
    [InlineData(null, 100.5)]
    [InlineData(null, double.NaN)]
    public async Task ScoreRejectsOutOfRangeNumbers(int? tolerance, double? gopThreshold)
    {
        using var t = new TestClient();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => t.Client.ScoreAsync(Bodies.Audio, text: "ship", tolerance: tolerance, gopThreshold: gopThreshold));
        Assert.Empty(t.Handler.Requests);
    }

    [Fact]
    public async Task ReadAndG2PValidateArguments()
    {
        using var t = new TestClient();
        await Assert.ThrowsAsync<ArgumentException>(() => t.Client.ReadAsync(Bodies.Audio, ""));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => t.Client.ReadAsync(Bodies.Audio, "a cat", misreadThreshold: 0));
        await Assert.ThrowsAsync<ArgumentException>(() => t.Client.G2PAsync(""));
        Assert.Empty(t.Handler.Requests);
    }

    [Fact]
    public void FormatsNumbersWithoutExponent()
    {
        Assert.Equal("50", LittleVoiceClient.FormatNumber(50));
        Assert.Equal("0.5", LittleVoiceClient.FormatNumber(0.5));
        Assert.Equal("0.00001", LittleVoiceClient.FormatNumber(1e-5));
        Assert.Equal("99.99", LittleVoiceClient.FormatNumber(99.99));
    }
}

public class ErrorTests
{
    [Fact]
    public async Task Maps401ToAuthenticationException()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(401, Bodies.Error("invalid_api_key", "This API key is not valid.", ", \"docs_url\": \"https://docs/errors#invalid_api_key\""));

        var e = await Assert.ThrowsAsync<AuthenticationException>(() => t.Client.ScoreAsync(Bodies.Audio, text: "ship"));

        Assert.Equal(401, e.StatusCode);
        Assert.Equal("invalid_api_key", e.Code);
        Assert.Equal("This API key is not valid.", e.Message);
        Assert.Equal("https://docs/errors#invalid_api_key", e.DocsUrl);
        Assert.Null(e.Usage);
        Assert.Contains("invalid_api_key", e.Body);
    }

    [Fact]
    public async Task Maps402ToInsufficientMinutesWithBuyUrlAndUsage()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(402, Bodies.Error("insufficient_minutes", "Buy more minutes to continue.",
            ", \"docs_url\": \"https://docs/402\", \"buy_url\": \"https://buy.test/minutes\"", Bodies.Usage("0.25")));

        var e = await Assert.ThrowsAsync<InsufficientMinutesException>(() => t.Client.ScoreAsync(Bodies.Audio, text: "ship"));

        Assert.Equal("insufficient_minutes", e.Code);
        Assert.Equal("https://buy.test/minutes", e.BuyUrl);
        Assert.Equal("https://docs/402", e.DocsUrl);
        Assert.NotNull(e.Usage);
        Assert.Equal(0.25, e.Usage!.MinutesRemaining);
        Assert.Single(t.Handler.Requests); // never retried
        Assert.Empty(t.Delays);
    }

    [Fact]
    public async Task Maps403ToPermissionDenied()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(403, Bodies.Error("account_suspended", "Suspended."));
        var e = await Assert.ThrowsAsync<PermissionDeniedException>(() => t.Client.G2PAsync("ship"));
        Assert.Equal("account_suspended", e.Code);
        Assert.Single(t.Handler.Requests);
    }

    [Fact]
    public async Task Maps429ToRateLimitWithRetryAfter()
    {
        using var t = new TestClient(o => o.MaxRetries = 0);
        t.Handler.RespondJson(429, Bodies.Error("rate_limited", "Try again in 7 seconds."), retryAfter: "7");

        var e = await Assert.ThrowsAsync<RateLimitException>(() => t.Client.ScoreAsync(Bodies.Audio, text: "ship"));

        Assert.Equal("rate_limited", e.Code);
        Assert.Equal(TimeSpan.FromSeconds(7), e.RetryAfter);
    }

    [Fact]
    public async Task OtherStatusesAreApiException()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(422, Bodies.Error("bad_request", "tolerance: bad"));
        var e = await Assert.ThrowsAsync<ApiException>(() => t.Client.ScoreAsync(Bodies.Audio, text: "ship"));
        Assert.IsType<ApiException>(e);
        Assert.Equal(422, e.StatusCode);
        Assert.Equal("bad_request", e.Code);
        Assert.IsAssignableFrom<LittleVoiceException>(e);
    }

    [Fact]
    public async Task NonJsonErrorBody()
    {
        using var t = new TestClient(o => o.MaxRetries = 0);
        var html = "<html><body>" + new string('x', 400) + "</body></html>";
        t.Handler.Respond(502, html);

        var e = await Assert.ThrowsAsync<ApiException>(() => t.Client.PhonemesAsync(Bodies.Audio));

        Assert.Equal(502, e.StatusCode);
        Assert.Equal("http_error", e.Code);
        Assert.StartsWith("HTTP 502: <html><body>xxx", e.Message);
        Assert.True(e.Message.Length <= "HTTP 502: ".Length + 200);
        Assert.Equal(html, e.Body);
    }

    [Fact]
    public async Task JsonWithoutErrorObjectIsHttpError()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(404, """{"detail": "nope"}""");
        var e = await Assert.ThrowsAsync<ApiException>(() => t.Client.G2PAsync("ship"));
        Assert.Equal("http_error", e.Code);
        Assert.StartsWith("HTTP 404", e.Message);
    }
}

public class RetryTests
{
    [Fact]
    public async Task Retries429RateLimitedHonouringRetryAfter()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(429, Bodies.Error("rate_limited", "Slow down."), retryAfter: "3")
            .RespondJson(200, Bodies.Score);

        var result = await t.Client.ScoreAsync(Bodies.Audio, text: "ship");

        Assert.Equal("gop", result.Mode);
        Assert.Equal(2, t.Handler.Requests.Count);
        Assert.Equal(new[] { TimeSpan.FromSeconds(3) }, t.Delays);
        // the same buffered audio goes up again
        Assert.Equal(Bodies.Audio, t.Handler.Requests[1].Files["audio"].Bytes);
        Assert.Equal("ship", t.Handler.Requests[1].Fields["text"]);
    }

    [Fact]
    public async Task RetriesTooManyConcurrentAndCapsRetryAfterAt60Seconds()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(429, Bodies.Error("too_many_concurrent", "Busy."), retryAfter: "3600")
            .RespondJson(200, Bodies.Score);

        await t.Client.ScoreAsync(new MemoryStream(Bodies.Audio), text: "ship");

        Assert.Equal(new[] { TimeSpan.FromSeconds(60) }, t.Delays);
        Assert.Equal(Bodies.Audio, t.Handler.Requests[1].Files["audio"].Bytes);
    }

    [Fact]
    public async Task Retries503WithBackoffThenSucceeds()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(503, Bodies.Error("model_not_loaded", "Loading."))
            .RespondJson(503, Bodies.Error("model_not_loaded", "Loading."))
            .RespondJson(200, Bodies.Score);

        await t.Client.ScoreAsync(Bodies.Audio, text: "ship");

        Assert.Equal(3, t.Handler.Requests.Count);
        Assert.Equal(new[] { TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1) }, t.Delays);
    }

    [Fact]
    public async Task GivesUpAfterMaxRetries()
    {
        using var t = new TestClient();
        for (var i = 0; i < 3; i++)
        {
            t.Handler.RespondJson(502, Bodies.Error("bad_gateway", "Upstream."));
        }

        var e = await Assert.ThrowsAsync<ApiException>(() => t.Client.G2PAsync("ship"));

        Assert.Equal(502, e.StatusCode);
        Assert.Equal(3, t.Handler.Requests.Count);
        Assert.Equal(2, t.Delays.Count);
    }

    [Theory]
    [InlineData(402, "insufficient_minutes")]
    [InlineData(429, "daily_passage_limit")]
    [InlineData(500, "internal_error")]
    [InlineData(400, "bad_audio")]
    public async Task DoesNotRetry(int status, string code)
    {
        using var t = new TestClient();
        t.Handler.RespondJson(status, Bodies.Error(code, "No."), retryAfter: "5");

        var e = await Assert.ThrowsAnyAsync<ApiException>(() => t.Client.ReadAsync(Bodies.Audio, "a cat sat"));

        Assert.Equal(code, e.Code);
        Assert.Single(t.Handler.Requests);
        Assert.Empty(t.Delays);
    }

    [Fact]
    public async Task RetriesConnectionErrors()
    {
        using var t = new TestClient(o => o.MaxRetries = 1);
        t.Handler.Throw(new HttpRequestException("refused")).Throw(new HttpRequestException("refused"));

        var e = await Assert.ThrowsAsync<ApiConnectionException>(() => t.Client.G2PAsync("ship"));

        Assert.IsNotType<ApiTimeoutException>(e);
        Assert.Equal(2, t.Handler.Requests.Count);
        Assert.Single(t.Delays);
    }

    [Fact]
    public async Task TimesOutEachAttemptAndRetries()
    {
        using var t = new TestClient(o =>
        {
            o.Timeout = TimeSpan.FromMilliseconds(50);
            o.MaxRetries = 1;
        });
        t.Handler.Hang().RespondJson(200, Bodies.Score);

        var result = await t.Client.ScoreAsync(Bodies.Audio, text: "ship");

        Assert.Equal(2, t.Handler.Requests.Count);
        Assert.Equal("gop", result.Mode);
    }

    [Fact]
    public async Task TimeoutIsApiTimeoutException()
    {
        using var t = new TestClient(o =>
        {
            o.Timeout = TimeSpan.FromMilliseconds(30);
            o.MaxRetries = 0;
        });
        t.Handler.Hang();
        var e = await Assert.ThrowsAsync<ApiTimeoutException>(() => t.Client.HealthAsync());
        Assert.IsAssignableFrom<ApiConnectionException>(e);
    }

    [Fact]
    public async Task CallerCancellationIsNotRetried()
    {
        using var t = new TestClient();
        t.Handler.Hang();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t.Client.G2PAsync("ship", cts.Token));
        Assert.Single(t.Handler.Requests);
    }

    [Theory]
    [InlineData(0, 0.0, 0.375)]
    [InlineData(0, 0.999999, 0.625)]
    [InlineData(1, 0.5, 1.0)]
    [InlineData(4, 0.5, 8.0)]
    [InlineData(10, 0.5, 8.0)]
    [InlineData(10, 0.999999, 10.0)]
    public void BackoffIsCappedAndJittered(int attempt, double random, double expectedSeconds)
    {
        var d = LittleVoiceClient.RetryDelay(attempt, null, random);
        Assert.InRange(d.TotalSeconds, expectedSeconds - 0.001, expectedSeconds + 0.001);
    }
}

public class ModelTests
{
    [Fact]
    public async Task ParsesScoreAndIgnoresUnknownFields()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Bodies.Score);

        var r = await t.Client.ScoreAsync(Bodies.Audio, text: "ship", mode: "gop");

        Assert.Equal(50.0, r.GopThreshold);
        Assert.Equal(71, r.MeanScore);
        Assert.Equal(3, r.Counts.ExpectedPhones);
        var w = Assert.Single(r.Words);
        Assert.True(w.Correct);
        Assert.False(w.MatchCorrect);
        Assert.Equal("s", w.SoundedLike!["ʃ"]);
        Assert.Equal(32, w.PhoneScores[0].Score);
        Assert.Equal("substitution", w.Errors[0].Type);
        Assert.Null(r.Alignment[1].Start);
        Assert.Null(r.Usage);
        Assert.True(r.Raw.GetProperty("some_future_field").GetProperty("nested").GetBoolean());
    }

    [Fact]
    public async Task MatchModeHasEmptyListsAndNullGopFields()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, """{"mode": "match", "words": [{"word": "ship", "expected": "ʃ ɪ p", "heard": "ʃ ɪ p", "correct": true, "errors": []}]}""");

        var r = await t.Client.ScoreAsync(Bodies.Audio, text: "ship");

        Assert.Null(r.MeanScore);
        Assert.Null(r.GopThreshold);
        Assert.Empty(r.Words[0].PhoneScores);
        Assert.Null(r.Words[0].Score);
        Assert.Empty(r.Alignment);
        Assert.Empty(r.Notes);
    }

    [Fact]
    public async Task UsageMinutesRemainingNumber()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, """{"expected_ipa": "x", "usage": """ + Bodies.Usage("87.5") + "}");

        var r = await t.Client.G2PAsync("ship");

        Assert.Equal(87.5, r.Usage!.MinutesRemaining);
        Assert.Equal("calendar_month", r.Usage.MinutesUsedPeriod);
        Assert.Equal("payg", r.Usage.Tier);
        Assert.Equal(0.045, r.Usage.RateUsdPerMinute);
        Assert.Equal(59, r.Usage.RequestsRemainingThisMinute);
        Assert.Equal("2027-06-01", r.Usage.NextExpiry);
    }

    [Fact]
    public async Task UsageCustomTierIsPrepaid()
    {
        using var t = new TestClient();
        var usage = """
        {"tier": "custom", "price_plan": "custom-acme", "rate_usd_per_minute": 0.04333, "this_call_seconds": 0,
         "this_call_cost_usd": 0, "requests_per_minute_limit": 600, "requests_remaining_this_minute": null,
         "minutes_used": 1000, "minutes_used_period": "calendar_month", "minutes_remaining": 412.5,
         "next_expiry": "2027-03-01"}
        """;
        t.Handler.RespondJson(200, """{"expected_ipa": "x", "usage": """ + usage + "}");

        var r = await t.Client.G2PAsync("ship");

        Assert.Equal(412.5, r.Usage!.MinutesRemaining);
        Assert.Equal(0.04333, r.Usage.RateUsdPerMinute);
        Assert.Equal("calendar_month", r.Usage.MinutesUsedPeriod);
        Assert.Equal("2027-03-01", r.Usage.NextExpiry);
        Assert.Null(r.Usage.RequestsRemainingThisMinute);
    }

    [Fact]
    public async Task UsageFreeTierWithoutExpiry()
    {
        using var t = new TestClient();
        var usage = """
        {"tier": "free", "price_plan": "free", "rate_usd_per_minute": 0, "this_call_seconds": 2,
         "this_call_cost_usd": 0, "requests_per_minute_limit": 10, "requests_remaining_this_minute": 9,
         "minutes_used": 6.75, "minutes_used_period": "lifetime", "minutes_remaining": 3.25}
        """;
        t.Handler.RespondJson(200, """{"expected_ipa": "x", "usage": """ + usage + "}");

        var r = await t.Client.G2PAsync("ship");

        Assert.Equal(3.25, r.Usage!.MinutesRemaining);
        Assert.Equal("lifetime", r.Usage.MinutesUsedPeriod);
        Assert.Null(r.Usage.NextExpiry);
    }

    [Fact]
    public async Task ParsesReadResult()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, """
        {"passage": "The cat sat down.", "passage_words": 4, "attempted_words": 4, "correct_words": 2, "possible_misread_words": 1,
         "accuracy": 0.5, "words_correct_per_minute": 40.1, "reading_seconds": 3.0,
         "words": [
           {"index": 0, "word": "The", "result": "correct", "score": 90, "start": 0.1, "end": 0.3},
           {"index": 1, "word": "cat", "result": "possible_misread", "word_model": "correct", "score": 20, "sounded_like": {"k": "t"}},
           {"index": 2, "word": "sat", "result": "substitution", "said": "sit", "expected_ipa": "s æ t", "said_ipa": "s ɪ t", "heard_ipa": "s ɪ t", "start": 1.0, "end": 1.3},
           {"index": 3, "word": "down", "result": "a_result_from_the_future", "start": null, "end": null}
         ],
         "insertions": [{"after_index": -1, "said": "um", "type": "insertion", "start": null, "end": null}],
         "flags": ["noisy_audio"], "notes": ["n"], "transcript": "the cat sit", "chunks": [],
         "audio_quality": {"snr_db": 9.5, "speech_seconds": 2.9, "noisy": true},
         "misread_threshold": 35, "duration_s": 3.2, "phonetic_s": 0.4, "phonetic_on": "cpu",
         "word_service_s": 1.1, "gpu_seconds": 0.9, "processing_s": 1.6}
        """);

        var r = await t.Client.ReadAsync(Bodies.Audio, "The cat sat down");

        Assert.Equal("The cat sat down.", r.Passage);
        Assert.Equal(40.1, r.WordsCorrectPerMinute);
        Assert.Equal("possible_misread", r.Words[1].Result);
        Assert.Equal("t", r.Words[1].SoundedLike!["k"]);
        Assert.Equal("sit", r.Words[2].Said);
        Assert.Equal("s æ t", r.Words[2].ExpectedIpa);
        Assert.Equal("s ɪ t", r.Words[2].SaidIpa);
        Assert.Null(r.Words[0].SaidIpa);
        Assert.Equal("a_result_from_the_future", r.Words[3].Result);
        Assert.Equal(-1, r.Insertions[0].AfterIndex);
        Assert.True(r.AudioQuality.Noisy);
        Assert.Equal(35, r.MisreadThreshold);
        Assert.Equal(0.9, r.GpuSeconds);
    }

    [Fact]
    public async Task HealthReturnsBodyOn503()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(503, """{"status": "loading", "detail": null, "word_service": "down", "littlevoice_version": "0.9.0"}""");

        var h = await t.Client.HealthAsync();

        Assert.Equal("loading", h.Status);
        Assert.Equal("down", h.WordService);
        Assert.Null(h.Threads);
        Assert.Single(t.Handler.Requests); // not retried
        Assert.Equal("loading", h.Raw.GetProperty("status").GetString());
    }

    [Fact]
    public async Task HealthOk()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, """{"status": "ok", "threads": 4, "littlevoice_version": "0.9.0", "word_service": "configured"}""");

        var h = await t.Client.HealthAsync();

        Assert.Equal("ok", h.Status);
        Assert.Equal(4, h.Threads);
        Assert.Equal("0.9.0", h.LittlevoiceVersion);
    }

    [Fact]
    public async Task WarmupPostsWithSourceSdk()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(202, """{"status": "warming"}""");

        var w = await t.Client.WarmupAsync();

        var req = Assert.Single(t.Handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("/v1/warmup", req.Uri.AbsolutePath);
        Assert.Equal("?source=sdk", req.Uri.Query);
        Assert.Equal("http://lv.test/v1/warmup?source=sdk", req.Uri.ToString());
        Assert.Null(req.ContentType); // no body
        Assert.Equal(WarmupStatuses.Warming, w.Status);
        Assert.Equal("warming", w.Raw.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("warm")]
    [InlineData("skipped")]
    public async Task WarmupParsesStatus(string status)
    {
        using var t = new TestClient(o => o.ApiKey = "   ");
        t.Handler.RespondJson(202, $$"""{"status": "{{status}}"}""");

        var w = await t.Client.WarmupAsync();

        Assert.Equal(status, w.Status);
        Assert.Null(Assert.Single(t.Handler.Requests).Headers.Authorization); // works without a key
    }

    [Fact]
    public async Task Warmup429IsRateLimitAndNotRetried()
    {
        using var t = new TestClient();
        for (var i = 0; i < 3; i++)
        {
            t.Handler.RespondJson(429, """{"error": {"code": "rate_limited", "message": "Too many warm-ups from this address. Try again later."}}""", retryAfter: "3600");
        }

        var e = await Assert.ThrowsAsync<RateLimitException>(() => t.Client.WarmupAsync());

        Assert.Equal(429, e.StatusCode);
        Assert.Equal(ErrorCodes.RateLimited, e.Code);
        Assert.Equal(TimeSpan.FromSeconds(3600), e.RetryAfter);
        Assert.Single(t.Handler.Requests);
        Assert.Empty(t.Delays);
    }

    [Fact]
    public async Task WarmupStillRetries503()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(503, Bodies.Error("model_not_loaded", "Loading."))
            .RespondJson(202, """{"status": "warm"}""");

        var w = await t.Client.WarmupAsync();

        Assert.Equal(WarmupStatuses.Warm, w.Status);
        Assert.Equal(2, t.Handler.Requests.Count);
    }

    [Fact]
    public async Task Warmup404IsApiException()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(404, """{"detail": "Not Found"}""");

        var e = await Assert.ThrowsAsync<ApiException>(() => t.Client.WarmupAsync());

        Assert.Equal(404, e.StatusCode);
        Assert.Single(t.Handler.Requests);
    }

    [Fact]
    public async Task HealthNonJson503IsAnError()
    {
        using var t = new TestClient(o => o.MaxRetries = 0);
        t.Handler.Respond(503, "Service Unavailable");
        var e = await Assert.ThrowsAsync<ApiException>(() => t.Client.HealthAsync());
        Assert.Equal(503, e.StatusCode);
    }
}

public class LifetimeTests
{
    [Fact]
    public async Task DoesNotDisposeACallerSuppliedHttpClient()
    {
        var t = new TestClient();
        t.Client.Dispose();
        t.Handler.RespondJson(200, """{"status": "ok"}""");
        using (var response = await t.Http.GetAsync("http://lv.test/healthz"))
        {
            Assert.True(response.IsSuccessStatusCode); // the HttpClient still works
        }
        await Assert.ThrowsAsync<ObjectDisposedException>(() => t.Client.HealthAsync());
        t.Http.Dispose();
    }

    [Fact]
    public void RejectsBadOptions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LittleVoiceClient(new LittleVoiceClientOptions { MaxRetries = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LittleVoiceClient(new LittleVoiceClientOptions { Timeout = TimeSpan.Zero }));
    }
}
