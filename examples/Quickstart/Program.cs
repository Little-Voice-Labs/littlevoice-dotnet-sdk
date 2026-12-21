// Usage: dotnet run --project examples/Quickstart -- <audio-file> "<text>"
// Reads LITTLEVOICE_API_KEY (and LITTLEVOICE_BASE_URL, e.g. http://127.0.0.1:8080 for a local server).
using LittleVoice;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: Quickstart <audio-file> \"<text>\"");
    return 2;
}

using var lv = new LittleVoiceClient(Environment.GetEnvironmentVariable("LITTLEVOICE_API_KEY"));

try
{
    var result = await lv.ScoreAsync(args[0], text: args[1], mode: "gop");
    Console.WriteLine($"expected {result.ExpectedIpa}");
    Console.WriteLine($"heard    {result.HeardIpa}");
    Console.WriteLine($"phone error rate {result.PhoneErrorRate:0.###}, mean score {result.MeanScore?.ToString() ?? "-"}");
    foreach (var word in result.Words)
    {
        var phones = string.Join(" ", word.PhoneScores.Select(p => $"{p.Phone}:{p.Score}"));
        Console.WriteLine($"  {word.Word,-12} {(word.Correct ? "correct" : "check")}  score {word.Score?.ToString() ?? "-"}  {phones}");
    }
    foreach (var note in result.Notes)
    {
        Console.WriteLine(note);
    }
    if (result.Usage is { } usage)
    {
        var left = usage.MinutesUnlimited ? "unlimited" : $"{usage.MinutesRemaining:0.##}";
        Console.WriteLine($"minutes remaining: {left}");
    }
    return 0;
}
catch (RateLimitException e)
{
    Console.Error.WriteLine($"Rate limited ({e.Code}); retry after {e.RetryAfter?.TotalSeconds ?? 0} s.");
}
catch (InsufficientMinutesException e)
{
    Console.Error.WriteLine($"Out of minutes: {e.Message} Buy more: {e.BuyUrl}");
}
catch (ApiException e)
{
    Console.Error.WriteLine($"API error {e.StatusCode} {e.Code}: {e.Message}");
}
catch (LittleVoiceException e)
{
    Console.Error.WriteLine($"Could not reach Little Voice: {e.Message}");
}
return 1;
