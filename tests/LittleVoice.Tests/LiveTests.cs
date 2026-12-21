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
    private const string Passage =
        "Sam has a big brown dog. The dog likes to run in the park. One day the dog ran after a red ball. " +
        "Sam ran too, and they both fell in the grass.";

    private static string Clip => Env("LITTLEVOICE_LIVE_CLIP",
        "/Users/drewshoaf/lvl/littlevoice/tests/fixtures/clips/ship_red.wav");

    private static string ReadClip => Env("LITTLEVOICE_LIVE_READ_CLIP",
        "/Users/drewshoaf/lvl/littlevoice/harness/sets/planted/short_errors.wav");

    private static string Env(string name, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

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
    public async Task Phonemes()
    {
        using var lv = Client();
        var r = await lv.PhonemesAsync(Clip);
        Assert.False(string.IsNullOrWhiteSpace(r.HeardIpa));
        Assert.NotEmpty(r.Symbols);
        Assert.True(r.DurationS > 0);
    }

    [LiveFact]
    public async Task ScoreMatch()
    {
        using var lv = Client();
        var r = await lv.ScoreAsync(Clip, text: "ship red");
        Assert.Equal("match", r.Mode);
        Assert.Equal(2, r.Words.Count);
        Assert.Equal("ship", r.Words[0].Word);
        Assert.Null(r.MeanScore);
        Assert.NotEmpty(r.Alignment);
        Assert.NotEmpty(r.Notes);
    }

    [LiveFact]
    public async Task ScoreGop()
    {
        using var lv = Client();
        var r = await lv.ScoreAsync(await File.ReadAllBytesAsync(Clip), text: "ship red", mode: "gop", gopThreshold: 50, fileName: "ship_red.wav");
        Assert.Equal("gop", r.Mode);
        Assert.Equal(50, r.GopThreshold);
        Assert.Equal(2, r.Words.Count);
        Assert.Contains(r.Words, w => w.PhoneScores.Count > 0 && w.Score is not null);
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
    public async Task Read()
    {
        using var lv = Client();
        await using var stream = File.OpenRead(ReadClip);
        var r = await lv.ReadAsync(stream, Passage, fileName: Path.GetFileName(ReadClip));
        Assert.Equal(33, r.PassageWords);
        Assert.Equal(33, r.Words.Count);
        Assert.Contains(r.Words, w => w.Result != "correct");
        Assert.NotEmpty(r.Insertions);
        Assert.NotNull(r.WordsCorrectPerMinute);
    }

    [LiveReadFact]
    public async Task Explain()
    {
        using var lv = Client();
        var r = await lv.ExplainAsync(ReadClip, prompt: "Tell me about Sam and the dog.",
            keyTerms: new[] { "dog", "park", "regroup" }, pauseThresholdMs: 700, countLikeAsFiller: false);
        Assert.Contains("dog", r.Transcript, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(r.Words);
        Assert.Equal(700, r.Timing.PauseThresholdMs);
        Assert.Equal(new[] { "dog", "park", "regroup" }, r.KeyTerms.Select(k => k.Term));
        Assert.True(r.KeyTerms[0].Said);
        Assert.False(r.KeyTerms[2].Said);
        Assert.Equal("Tell me about Sam and the dog.", r.Prompt);
        Assert.NotEmpty(r.Notes);
    }

    [LiveReadFact]
    public async Task Transcribe()
    {
        using var lv = Client();
        var r = await lv.TranscribeAsync(ReadClip);
        Assert.Contains("Sam has a big dog", r.Text);
        Assert.NotEmpty(r.Chunks);
    }
}
