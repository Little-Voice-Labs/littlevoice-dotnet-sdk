namespace LittleVoice
{
    // Named values for the API's enum-like strings. The model properties stay plain strings so a
    // value added by a newer server never breaks deserialization: compare against these, and
    // treat anything else as unknown, e.g. `if (word.Result == ReadWordResults.Omission) ...`.

    /// <summary>Values for the <c>mode</c> of <see cref="LittleVoiceClient.ScoreAsync(string, string?, string?, int?, string?, double?, string?, System.Threading.CancellationToken, bool?, double?, int?)"/> and <see cref="ScoreResult.Mode"/>.</summary>
    public static class ScoreModes
    {
        /// <summary>The default: the sounds heard, and the sound errors in each word.</summary>
        public const string Match = "match";
        /// <summary>Also a 0-100 goodness-of-pronunciation score for each word and each sound.</summary>
        public const string Gop = "gop";
    }

    /// <summary>Values of <see cref="ReadWord.Result"/>: how each passage word was read.</summary>
    public static class ReadWordResults
    {
        /// <summary>Read as written.</summary>
        public const string Correct = "correct";
        /// <summary>Another word was said instead (see <see cref="ReadWord.Said"/>).</summary>
        public const string Substitution = "substitution";
        /// <summary>Skipped.</summary>
        public const string Omission = "omission";
        /// <summary>Misread, then corrected (see <see cref="ReadWord.Said"/>). Counts as correct.</summary>
        public const string SelfCorrection = "self_correction";
        /// <summary>After the last word the reader attempted.</summary>
        public const string NotReached = "not_reached";
        /// <summary>The word model heard the word, but its sounds didn't match. Counts as correct; worth a listen.</summary>
        public const string PossibleMisread = "possible_misread";
    }

    /// <summary>Values of <see cref="Insertion.Type"/>: words said that aren't in the passage.</summary>
    public static class InsertionTypes
    {
        /// <summary>An extra word, such as "um".</summary>
        public const string Insertion = "insertion";
        /// <summary>A passage word said again.</summary>
        public const string Repetition = "repetition";
    }

    /// <summary>Values in <see cref="ReadResult.Flags"/>: reasons a reading result needs care.</summary>
    public static class ReadFlags
    {
        /// <summary>Background noise was high enough to affect the result.</summary>
        public const string NoisyAudio = "noisy_audio";
        /// <summary>A long stretch of speech had to be cut without a pause.</summary>
        public const string ForcedChunkCut = "forced_chunk_cut";
        /// <summary>The word model recognised no words.</summary>
        public const string NoWordsRecognised = "no_words_recognised";
        /// <summary>Some words were marked <see cref="ReadWordResults.SelfCorrection"/>, which is a heuristic.</summary>
        public const string SelfCorrectionHeuristic = "self_correction_heuristic";
        /// <summary>Some words were marked <see cref="ReadWordResults.PossibleMisread"/>.</summary>
        public const string PossibleMisread = "possible_misread";
        /// <summary>Words were attempted but no reading time could be measured, so there is no words-correct-per-minute.</summary>
        public const string NoTiming = "no_timing";
    }

    /// <summary>Values of <see cref="SelfCorrection.Type"/>: how a child corrected themselves while explaining.</summary>
    public static class SelfCorrectionTypes
    {
        /// <summary>The same one to three words said twice in a row ("if if", "I was I was").</summary>
        public const string Repeat = "repeat";
        /// <summary>A correction word ("no", "wait", "sorry", "oops", "I mean") and a rewording: "the ten no the tens".</summary>
        public const string Restart = "restart";
    }

    /// <summary>Values in <see cref="ExplainResult.Flags"/>: reasons an explanation result needs care.</summary>
    public static class ExplainFlags
    {
        /// <summary>Background noise was high enough to affect the result.</summary>
        public const string NoisyAudio = "noisy_audio";
        /// <summary>A long stretch of speech had to be cut without a pause.</summary>
        public const string ForcedChunkCut = "forced_chunk_cut";
        /// <summary>The word model recognised no words.</summary>
        public const string NoWordsRecognised = "no_words_recognised";
        /// <summary>Some words have no confidence (<see cref="ExplainWord.Confidence"/> is null).</summary>
        public const string ConfidenceUnavailable = "confidence_unavailable";
    }

    /// <summary>Values of <see cref="PhoneError.Type"/>: the sound errors in a scored word.</summary>
    public static class PhoneErrorTypes
    {
        /// <summary>A different sound was heard.</summary>
        public const string Substitution = "substitution";
        /// <summary>An expected sound wasn't heard.</summary>
        public const string Deletion = "deletion";
        /// <summary>An extra sound was heard.</summary>
        public const string Insertion = "insertion";
    }

    /// <summary>Values of <see cref="AlignmentOp.Type"/>: each step of the expected-to-heard alignment.</summary>
    public static class AlignmentOpTypes
    {
        /// <summary>The expected sound was heard.</summary>
        public const string Match = "match";
        /// <summary>A different sound was heard.</summary>
        public const string Substitution = PhoneErrorTypes.Substitution;
        /// <summary>An expected sound wasn't heard.</summary>
        public const string Deletion = PhoneErrorTypes.Deletion;
        /// <summary>An extra sound was heard.</summary>
        public const string Insertion = PhoneErrorTypes.Insertion;
    }

    /// <summary>Values of <see cref="HealthResult.Status"/>.</summary>
    public static class HealthStatuses
    {
        /// <summary>Ready.</summary>
        public const string Ok = "ok";
        /// <summary>The model is still loading (the server answers 503).</summary>
        public const string Loading = "loading";
        /// <summary>The model failed to load (see <see cref="HealthResult.Detail"/>).</summary>
        public const string Error = "error";
    }

    /// <summary>Values of <see cref="WarmupResult.Status"/>.</summary>
    public static class WarmupStatuses
    {
        /// <summary>The word model is starting in the background.</summary>
        public const string Warming = "warming";
        /// <summary>The word model is already warm.</summary>
        public const string Warm = "warm";
        /// <summary>This server has no word model to warm; nothing was done.</summary>
        public const string Skipped = "skipped";
    }

    /// <summary>Values of <see cref="Purchase.Status"/>.</summary>
    public static class PurchaseStatuses
    {
        /// <summary>Checkout started; not paid yet.</summary>
        public const string Open = "open";
        /// <summary>Paid by bank transfer that hasn't cleared yet; the minutes are added when it does.</summary>
        public const string PaymentPending = "payment_pending";
        /// <summary>Paid; the minutes have been added.</summary>
        public const string Paid = "paid";
        /// <summary>The payment failed.</summary>
        public const string Failed = "failed";
        /// <summary>The checkout ran out of time without being paid.</summary>
        public const string Expired = "expired";
    }

    /// <summary>Values of <see cref="HealthResult.WordService"/>: whether reading and transcription are available.</summary>
    public static class WordServiceStatuses
    {
        /// <summary>Available.</summary>
        public const string Up = "up";
        /// <summary>Unavailable: read and transcribe fail with <see cref="ErrorCodes.WordServiceUnavailable"/>.</summary>
        public const string Down = "down";
        /// <summary>Configured but not probed (probing would start a GPU); assumed up until a call fails.</summary>
        public const string Configured = "configured";
    }

    /// <summary>Values of <see cref="ApiException.Code"/>.</summary>
    public static class ErrorCodes
    {
        /// <summary>401: the API key is missing, invalid or revoked (<see cref="AuthenticationException"/>).</summary>
        public const string InvalidApiKey = "invalid_api_key";
        /// <summary>402: not enough minutes for this recording; retrying won't help (<see cref="InsufficientMinutesException"/>).</summary>
        public const string InsufficientMinutes = "insufficient_minutes";
        /// <summary>403: the account is suspended (<see cref="PermissionDeniedException"/>).</summary>
        public const string AccountSuspended = "account_suspended";
        /// <summary>429: too many requests this minute. Retried automatically (<see cref="RateLimitException"/>).</summary>
        public const string RateLimited = "rate_limited";
        /// <summary>429: too many requests running at once. Retried automatically (<see cref="RateLimitException"/>).</summary>
        public const string TooManyConcurrent = "too_many_concurrent";
        /// <summary>429: a free key's passage reads for today are used up; resets at midnight UTC. Not retried (<see cref="RateLimitException"/>).</summary>
        public const string DailyPassageLimit = "daily_passage_limit";
        /// <summary>413: over the length limit for this endpoint.</summary>
        public const string AudioTooLong = "audio_too_long";
        /// <summary>422: under 0.3 seconds, or empty.</summary>
        public const string AudioTooShort = "audio_too_short";
        /// <summary>415: the audio couldn't be decoded.</summary>
        public const string UnsupportedFormat = "unsupported_format";
        /// <summary>422: no speech was found in the recording.</summary>
        public const string NoSpeech = "no_speech";
        /// <summary>400: <c>expected_ipa</c> has symbols Little Voice doesn't support.</summary>
        public const string BadIpa = "bad_ipa";
        /// <summary>422: a field is missing or out of range.</summary>
        public const string BadRequest = "bad_request";
        /// <summary>503: the word model is unavailable; read and transcribe fail, phoneme endpoints still work.</summary>
        public const string WordServiceUnavailable = "word_service_unavailable";
        /// <summary>503: the API can't check keys right now. Retried automatically.</summary>
        public const string ServiceUnavailable = "service_unavailable";
        /// <summary>503: the phonetic model hasn't finished loading. Retried automatically.</summary>
        public const string ModelNotLoaded = "model_not_loaded";
        /// <summary>422: a checkout needs exactly one of a pack code or an offer id.</summary>
        public const string InvalidRequest = "invalid_request";
        /// <summary>404: no pack with that code is on sale.</summary>
        public const string UnknownPack = "unknown_pack";
        /// <summary>404: no open custom offer with that id on this account.</summary>
        public const string UnknownOffer = "unknown_offer";
        /// <summary>503: buying minutes isn't open, or the payment provider failed. Checkout is never retried.</summary>
        public const string BillingUnavailable = "billing_unavailable";
        /// <summary>503: prices can't be loaded right now. Retried automatically.</summary>
        public const string PricingUnavailable = "pricing_unavailable";
        /// <summary>404: no such endpoint.</summary>
        public const string NotFound = "not_found";
        /// <summary>Any other HTTP error, including responses with no Little Voice error body (e.g. a proxy page).</summary>
        public const string HttpError = "http_error";
    }
}
