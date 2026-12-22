using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using Xunit;

namespace LittleVoice.Tests;

/// <summary>Audio from an http(s) URL: downloaded once, without the API key, size-capped.</summary>
public class UrlAudioTests
{
    private static readonly byte[] Clip = { 0x4f, 0x67, 0x67, 0x53, 9, 8, 7, 6, 5 };

    /// <summary>An API server that answers every call with a score body, and an audio server.</summary>
    private static (LocalServer Api, LocalServer Audio, LittleVoiceClient Client) Servers(Func<HttpListenerContext, Task> audio)
    {
        var api = new LocalServer(c => LocalServer.WriteJsonAsync(c, 200, Bodies.Score));
        var files = new LocalServer(audio);
        var client = new LittleVoiceClient(new LittleVoiceClientOptions
        {
            ApiKey = "lv_test_secret",
            BaseUrl = api.BaseUrl,
            Timeout = TimeSpan.FromSeconds(30),
            MaxRetries = 0,
        });
        return (api, files, client);
    }

    [Fact]
    public async Task DownloadsWithoutTheKeyAndUploadsTheBytes()
    {
        var (api, files, lv) = Servers(c => LocalServer.WriteAsync(c, 200, Clip));
        using (api) using (files) using (lv)
        {
            await lv.ScoreAsync(files.BaseUrl + "/clips/ship%20red.ogg?sig=abc#frag", "ship red");

            var download = Assert.Single(files.Requests);
            Assert.Equal("GET", download.Method);
            Assert.Equal("/clips/ship%20red.ogg", download.Path);
            Assert.Null(download.Headers["Authorization"]);
            Assert.DoesNotContain("littlevoice", download.Headers["User-Agent"] ?? "", StringComparison.OrdinalIgnoreCase);
            foreach (string name in download.Headers)
            {
                Assert.DoesNotContain("lv_test_secret", download.Headers[name] ?? "");
            }

            var upload = Assert.Single(api.Requests);
            Assert.Equal("Bearer lv_test_secret", upload.Headers["Authorization"]);
            Assert.Contains("filename=\"ship red.ogg\"", upload.BodyText);
            Assert.Contains("ship red", upload.BodyText);
            Assert.True(ContainsBytes(upload.Body, Clip));
        }
    }

    [Fact]
    public async Task EveryMethodTakesAUrlStringOrUri()
    {
        var (api, files, lv) = Servers(c => LocalServer.WriteAsync(c, 200, Clip));
        using (api) using (files) using (lv)
        {
            var url = files.BaseUrl + "/a/take.webm";
            await lv.PhonemesAsync(url);
            await lv.ScoreAsync(new Uri(url), "ship");
            await lv.ReadAsync(url.ToUpperInvariant().Replace("/A/TAKE.WEBM", "/a/take.webm"), "The cat.");
            await lv.ExplainAsync(new Uri(url), "Why?");
            await lv.TranscribeAsync(url, fileName: "/home/me/jane.ogg");

            Assert.Equal(5, files.Requests.Count);
            Assert.All(files.Requests, r => Assert.Null(r.Headers["Authorization"]));
            var names = api.Requests.Select(r => r.BodyText.Contains("filename=\"take.webm\"") ? "take.webm"
                : r.BodyText.Contains("filename=\"jane.ogg\"") ? "jane.ogg" : "?").ToArray();
            Assert.Equal(new[] { "take.webm", "take.webm", "take.webm", "take.webm", "jane.ogg" }, names);
            Assert.Equal(new[] { "/v1/phonemes", "/v1/score", "/v1/read", "/v1/explain", "/v1/transcribe" },
                api.Requests.Select(r => r.Path));
        }
    }

    [Fact]
    public async Task UrlWithoutAPathIsNamedAudio()
    {
        var (api, files, lv) = Servers(c => LocalServer.WriteAsync(c, 200, Clip));
        using (api) using (files) using (lv)
        {
            await lv.PhonemesAsync(files.BaseUrl + "/");
            Assert.Contains("filename=\"audio\"", Assert.Single(api.Requests).BodyText);
        }
    }

    [Fact]
    public async Task FollowsRedirectsAndDownloadsOnceAcrossRetries()
    {
        var (api, files, lv) = Servers(c =>
        {
            if (c.Request.Url!.AbsolutePath == "/old.ogg")
            {
                c.Response.StatusCode = 302;
                c.Response.RedirectLocation = "/new.ogg";
                return Task.CompletedTask;
            }
            return LocalServer.WriteAsync(c, 200, Clip);
        });
        using (api) using (files) using (lv)
        {
            await lv.PhonemesAsync(files.BaseUrl + "/old.ogg");
            Assert.Equal(new[] { "/old.ogg", "/new.ogg" }, files.Requests.Select(r => r.Path));
            Assert.True(ContainsBytes(Assert.Single(api.Requests).Body, Clip));
        }

        // A retried API call re-sends the bytes it downloaded; it doesn't download again.
        var count = 0;
        using var flaky = new LocalServer(c => Interlocked.Increment(ref count) == 1
            ? LocalServer.WriteJsonAsync(c, 503, "{}")
            : LocalServer.WriteJsonAsync(c, 200, Bodies.Score));
        using var audio = new LocalServer(c => LocalServer.WriteAsync(c, 200, Clip));
        using var client = new LittleVoiceClient(new LittleVoiceClientOptions
        {
            ApiKey = "k", BaseUrl = flaky.BaseUrl, MaxRetries = 2, Delay = (_, _) => Task.CompletedTask,
        });
        await client.ScoreAsync(audio.BaseUrl + "/x.ogg", "ship");
        Assert.Equal(2, flaky.Requests.Count);
        Assert.Single(audio.Requests);
        Assert.All(flaky.Requests, r => Assert.True(ContainsBytes(r.Body, Clip)));
    }

    [Fact]
    public async Task Non2xxIsALittleVoiceExceptionAndNothingIsSent()
    {
        var (api, files, lv) = Servers(c => LocalServer.WriteAsync(c, 404, "nope"u8.ToArray(), "text/plain"));
        using (api) using (files) using (lv)
        {
            var url = files.BaseUrl + "/missing.ogg?token=secret";
            var e = await Assert.ThrowsAsync<LittleVoiceException>(() => lv.ScoreAsync(url, "ship"));
            Assert.Equal($"Could not download audio from {files.BaseUrl}/missing.ogg: HTTP 404", e.Message);
            Assert.IsNotType<ApiException>(e);
            Assert.Empty(api.Requests);
        }
    }

    [Fact]
    public async Task RefusesADeclaredBodyOver50MB()
    {
        var (api, files, lv) = Servers(async c =>
        {
            c.Response.StatusCode = 200;
            c.Response.ContentLength64 = AudioSource.MaxDownloadBytes + 1;
            await c.Response.OutputStream.WriteAsync(Clip);
            c.Response.Abort();
        });
        using (api) using (files) using (lv)
        {
            var e = await Assert.ThrowsAsync<LittleVoiceException>(() => lv.PhonemesAsync(files.BaseUrl + "/big.ogg"));
            Assert.Contains("larger than 50 MB", e.Message);
            Assert.Empty(api.Requests);
        }
    }

    [Fact]
    public async Task RefusesAStreamedBodyOver50MB()
    {
        var (api, files, lv) = Servers(async c =>
        {
            c.Response.StatusCode = 200;
            c.Response.SendChunked = true;
            var chunk = new byte[1 << 20];
            for (var i = 0; i < 51; i++)
            {
                await c.Response.OutputStream.WriteAsync(chunk);
            }
        });
        using (api) using (files) using (lv)
        {
            var e = await Assert.ThrowsAsync<LittleVoiceException>(() => lv.PhonemesAsync(files.BaseUrl + "/big.ogg"));
            Assert.Contains("larger than 50 MB", e.Message);
            Assert.Empty(api.Requests);
        }
    }

    [Fact]
    public async Task ConnectionFailureIsApiConnectionException()
    {
        using var lv = new LittleVoiceClient(new LittleVoiceClientOptions { ApiKey = "k", BaseUrl = "http://127.0.0.1:9", MaxRetries = 0 });
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var e = await Assert.ThrowsAsync<ApiConnectionException>(() => lv.PhonemesAsync($"http://127.0.0.1:{port}/x.ogg"));
        Assert.StartsWith($"Could not download audio from http://127.0.0.1:{port}/x.ogg", e.Message);
    }

    [Fact]
    public async Task RejectsNonHttpUris()
    {
        using var t = new TestClient();
        await Assert.ThrowsAsync<ArgumentException>(() => t.Client.PhonemesAsync(new Uri("ftp://example.com/a.ogg")));
        await Assert.ThrowsAsync<ArgumentException>(() => t.Client.PhonemesAsync(new Uri("/a.ogg", UriKind.Relative)));
        Assert.Empty(t.Handler.Requests);
    }

    [Theory]
    [InlineData("http://x/a.ogg", true)]
    [InlineData("HTTPS://x/a.ogg", true)]
    [InlineData("Https://x", true)]
    [InlineData("/tmp/http://x", false)]
    [InlineData("httpclip.ogg", false)]
    [InlineData("C:\\a.ogg", false)]
    public void TellsUrlsFromPaths(string value, bool isUrl) => Assert.Equal(isUrl, LittleVoiceClient.IsUrl(value));

    private static bool ContainsBytes(byte[] haystack, byte[] needle)
        => haystack.AsSpan().IndexOf(needle) >= 0;
}

/// <summary>scores / passScore / allowedErrors and their old names (mode / gopThreshold / tolerance).</summary>
public class ScoreOptionTests
{
    private static async Task<Dictionary<string, string>> Sent(Func<LittleVoiceClient, Task> call)
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Bodies.Score);
        await call(t.Client);
        return Assert.Single(t.Handler.Requests).Fields;
    }

    [Fact]
    public async Task PositionalTextAndPlainNamesGoOutAsTheOldWireFields()
    {
        Assert.Equal(new Dictionary<string, string> { ["text"] = "ship red", ["mode"] = "gop" },
            await Sent(lv => lv.ScoreAsync(Bodies.Audio, "ship red", scores: true)));
        Assert.Equal(new Dictionary<string, string> { ["text"] = "ship", ["mode"] = "match" },
            await Sent(lv => lv.ScoreAsync(Bodies.Audio, "ship", scores: false)));
        Assert.Equal(new Dictionary<string, string> { ["text"] = "ship", ["tolerance"] = "1" },
            await Sent(lv => lv.ScoreAsync(Bodies.Audio, "ship", allowedErrors: 1)));
        Assert.Equal(new Dictionary<string, string> { ["text"] = "ship", ["mode"] = "gop", ["gop_threshold"] = "60" },
            await Sent(lv => lv.ScoreAsync(Bodies.Audio, "ship", scores: true, passScore: 60)));
    }

    [Fact]
    public async Task PassScoreTurnsScoresOn()
    {
        Assert.Equal(new Dictionary<string, string> { ["text"] = "ship", ["mode"] = "gop", ["gop_threshold"] = "70.5" },
            await Sent(lv => lv.ScoreAsync(Bodies.Audio, "ship", passScore: 70.5)));
        // ...but the old gopThreshold alone still sends only gop_threshold, as before.
        Assert.Equal(new Dictionary<string, string> { ["text"] = "ship", ["gop_threshold"] = "70" },
            await Sent(lv => lv.ScoreAsync(Bodies.Audio, "ship", gopThreshold: 70)));
    }

    [Fact]
    public async Task OldAndNewNamesWithTheSameValueAreFine()
    {
        Assert.Equal(new Dictionary<string, string>
            {
                ["text"] = "ship", ["tolerance"] = "2", ["mode"] = "gop", ["gop_threshold"] = "40",
            },
            await Sent(lv => lv.ScoreAsync(Bodies.Audio, "ship", mode: "gop", gopThreshold: 40, tolerance: 2,
                scores: true, passScore: 40, allowedErrors: 2)));
        Assert.Equal("match", (await Sent(lv => lv.ScoreAsync(Bodies.Audio, "ship", mode: ScoreModes.Match, scores: false)))["mode"]);
    }

    [Fact]
    public async Task ConflictsThrowBeforeAnyRequest()
    {
        using var t = new TestClient();
        var lv = t.Client;
        await Assert.ThrowsAsync<ArgumentException>(() => lv.ScoreAsync(Bodies.Audio, "ship", mode: "match", scores: true));
        await Assert.ThrowsAsync<ArgumentException>(() => lv.ScoreAsync(Bodies.Audio, "ship", mode: "gop", scores: false));
        await Assert.ThrowsAsync<ArgumentException>(() => lv.ScoreAsync(Bodies.Audio, "ship", gopThreshold: 50, passScore: 60));
        await Assert.ThrowsAsync<ArgumentException>(() => lv.ScoreAsync(Bodies.Audio, "ship", tolerance: 0, allowedErrors: 1));
        await Assert.ThrowsAsync<ArgumentException>(() => lv.ScoreAsync(Bodies.Audio, "ship", scores: false, passScore: 60));
        await Assert.ThrowsAsync<ArgumentException>(() => lv.ScoreAsync(Bodies.Audio, "ship", mode: "match", passScore: 60));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => lv.ScoreAsync(Bodies.Audio, "ship", passScore: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => lv.ScoreAsync(Bodies.Audio, "ship", allowedErrors: -1));
        // validated before a path is read or a URL fetched
        await Assert.ThrowsAsync<ArgumentException>(() => lv.ScoreAsync("/does/not/exist.ogg", "ship", scores: false, passScore: 60));
        await Assert.ThrowsAsync<ArgumentException>(() => lv.ScoreAsync("http://127.0.0.1:9/a.ogg", "ship", scores: false, passScore: 60));
        Assert.Empty(t.Handler.Requests);
    }

    [Fact]
    public async Task OldPositionalCallsStillBindAndMeanTheSame()
    {
        using var cts = new CancellationTokenSource();
        // All eight 0.1 arguments, positionally (binds to the kept 0.1 signature).
        Assert.Equal(new Dictionary<string, string>
            {
                ["text"] = "ship", ["tolerance"] = "1", ["mode"] = "gop", ["gop_threshold"] = "50",
            },
            await Sent(lv => lv.ScoreAsync(Bodies.Audio, "ship", null, 1, "gop", 50, "s.wav", cts.Token)));
        Assert.Equal(new Dictionary<string, string> { ["text"] = "ship", ["mode"] = "match" },
            await Sent(lv => lv.ScoreAsync(new MemoryStream(Bodies.Audio), "ship", null, null, "match")));

        // The 0.1 signatures are still in the assembly for code compiled against them.
        foreach (var audio in new[] { typeof(string), typeof(Stream), typeof(byte[]) })
        {
            var old = typeof(LittleVoiceClient).GetMethod("ScoreAsync", new[]
            {
                audio, typeof(string), typeof(string), typeof(int?), typeof(string), typeof(double?), typeof(string),
                typeof(CancellationToken),
            });
            Assert.NotNull(old);
        }
    }

    [Fact]
    public async Task ReadAndExplainArePositional()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, """{"passage_words": 2}""").RespondJson(200, """{"transcript": "x"}""");

        await t.Client.ReadAsync(Bodies.Audio, "The cat.");
        await t.Client.ExplainAsync(Bodies.Audio, "Why?", new[] { "tens" });

        Assert.Equal("The cat.", t.Handler.Requests[0].Fields["passage"]);
        Assert.Equal("Why?", t.Handler.Requests[1].Fields["prompt"]);
        Assert.Equal("[\"tens\"]", t.Handler.Requests[1].Fields["key_terms"]);
    }
}

public class SampleTests
{
    [Theory]
    [InlineData("word.ogg", "0317bd6dbc4d525479087f413bc9bf2867beae22")]
    [InlineData("reading.ogg", "86f334dcd52f27874260827431e9d3b4c6560b3b")]
    [InlineData("explanation.ogg", "021f5dbb97e360f1b0525b98eff273c0a0fcf8f6")]
    public void SamplesAreTheRightBytes(string fileName, string sha1)
    {
        Sample sample = fileName switch
        {
            "word.ogg" => Samples.Word,
            "reading.ogg" => Samples.Reading,
            _ => Samples.Explanation,
        };
        Assert.Equal(fileName, sample.FileName);
        Assert.Equal(sha1, Convert.ToHexString(SHA1.HashData(sample.Audio)).ToLowerInvariant());
    }

    [Fact]
    public void SamplesAreEmbeddedInTheAssembly()
    {
        var names = typeof(LittleVoiceClient).Assembly.GetManifestResourceNames();
        Assert.Contains("LittleVoice.Samples.word.ogg", names);
        Assert.Contains("LittleVoice.Samples.reading.ogg", names);
        Assert.Contains("LittleVoice.Samples.explanation.ogg", names);
        Assert.Equal(3, names.Count(n => n.StartsWith("LittleVoice.Samples.", StringComparison.Ordinal)));
    }

    [Fact]
    public void SampleFields()
    {
        Assert.Equal("ship red", Samples.Word.Text);
        Assert.Equal("The cat sat on the mat. It was a sunny day, so the cat went to sleep in the sun.", Samples.Reading.Passage);
        Assert.Equal("How did you solve 23 + 18?", Samples.Explanation.Prompt);
        Assert.Equal(new[] { "tens", "regroup", "because" }, Samples.Explanation.KeyTerms);
    }

    [Fact]
    public void AudioIsACopy()
    {
        var a = Samples.Word.Audio;
        a[0] ^= 0xff;
        Assert.NotEqual(a[0], Samples.Word.Audio[0]);
    }

    [Fact]
    public async Task OneLineScoreOfTheSample()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Bodies.Score);

        await t.Client.ScoreAsync(Samples.Word.Audio, Samples.Word.Text);

        var req = Assert.Single(t.Handler.Requests);
        Assert.Equal("ship red", req.Fields["text"]);
        Assert.Equal(Samples.Word.Audio, req.Files["audio"].Bytes);
    }
}
