# Bundled sample recordings

Embedded in the LittleVoice assembly and exposed as `Samples.Word`, `Samples.Reading` and
`Samples.Explanation`, so a first call needs no audio of your own.

Synthetic adult speech (Piper, public-domain LJSpeech voice), for trying the API; not children's speech.

| File | Says | Use with |
|---|---|---|
| `word.ogg` | "ship red" | `ScoreAsync(Samples.Word.Audio, Samples.Word.Text, scores: true)`: both words score 100 |
| `reading.ogg` | "The cat sat on the hat. It was a sunny day, so the cat went to sleep in the sun." | `ReadAsync(Samples.Reading.Audio, Samples.Reading.Passage)`: "mat" read as "hat" (substitution) |
| `explanation.ogg` | an explanation of 23 + 18 | `ExplainAsync(Samples.Explanation.Audio, Samples.Explanation.Prompt, Samples.Explanation.KeyTerms)`: tens, regroup and because all said |
