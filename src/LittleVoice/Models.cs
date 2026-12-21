using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LittleVoice
{
    // Enum-like values ("match", "gop", "correct", ...) are kept as plain strings so a new server
    // value never breaks deserialization. Unknown JSON fields are ignored.

    /// <summary>Base of every top-level result: carries the parsed JSON as the server sent it.</summary>
    public abstract class LittleVoiceResult
    {
        /// <summary>The whole response body as parsed JSON, including fields this SDK version doesn't model.</summary>
        [JsonIgnore]
        public JsonElement Raw { get; internal set; }
    }

    /// <summary>Which model produced a result.</summary>
    public sealed class ModelInfo
    {
        /// <summary>Model id.</summary>
        public string Id { get; init; } = "";

        /// <summary>Model revision.</summary>
        public string Revision { get; init; } = "";
    }

    /// <summary>The account's usage report, appended to every keyed response (successes and errors).</summary>
    public sealed class Usage
    {
        private double? _minutesRemaining;
        private bool _minutesUnlimited;

        /// <summary>Account tier, e.g. <c>payg</c> or <c>custom</c>.</summary>
        public string Tier { get; init; } = "";

        /// <summary>Price plan slug.</summary>
        public string PricePlan { get; init; } = "";

        /// <summary>Current rate in US dollars per audio minute.</summary>
        public double RateUsdPerMinute { get; init; }

        /// <summary>Billed seconds for this call.</summary>
        public int ThisCallSeconds { get; init; }

        /// <summary>Estimated cost of this call in US dollars.</summary>
        public double ThisCallCostUsd { get; init; }

        /// <summary>Requests per minute allowed for this key.</summary>
        public int RequestsPerMinuteLimit { get; init; }

        /// <summary>Requests left in the current minute, when known.</summary>
        public int? RequestsRemainingThisMinute { get; init; }

        /// <summary>Minutes used in the current period.</summary>
        public double MinutesUsed { get; init; }

        /// <summary>The period <see cref="MinutesUsed"/> covers.</summary>
        public string MinutesUsedPeriod { get; init; } = "";

        /// <summary>Minutes left on the balance; <c>null</c> when <see cref="MinutesUnlimited"/>.</summary>
        [JsonIgnore]
        public double? MinutesRemaining { get => _minutesRemaining; init => _minutesRemaining = value; }

        /// <summary>True when the server reports <c>"minutes_remaining": "unlimited"</c> (Custom plans).</summary>
        [JsonIgnore]
        public bool MinutesUnlimited { get => _minutesUnlimited; init => _minutesUnlimited = value; }

        /// <summary>Date (YYYY-MM-DD) the next minute pack expires (pay-as-you-go).</summary>
        public string? NextExpiry { get; init; }

        /// <summary>Cost so far this billing cycle in US dollars (Custom).</summary>
        public double? CycleCostUsd { get; init; }

        /// <summary>When the billing cycle ends, ISO 8601 (Custom).</summary>
        public string? CycleEnds { get; init; }

        [JsonInclude]
        [JsonPropertyName("minutes_remaining")]
        [JsonConverter(typeof(MinutesRemainingConverter))]
        internal MinutesRemainingValue MinutesRemainingWire
        {
            get => new MinutesRemainingValue(_minutesRemaining, _minutesUnlimited);
            set
            {
                _minutesRemaining = value.Minutes;
                _minutesUnlimited = value.Unlimited;
            }
        }
    }

    /// <summary><c>minutes_remaining</c> on the wire: a number, or the string "unlimited".</summary>
    internal readonly record struct MinutesRemainingValue(double? Minutes, bool Unlimited);

    internal sealed class MinutesRemainingConverter : JsonConverter<MinutesRemainingValue>
    {
        public override bool HandleNull => true;

        public override MinutesRemainingValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Number:
                    return new MinutesRemainingValue(reader.GetDouble(), false);
                case JsonTokenType.String:
                    var text = reader.GetString();
                    if (string.Equals(text, "unlimited", StringComparison.OrdinalIgnoreCase))
                    {
                        return new MinutesRemainingValue(null, true);
                    }
                    return double.TryParse(text, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var n)
                        ? new MinutesRemainingValue(n, false)
                        : new MinutesRemainingValue(null, false);
                default:
                    reader.Skip();
                    return new MinutesRemainingValue(null, false);
            }
        }

        public override void Write(Utf8JsonWriter writer, MinutesRemainingValue value, JsonSerializerOptions options)
        {
            if (value.Unlimited)
            {
                writer.WriteStringValue("unlimited");
            }
            else if (value.Minutes is double m)
            {
                writer.WriteNumberValue(m);
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }

    /// <summary>Result of <see cref="LittleVoiceClient.HealthAsync"/> (returned for 200 and 503).</summary>
    public sealed class HealthResult : LittleVoiceResult
    {
        /// <summary><c>ok</c>, <c>loading</c> or <c>error</c>: see <see cref="HealthStatuses"/>.</summary>
        public string Status { get; init; } = "";

        /// <summary>Why the model isn't ready, when it isn't.</summary>
        public string? Detail { get; init; }

        /// <summary>Inference threads.</summary>
        public int? Threads { get; init; }

        /// <summary>The phonetic model.</summary>
        public ModelInfo Model { get; init; } = new ModelInfo();

        /// <summary>Server version.</summary>
        public string LittlevoiceVersion { get; init; } = "";

        /// <summary><c>up</c>, <c>down</c> or <c>configured</c>: see <see cref="WordServiceStatuses"/>.</summary>
        public string WordService { get; init; } = "";

        /// <summary>The word model, when known.</summary>
        public ModelInfo? WordModel { get; init; }
    }

    /// <summary>One IPA symbol with its time span in seconds.</summary>
    public sealed class PhonemeSymbol
    {
        /// <summary>IPA symbol.</summary>
        public string Symbol { get; init; } = "";

        /// <summary>Start, seconds.</summary>
        public double Start { get; init; }

        /// <summary>End, seconds.</summary>
        public double End { get; init; }
    }

    /// <summary>Result of <c>PhonemesAsync</c>.</summary>
    public sealed class PhonemesResult : LittleVoiceResult
    {
        /// <summary>The phonetic model.</summary>
        public ModelInfo Model { get; init; } = new ModelInfo();

        /// <summary>Server version.</summary>
        public string LittlevoiceVersion { get; init; } = "";

        /// <summary>The IPA heard, in scoring form.</summary>
        public string HeardIpa { get; init; } = "";

        /// <summary>The model's raw output.</summary>
        public string HeardIpaRaw { get; init; } = "";

        /// <summary>Each symbol with its timing.</summary>
        public IReadOnlyList<PhonemeSymbol> Symbols { get; init; } = Array.Empty<PhonemeSymbol>();

        /// <summary>Audio duration, seconds.</summary>
        public double DurationS { get; init; }

        /// <summary>Model inference time, seconds.</summary>
        public double InferenceS { get; init; }

        /// <summary>Total server processing time, seconds.</summary>
        public double ProcessingS { get; init; }

        /// <summary>Usage report (keyed calls).</summary>
        public Usage? Usage { get; init; }
    }

    /// <summary>One sound-level error in a scored word.</summary>
    public sealed class PhoneError
    {
        /// <summary><c>substitution</c>, <c>deletion</c> or <c>insertion</c>: see <see cref="PhoneErrorTypes"/>.</summary>
        public string Type { get; init; } = "";

        /// <summary>The expected sound.</summary>
        public string? Expected { get; init; }

        /// <summary>The sound heard.</summary>
        public string? Heard { get; init; }

        /// <summary>Position within the word.</summary>
        public int Position { get; init; }
    }

    /// <summary>A 0-100 goodness-of-pronunciation score for one sound (gop mode).</summary>
    public sealed class PhoneScore
    {
        /// <summary>The expected sound.</summary>
        public string Phone { get; init; } = "";

        /// <summary>Score, 0-100.</summary>
        public int Score { get; init; }
    }

    /// <summary>One word of a <see cref="ScoreResult"/>.</summary>
    public sealed class ScoredWord
    {
        /// <summary>The word.</summary>
        public string Word { get; init; } = "";

        /// <summary>Expected IPA.</summary>
        public string Expected { get; init; } = "";

        /// <summary>Heard IPA.</summary>
        public string Heard { get; init; } = "";

        /// <summary>Whether the word counts as said correctly.</summary>
        public bool Correct { get; init; }

        /// <summary>Start, seconds.</summary>
        public double? Start { get; init; }

        /// <summary>End, seconds.</summary>
        public double? End { get; init; }

        /// <summary>Sound-level errors.</summary>
        public IReadOnlyList<PhoneError> Errors { get; init; } = Array.Empty<PhoneError>();

        /// <summary>gop mode: what the match-mode verdict would have been.</summary>
        public bool? MatchCorrect { get; init; }

        /// <summary>gop mode: word score, 0-100.</summary>
        public int? Score { get; init; }

        /// <summary>gop mode: expected sound to the sound it was closer to.</summary>
        public IReadOnlyDictionary<string, string>? SoundedLike { get; init; }

        /// <summary>gop mode: a score per expected sound.</summary>
        public IReadOnlyList<PhoneScore> PhoneScores { get; init; } = Array.Empty<PhoneScore>();
    }

    /// <summary>One step of the expected-vs-heard alignment.</summary>
    public sealed class AlignmentOp
    {
        /// <summary><c>match</c>, <c>substitution</c>, <c>deletion</c> or <c>insertion</c>: see <see cref="AlignmentOpTypes"/>.</summary>
        public string Type { get; init; } = "";

        /// <summary>The expected sound.</summary>
        public string? Expected { get; init; }

        /// <summary>The sound heard.</summary>
        public string? Heard { get; init; }

        /// <summary>Word index.</summary>
        public int Word { get; init; }

        /// <summary>Position within the word.</summary>
        public int Position { get; init; }

        /// <summary>Start, seconds.</summary>
        public double? Start { get; init; }

        /// <summary>End, seconds.</summary>
        public double? End { get; init; }
    }

    /// <summary>Error counts behind the phone error rate.</summary>
    public sealed class PhoneCounts
    {
        /// <summary>Expected sounds.</summary>
        public int ExpectedPhones { get; init; }

        /// <summary>Substitutions.</summary>
        public int Substitutions { get; init; }

        /// <summary>Deletions.</summary>
        public int Deletions { get; init; }

        /// <summary>Insertions.</summary>
        public int Insertions { get; init; }
    }

    /// <summary>Result of <c>ScoreAsync</c>.</summary>
    public sealed class ScoreResult : LittleVoiceResult
    {
        /// <summary>The phonetic model.</summary>
        public ModelInfo Model { get; init; } = new ModelInfo();

        /// <summary>Server version.</summary>
        public string LittlevoiceVersion { get; init; } = "";

        /// <summary><c>match</c> or <c>gop</c>: see <see cref="ScoreModes"/>.</summary>
        public string Mode { get; init; } = "";

        /// <summary>gop mode: the threshold used.</summary>
        public double? GopThreshold { get; init; }

        /// <summary>gop mode: mean word score.</summary>
        public int? MeanScore { get; init; }

        /// <summary>Expected IPA.</summary>
        public string ExpectedIpa { get; init; } = "";

        /// <summary>Heard IPA.</summary>
        public string HeardIpa { get; init; } = "";

        /// <summary>The model's raw output.</summary>
        public string HeardIpaRaw { get; init; } = "";

        /// <summary>Phone error rate.</summary>
        public double PhoneErrorRate { get; init; }

        /// <summary>Error counts.</summary>
        public PhoneCounts Counts { get; init; } = new PhoneCounts();

        /// <summary>Errors allowed per word.</summary>
        public int Tolerance { get; init; }

        /// <summary>Per-word results.</summary>
        public IReadOnlyList<ScoredWord> Words { get; init; } = Array.Empty<ScoredWord>();

        /// <summary>The full alignment.</summary>
        public IReadOnlyList<AlignmentOp> Alignment { get; init; } = Array.Empty<AlignmentOp>();

        /// <summary>Audio duration, seconds.</summary>
        public double DurationS { get; init; }

        /// <summary>Model inference time, seconds.</summary>
        public double InferenceS { get; init; }

        /// <summary>Total server processing time, seconds.</summary>
        public double ProcessingS { get; init; }

        /// <summary>Notes to show with the scores.</summary>
        public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

        /// <summary>Usage report (keyed calls).</summary>
        public Usage? Usage { get; init; }
    }

    /// <summary>A chunk of audio sent to the word model.</summary>
    public sealed class Chunk
    {
        /// <summary>Chunk index.</summary>
        public int Index { get; init; }

        /// <summary>Start, seconds.</summary>
        public double Start { get; init; }

        /// <summary>End, seconds.</summary>
        public double End { get; init; }

        /// <summary>Whether the chunk was cut mid-speech.</summary>
        public bool ForcedCut { get; init; }

        /// <summary>Words heard in the chunk.</summary>
        public string Text { get; init; } = "";
    }

    /// <summary>Audio quality estimate.</summary>
    public sealed class AudioQuality
    {
        /// <summary>Signal-to-noise ratio in dB, when measurable.</summary>
        public double? SnrDb { get; init; }

        /// <summary>Seconds of detected speech.</summary>
        public double SpeechSeconds { get; init; }

        /// <summary>Whether the audio is noisy.</summary>
        public bool Noisy { get; init; }
    }

    /// <summary>The models behind a read, explain or transcribe result.</summary>
    public sealed class ReadModels
    {
        /// <summary>The word model.</summary>
        public ModelInfo? Word { get; init; }

        /// <summary>The phonetic model.</summary>
        public ModelInfo? Phonetic { get; init; }
    }

    /// <summary>One passage word of a <see cref="ReadResult"/>.</summary>
    public sealed class ReadWord
    {
        /// <summary>Index in the passage.</summary>
        public int Index { get; init; }

        /// <summary>The passage word.</summary>
        public string Word { get; init; } = "";

        /// <summary>
        /// <c>correct</c>, <c>substitution</c>, <c>omission</c>, <c>self_correction</c>, <c>not_reached</c>
        /// or <c>possible_misread</c>: see <see cref="ReadWordResults"/>.
        /// </summary>
        public string Result { get; init; } = "";

        /// <summary>What the reader said instead (substitution, self_correction).</summary>
        public string? Said { get; init; }

        /// <summary>Expected IPA.</summary>
        public string? ExpectedIpa { get; init; }

        /// <summary>Heard IPA.</summary>
        public string? HeardIpa { get; init; }

        /// <summary>IPA of what was said instead (substitution, omission); <see cref="ExpectedIpa"/> is then the passage word's own IPA.</summary>
        public string? SaidIpa { get; init; }

        /// <summary>Goodness-of-pronunciation score, 0-100.</summary>
        public int? Score { get; init; }

        /// <summary>The word model's verdict, when the phonetic check overrode it.</summary>
        public string? WordModel { get; init; }

        /// <summary>Expected sound to the sound it was closer to.</summary>
        public IReadOnlyDictionary<string, string>? SoundedLike { get; init; }

        /// <summary>Start, seconds.</summary>
        public double? Start { get; init; }

        /// <summary>End, seconds.</summary>
        public double? End { get; init; }
    }

    /// <summary>Words said that aren't in the passage.</summary>
    public sealed class Insertion
    {
        /// <summary>Passage word index it follows (-1 = before the first word).</summary>
        public int AfterIndex { get; init; }

        /// <summary>What was said.</summary>
        public string Said { get; init; } = "";

        /// <summary><c>insertion</c> or <c>repetition</c>: see <see cref="InsertionTypes"/>.</summary>
        public string Type { get; init; } = "";

        /// <summary>Start, seconds.</summary>
        public double? Start { get; init; }

        /// <summary>End, seconds.</summary>
        public double? End { get; init; }
    }

    /// <summary>Result of <c>ReadAsync</c>.</summary>
    public sealed class ReadResult : LittleVoiceResult
    {
        /// <summary>The models used.</summary>
        public ReadModels Models { get; init; } = new ReadModels();

        /// <summary>Server version.</summary>
        public string LittlevoiceVersion { get; init; } = "";

        /// <summary>Words in the passage.</summary>
        public int PassageWords { get; init; }

        /// <summary>Words attempted.</summary>
        public int AttemptedWords { get; init; }

        /// <summary>Words read correctly.</summary>
        public int CorrectWords { get; init; }

        /// <summary>Words flagged possible_misread.</summary>
        public int PossibleMisreadWords { get; init; }

        /// <summary>Accuracy, when computable.</summary>
        public double? Accuracy { get; init; }

        /// <summary>Words correct per minute, when computable.</summary>
        public double? WordsCorrectPerMinute { get; init; }

        /// <summary>Seconds of reading.</summary>
        public double? ReadingSeconds { get; init; }

        /// <summary>Per-word results.</summary>
        public IReadOnlyList<ReadWord> Words { get; init; } = Array.Empty<ReadWord>();

        /// <summary>Words said that aren't in the passage.</summary>
        public IReadOnlyList<Insertion> Insertions { get; init; } = Array.Empty<Insertion>();

        /// <summary>Flags such as <c>noisy_audio</c>: see <see cref="ReadFlags"/>.</summary>
        public IReadOnlyList<string> Flags { get; init; } = Array.Empty<string>();

        /// <summary>Notes to show with the scores.</summary>
        public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

        /// <summary>Word transcript.</summary>
        public string Transcript { get; init; } = "";

        /// <summary>Audio chunks.</summary>
        public IReadOnlyList<Chunk> Chunks { get; init; } = Array.Empty<Chunk>();

        /// <summary>Audio quality estimate.</summary>
        public AudioQuality AudioQuality { get; init; } = new AudioQuality();

        /// <summary>The misread threshold used.</summary>
        public double MisreadThreshold { get; init; }

        /// <summary>Audio duration, seconds.</summary>
        public double DurationS { get; init; }

        /// <summary>Phonetic model time, seconds.</summary>
        public double PhoneticS { get; init; }

        /// <summary>Where the phonetic model ran.</summary>
        public string PhoneticOn { get; init; } = "";

        /// <summary>Word service time, seconds.</summary>
        public double WordServiceS { get; init; }

        /// <summary>GPU seconds used.</summary>
        public double? GpuSeconds { get; init; }

        /// <summary>Total server processing time, seconds.</summary>
        public double ProcessingS { get; init; }

        /// <summary>Usage report (keyed calls).</summary>
        public Usage? Usage { get; init; }
    }

    /// <summary>One word of an <see cref="ExplainResult"/>, as the child said it.</summary>
    public sealed class ExplainWord
    {
        /// <summary>The word, as transcribed.</summary>
        public string Word { get; init; } = "";

        /// <summary>Start, seconds from the start of the audio; <c>null</c> when unknown.</summary>
        public double? Start { get; init; }

        /// <summary>End, seconds; <c>null</c> when unknown.</summary>
        public double? End { get; init; }

        /// <summary>The word model's confidence, 0-1; <c>null</c> when unavailable.</summary>
        public double? Confidence { get; init; }

        /// <summary>The word is a filler (um, uh, ...; "like" with <c>countLikeAsFiller</c>).</summary>
        public bool Filler { get; init; }

        /// <summary>An unwritten filler was probably just before this word (inferred, approximate).</summary>
        public bool FillerBefore { get; init; }

        /// <summary>No sounds were matched to this word, so its times are spaced evenly.</summary>
        public bool TimingEstimated { get; init; }
    }

    /// <summary>A silence at least <see cref="ExplainTiming.PauseThresholdMs"/> long.</summary>
    public sealed class Pause
    {
        /// <summary>Start, seconds.</summary>
        public double Start { get; init; }

        /// <summary>End, seconds.</summary>
        public double End { get; init; }

        /// <summary>Length, seconds.</summary>
        public double DurationS { get; init; }

        /// <summary>Index into <see cref="ExplainResult.Words"/> of the word before the pause; <c>null</c> at the start.</summary>
        public int? AfterWord { get; init; }

        /// <summary>Index into <see cref="ExplainResult.Words"/> of the word after the pause; <c>null</c> at the end.</summary>
        public int? BeforeWord { get; init; }
    }

    /// <summary>Timing of an explanation: speaking rate and pauses.</summary>
    public sealed class ExplainTiming
    {
        /// <summary>Audio duration, seconds.</summary>
        public double DurationS { get; init; }

        /// <summary>Seconds from the first word to the last, less the pauses; <c>null</c> when no words were timed.</summary>
        public double? SpeechS { get; init; }

        /// <summary>Non-filler words per minute of <see cref="SpeechS"/>; <c>null</c> when not computable.</summary>
        public double? WordsPerMinute { get; init; }

        /// <summary>The shortest silence counted as a pause, milliseconds.</summary>
        public int PauseThresholdMs { get; init; }

        /// <summary>Each pause, in order.</summary>
        public IReadOnlyList<Pause> Pauses { get; init; } = Array.Empty<Pause>();

        /// <summary>The longest pause, seconds (0 when there are none).</summary>
        public double LongestPauseS { get; init; }
    }

    /// <summary>A filler the word model probably left out of the transcript.</summary>
    public sealed class InferredFiller
    {
        /// <summary>Index into <see cref="ExplainResult.Words"/> of the word it came before.</summary>
        public int BeforeWord { get; init; }

        /// <summary>Roughly when, seconds; <c>null</c> when unknown.</summary>
        public double? At { get; init; }
    }

    /// <summary>Fillers (um, uh, ...) in an explanation.</summary>
    public sealed class ExplainFillers
    {
        /// <summary>Fillers said plus fillers inferred.</summary>
        public int Count { get; init; }

        /// <summary>The fillers in the transcript, lower case, in order.</summary>
        public IReadOnlyList<string> Words { get; init; } = Array.Empty<string>();

        /// <summary>Fillers probably said but left out of the transcript.</summary>
        public IReadOnlyList<InferredFiller> Inferred { get; init; } = Array.Empty<InferredFiller>();

        /// <summary>Whether <see cref="Count"/> is approximate.</summary>
        public bool Approximate { get; init; }
    }

    /// <summary>A place the child repeated or reworded what they were saying.</summary>
    public sealed class SelfCorrection
    {
        /// <summary>Start, seconds; <c>null</c> when unknown.</summary>
        public double? Start { get; init; }

        /// <summary>End, seconds; <c>null</c> when unknown.</summary>
        public double? End { get; init; }

        /// <summary><c>repeat</c> or <c>restart</c>: see <see cref="SelfCorrectionTypes"/>.</summary>
        public string Type { get; init; } = "";

        /// <summary>What was said over the span, fillers included.</summary>
        public string Said { get; init; } = "";

        /// <summary>First and last indexes into <see cref="ExplainResult.Words"/> of the span.</summary>
        public IReadOnlyList<int> Words { get; init; } = Array.Empty<int>();
    }

    /// <summary>Whether, and when, the child said one of the key terms.</summary>
    public sealed class KeyTermResult
    {
        /// <summary>The term, as sent.</summary>
        public string Term { get; init; } = "";

        /// <summary>Whether it was said.</summary>
        public bool Said { get; init; }

        /// <summary>Times it was said.</summary>
        public int Count { get; init; }

        /// <summary>Start of each time it was said, seconds (an entry is <c>null</c> when unknown).</summary>
        public IReadOnlyList<double?> Times { get; init; } = Array.Empty<double?>();
    }

    /// <summary>A word the word model was unsure of; worth a listen.</summary>
    public sealed class LowConfidenceWord
    {
        /// <summary>Index into <see cref="ExplainResult.Words"/>.</summary>
        public int Index { get; init; }

        /// <summary>The word.</summary>
        public string Word { get; init; } = "";

        /// <summary>Start, seconds; <c>null</c> when unknown.</summary>
        public double? Start { get; init; }

        /// <summary>Confidence, 0-1.</summary>
        public double Confidence { get; init; }
    }

    /// <summary>
    /// Result of <c>ExplainAsync</c>: how a child explained their thinking. Features, not scores: they
    /// describe how the child spoke and which terms they used, not whether the explanation is right.
    /// </summary>
    public sealed class ExplainResult : LittleVoiceResult
    {
        /// <summary>The models used.</summary>
        public ReadModels Models { get; init; } = new ReadModels();

        /// <summary>Server version.</summary>
        public string LittlevoiceVersion { get; init; } = "";

        /// <summary>The child's words, fillers and restarts included.</summary>
        public string Transcript { get; init; } = "";

        /// <summary>Each word with its timing and confidence.</summary>
        public IReadOnlyList<ExplainWord> Words { get; init; } = Array.Empty<ExplainWord>();

        /// <summary>Speaking rate and pauses.</summary>
        public ExplainTiming Timing { get; init; } = new ExplainTiming();

        /// <summary>Fillers said and inferred.</summary>
        public ExplainFillers Fillers { get; init; } = new ExplainFillers();

        /// <summary>Repeats and restarts, in order.</summary>
        public IReadOnlyList<SelfCorrection> SelfCorrections { get; init; } = Array.Empty<SelfCorrection>();

        /// <summary>Each key term sent, in order, with whether and when it was said.</summary>
        public IReadOnlyList<KeyTermResult> KeyTerms { get; init; } = Array.Empty<KeyTermResult>();

        /// <summary>Words the word model was unsure of.</summary>
        public IReadOnlyList<LowConfidenceWord> LowConfidenceWords { get; init; } = Array.Empty<LowConfidenceWord>();

        /// <summary>Flags such as <c>noisy_audio</c>: see <see cref="ExplainFlags"/>.</summary>
        public IReadOnlyList<string> Flags { get; init; } = Array.Empty<string>();

        /// <summary>Notes to show with the result.</summary>
        public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

        /// <summary>Audio chunks.</summary>
        public IReadOnlyList<Chunk> Chunks { get; init; } = Array.Empty<Chunk>();

        /// <summary>Audio quality estimate.</summary>
        public AudioQuality AudioQuality { get; init; } = new AudioQuality();

        /// <summary>Audio duration, seconds.</summary>
        public double DurationS { get; init; }

        /// <summary>Phonetic model time, seconds.</summary>
        public double PhoneticS { get; init; }

        /// <summary>Where the phonetic model ran.</summary>
        public string PhoneticOn { get; init; } = "";

        /// <summary>Word service time, seconds.</summary>
        public double WordServiceS { get; init; }

        /// <summary>GPU seconds used.</summary>
        public double? GpuSeconds { get; init; }

        /// <summary>Total server processing time, seconds.</summary>
        public double ProcessingS { get; init; }

        /// <summary>The prompt sent, or <c>null</c>.</summary>
        public string? Prompt { get; init; }

        /// <summary>Usage report (keyed calls).</summary>
        public Usage? Usage { get; init; }
    }

    /// <summary>Result of <c>TranscribeAsync</c>.</summary>
    public sealed class TranscribeResult : LittleVoiceResult
    {
        /// <summary>The models used.</summary>
        public ReadModels Models { get; init; } = new ReadModels();

        /// <summary>Server version.</summary>
        public string LittlevoiceVersion { get; init; } = "";

        /// <summary>Word transcript.</summary>
        public string Text { get; init; } = "";

        /// <summary>Audio chunks.</summary>
        public IReadOnlyList<Chunk> Chunks { get; init; } = Array.Empty<Chunk>();

        /// <summary>Audio quality estimate.</summary>
        public AudioQuality AudioQuality { get; init; } = new AudioQuality();

        /// <summary>Audio duration, seconds.</summary>
        public double DurationS { get; init; }

        /// <summary>Word service time, seconds.</summary>
        public double WordServiceS { get; init; }

        /// <summary>GPU seconds used.</summary>
        public double? GpuSeconds { get; init; }

        /// <summary>Total server processing time, seconds.</summary>
        public double ProcessingS { get; init; }

        /// <summary>Usage report (keyed calls).</summary>
        public Usage? Usage { get; init; }
    }

    /// <summary>One word of a <see cref="G2PResult"/>.</summary>
    public sealed class G2PWord
    {
        /// <summary>The word.</summary>
        public string Word { get; init; } = "";

        /// <summary>Accepted pronunciations; the first is the one used in <see cref="G2PResult.ExpectedIpa"/>.</summary>
        public IReadOnlyList<string> Ipa { get; init; } = Array.Empty<string>();

        /// <summary>Where the pronunciation came from.</summary>
        public string Source { get; init; } = "";
    }

    /// <summary>Result of <c>G2PAsync</c>.</summary>
    public sealed class G2PResult : LittleVoiceResult
    {
        /// <summary>The phonetic model.</summary>
        public ModelInfo Model { get; init; } = new ModelInfo();

        /// <summary>Server version.</summary>
        public string LittlevoiceVersion { get; init; } = "";

        /// <summary>The text looked up.</summary>
        public string Text { get; init; } = "";

        /// <summary>Expected IPA, in the form the scorer compares.</summary>
        public string ExpectedIpa { get; init; } = "";

        /// <summary>Per-word pronunciations.</summary>
        public IReadOnlyList<G2PWord> Words { get; init; } = Array.Empty<G2PWord>();

        /// <summary>Usage report (keyed calls).</summary>
        public Usage? Usage { get; init; }
    }
}
