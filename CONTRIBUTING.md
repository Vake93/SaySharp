# Contributing to SaySharp

Pull requests are not accepted. You are welcome to:

- open an issue for a bug or an idea. For a wrong pronunciation or a wrong sound, give the exact text and the `Seed`.
- fork the project and change it as you like, under its [licence](LICENSE). Please give a fork its own name: the licence covers neither the
  name SaySharp nor the name Kanti.

The rest of this page is for work on the code.

## Build and test

You need the .NET 10 SDK.

```sh
dotnet test -c Release                                            # a few seconds; without -c Release about half a minute
dotnet run --project samples/SaySharp.Cli -- "Some text." out.wav
dotnet pack -c Release                                            # both packages
```

The code is formatted with CSharpier: run `dotnet tool restore` once, then `dotnet csharpier format .` after a change.

## The rule: same samples as the C version

The library makes the same samples as [Kanti Tiny](https://github.com/kantiai/kanti-tts) 1.0.1, bit for bit. A change that only tidies
up must not change one sample on any processor.

- Do not reorder float adds or multiplies, or regroup them: `(a + b) + c` and `a + (b + c)` differ in the last bits.
- Do not use fused multiply-add (`FusedMultiplyAdd`). It rounds once where the C version, built with `-ffp-contract=off`, rounds twice.
- Use the functions of `VoiceMath` (`Exp`, `Log`, `Sin`, `Reciprocal` ...), not those of `MathF`: the results must not depend on the
  platform's maths library.
- Limits that look arbitrary, such as buffer sizes that cut off text, are usually those of the C version.

One thing differs on purpose: text longer than the C version can speak, or than 4,096 bytes, is split (`Text/SpokenText.cs`).

## Where things are

`src/SaySharp` is the engine and knows no voice. `src/SaySharp.Tiny` is a voice: a model file and a property that loads it. In the engine:

- `SpeechVoice.cs`, `SpeechModel.cs`, `WavFile.cs`: the public API.
- `Text/`: text to phonemes. `SpokenText` cuts long text into pieces, `TextNormalizer` reads it (one file per kind of thing),
  `WordReader` looks a word up in the dictionary, `SpellingRules` reads words that are not there, `Questions` sets how a question ends.
- `Engine/`: phonemes to samples. `Synthesizer` runs the stages of the network, `SoundMaker` makes the sound, `ModelFile` reads a
  model file, `VoiceModel` unpacks its weights, the rest is arithmetic.

## Generated files

`src/SaySharp/Text/Tables.g.cs` and `src/SaySharp.Tiny/Data/tiny.bin` are made from the headers of kanti-tts. Do not edit them; run

```sh
dotnet run tools/generate-tables.cs -- <kanti-tts folder> .
```

## Another voice

A model of the same design as Tiny needs no change in the engine: the sizes of the network are in its file. Only the rows of the encoder and
of the prosody stack must be a multiple of 16 values long; the engine refuses a file where they are not. Make the file with
`tools/generate-tables.cs` and copy `src/SaySharp.Tiny` for the package. A model of another design needs code in `Engine/`, and when its file
holds something else, a new format version in `ModelFile.cs`.

## Packages for nuget.org

The version is in `src/Directory.Build.props`. Build from a clean commit that is on GitHub, as the packages name it:

```sh
dotnet pack -c Release -p:ContinuousIntegrationBuild=true -o artifacts/packages
```

The README is also the page of the package on nuget.org, where relative links do not work: give full addresses in it.

## Test data

Every expected phoneme and sample in `tests/` comes from the C version, never from this library. A test that fails after a change means
the change is wrong, not the data. How to build the two C programs, `reference` and `kanti`, is at the top of `tools/reference.c`.

| Expected results | Made with |
|---|---|
| `Data/texts.expected.txt` | `reference ids texts.txt` |
| `Data/sounds.expected.txt` | `reference pcm sounds.txt 1 1000003` |
| `Data/sentences.expected.txt` | `kanti --lines sentences.txt` |
| strings in `PhonemeTests.cs` | `reference ipa FILE` |
| `SeedThatWrapsToZeroMatches` | `reference pcm FILE 4294967295` |
| the WAV header in `SpeechVoiceTests.cs` | `kanti "Hello." out.wav` |

To compare more texts than the tests have, put one on each line of a file and run both `kanti --lines FILE` and
`dotnet run -c Release --project samples/SaySharp.Cli -- --lines FILE`: the outputs must be equal. Keep the lines under about 900
characters: the C program cuts longer text.
