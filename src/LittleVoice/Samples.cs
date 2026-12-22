using System;
using System.Collections.Generic;
using System.IO;

namespace LittleVoice
{
    /// <summary>
    /// Three short recordings bundled with the SDK, so a first call needs no audio of your own:
    /// <c>await lv.ScoreAsync(Samples.Word.Audio, Samples.Word.Text)</c>.
    /// Synthetic adult speech (Piper, public-domain LJSpeech voice), for trying the API; not children's speech.
    /// </summary>
    public static class Samples
    {
        /// <summary>"ship red", said clearly: both words score 100 with scores on.</summary>
        public static WordSample Word { get; } = new();

        /// <summary>A two-sentence passage read with one mistake: "hat" for "mat".</summary>
        public static ReadingSample Reading { get; } = new();

        /// <summary>An explanation of 23 + 18 that uses all three key terms.</summary>
        public static ExplanationSample Explanation { get; } = new();

        internal static byte[] Load(string fileName)
        {
            var assembly = typeof(Samples).Assembly;
            using var stream = assembly.GetManifestResourceStream("LittleVoice.Samples." + fileName)
                ?? throw new InvalidOperationException($"Sample {fileName} is missing from the LittleVoice assembly.");
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }

    /// <summary>Base of the bundled samples: the audio (Ogg Opus) and its upload file name.</summary>
    public abstract class Sample
    {
        private readonly Lazy<byte[]> _audio;

        private protected Sample(string fileName)
        {
            FileName = fileName;
            _audio = new Lazy<byte[]>(() => Samples.Load(fileName));
        }

        /// <summary>The recording (Ogg Opus). A fresh copy each time, so changing it changes nothing else.</summary>
        public byte[] Audio => (byte[])_audio.Value.Clone();

        /// <summary>Upload file name, e.g. <c>word.ogg</c>; pass it as <c>fileName:</c> if you like.</summary>
        public string FileName { get; }
    }

    /// <summary><see cref="Samples.Word"/>: for <see cref="LittleVoiceClient.ScoreAsync(byte[], string?, string?, int?, string?, double?, string?, System.Threading.CancellationToken, bool?, double?, int?)"/>.</summary>
    public sealed class WordSample : Sample
    {
        internal WordSample() : base("word.ogg")
        {
        }

        /// <summary>The words said: <c>"ship red"</c>.</summary>
        public string Text => "ship red";
    }

    /// <summary><see cref="Samples.Reading"/>: for <see cref="LittleVoiceClient.ReadAsync(byte[], string, double?, string?, System.Threading.CancellationToken)"/>.</summary>
    public sealed class ReadingSample : Sample
    {
        internal ReadingSample() : base("reading.ogg")
        {
        }

        /// <summary>The passage. The recording says "hat" for "mat".</summary>
        public string Passage => "The cat sat on the mat. It was a sunny day, so the cat went to sleep in the sun.";
    }

    /// <summary><see cref="Samples.Explanation"/>: for <see cref="LittleVoiceClient.ExplainAsync(byte[], string?, IEnumerable{string}?, int?, bool?, string?, System.Threading.CancellationToken)"/>.</summary>
    public sealed class ExplanationSample : Sample
    {
        private static readonly string[] Terms = { "tens", "regroup", "because" };

        internal ExplanationSample() : base("explanation.ogg")
        {
        }

        /// <summary>The question asked: <c>"How did you solve 23 + 18?"</c>.</summary>
        public string Prompt => "How did you solve 23 + 18?";

        /// <summary>Terms to look for: tens, regroup, because. All three are said.</summary>
        public IReadOnlyList<string> KeyTerms => Array.AsReadOnly(Terms);
    }
}
