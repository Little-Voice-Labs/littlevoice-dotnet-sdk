using Xunit;

namespace LittleVoice.Tests;

/// <summary>Runs only when LITTLEVOICE_LIVE_BASE_URL is set.</summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LITTLEVOICE_LIVE_BASE_URL")))
        {
            Skip = "Set LITTLEVOICE_LIVE_BASE_URL to run live tests.";
        }
    }
}

/// <summary>Runs only when LITTLEVOICE_LIVE_BASE_URL is set and LITTLEVOICE_LIVE_READ=1 (read, explain, transcribe).</summary>
public sealed class LiveReadFactAttribute : FactAttribute
{
    public LiveReadFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LITTLEVOICE_LIVE_BASE_URL"))
            || Environment.GetEnvironmentVariable("LITTLEVOICE_LIVE_READ") != "1")
        {
            Skip = "Set LITTLEVOICE_LIVE_BASE_URL and LITTLEVOICE_LIVE_READ=1 to run live read tests.";
        }
    }
}

public class LiveTests
{
    // The bundled samples by default; LITTLEVOICE_LIVE_CLIP (with LITTLEVOICE_LIVE_TEXT) overrides the word clip.
    private static string? ClipPath => Environment.GetEnvironmentVariable("LITTLEVOICE_LIVE_CLIP") is { Length: > 0 } p ? p : null;

    private static string Text => Environment.GetEnvironmentVariable("LITTLEVOICE_LIVE_TEXT") is { Length: > 0 } t ? t
        : ClipPath is null ? Samples.Word.Text : "ship red";

    private static byte[] Clip => ClipPath is { } p ? File.ReadAllBytes(p) : Samples.Word.Audio;

    private static LittleVoiceClient Client() => new(new LittleVoiceClientOptions
    {
        BaseUrl = Environment.GetEnvironmentVariable("LITTLEVOICE_LIVE_BASE_URL"),
        ApiKey = Environment.GetEnvironmentVariable("LITTLEVOICE_LIVE_API_KEY"),
    });

    [LiveFact]
    public async Task Health()
    {
        using var lv = Client();
        var h = await lv.HealthAsync();
        Assert.Contains(h.Status, new[] { "ok", "loading", "error" });
        Assert.False(string.IsNullOrEmpty(h.LittlevoiceVersion));
    }

    [LiveFact]
    public async Task Warmup()
    {
        using var lv = Client();
        var w = await lv.WarmupAsync();
        Assert.Contains(w.Status, new[] { "warming", "warm", "skipped" });
    }

    [LiveFact]
    public async Task Phonemes()
    {
        using var lv = Client();
        var r = await lv.PhonemesAsync(Clip, "word.ogg");
        Assert.False(string.IsNullOrWhiteSpace(r.HeardIpa));
        Assert.NotEmpty(r.Symbols);
        Assert.True(r.DurationS > 0);
    }

    [LiveFact]
    public async Task ScoreMatch()
    {
        using var lv = Client();
        var r = await lv.ScoreAsync(Clip, Text);
        Assert.Equal("match", r.Mode);
        Assert.Equal(2, r.Words.Count);
        Assert.Equal("ship", r.Words[0].Word);
        Assert.Null(r.MeanScore);
        Assert.NotEmpty(r.Alignment);
        Assert.NotEmpty(r.Notes);
    }

    [LiveFact]
    public async Task ScoreWithScores()
    {
        using var lv = Client();
        var r = await lv.ScoreAsync(Clip, Text, scores: true, passScore: 50);
        Assert.Equal("gop", r.Mode);
        Assert.Equal(50, r.GopThreshold);
        Assert.Equal(2, r.Words.Count);
        Assert.All(r.Words, w => Assert.True(w.PhoneScores.Count > 0 && w.Score is not null));
        if (ClipPath is null)
        {
            Assert.All(r.Words, w => Assert.True(w.Correct, $"{w.Word} scored {w.Score}"));
        }
    }

    [LiveFact]
    public async Task ScoreOldAliases()
    {
        using var lv = Client();
        var r = await lv.ScoreAsync(Clip, text: Text, mode: "gop", gopThreshold: 50, fileName: "word.ogg");
        Assert.Equal("gop", r.Mode);
        Assert.Equal(50, r.GopThreshold);
    }

    [LiveFact]
    public async Task G2P()
    {
        using var lv = Client();
        var r = await lv.G2PAsync("ship red");
        Assert.Equal("ship red", r.Text);
        Assert.Equal(2, r.Words.Count);
        Assert.False(string.IsNullOrWhiteSpace(r.ExpectedIpa));
        Assert.NotEmpty(r.Words[0].Ipa);
    }

    [LiveReadFact]
    public async Task ReadFindsTheSampleSubstitution()
    {
        using var lv = Client();
        var r = await lv.ReadAsync(Samples.Reading.Audio, Samples.Reading.Passage, fileName: Samples.Reading.FileName);
        Assert.Equal(r.PassageWords, r.Words.Count);
        var mat = Assert.Single(r.Words, w => w.Result == ReadWordResults.Substitution);
        Assert.Equal("mat", mat.Word.Trim('.').ToLowerInvariant());
        Assert.Equal("hat", mat.Said?.Trim('.').ToLowerInvariant());
        Assert.NotNull(r.WordsCorrectPerMinute);
    }

    [LiveReadFact]
    public async Task ExplainFindsTheSampleKeyTerms()
    {
        using var lv = Client();
        var e = Samples.Explanation;
        var r = await lv.ExplainAsync(e.Audio, e.Prompt, e.KeyTerms, pauseThresholdMs: 700, countLikeAsFiller: false);
        Assert.NotEmpty(r.Words);
        Assert.Equal(700, r.Timing.PauseThresholdMs);
        Assert.Equal(e.KeyTerms, r.KeyTerms.Select(k => k.Term));
        Assert.All(r.KeyTerms, k => Assert.True(k.Said, k.Term));
        Assert.Equal(e.Prompt, r.Prompt);
        Assert.NotEmpty(r.Notes);
    }

    [LiveReadFact]
    public async Task Transcribe()
    {
        using var lv = Client();
        var r = await lv.TranscribeAsync(Samples.Reading.Audio);
        Assert.Contains("sunny day", r.Text, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(r.Chunks);
    }
}
