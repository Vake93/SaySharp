# Kanti.Tts

English text to speech for .NET, in managed C# only: no native libraries and nothing to download at run time.

This package is the engine, with the dictionary. The voice comes in a package of its own:

| Package | Voice | Model |
|---|---|---|
| `Kanti.Tts.Tiny` | Kanti Tiny | 0.2 MB |

```sh
dotnet add package Kanti.Tts.Tiny      # brings Kanti.Tts with it
```

This is an unofficial port of [Kanti Tiny](https://github.com/kantiai/kanti-tts) 1.0.1. It makes the same samples as the C version, bit for bit.

```csharp
using Kanti.Tts;

KantiVoice voice = new(KantiTiny.Model);
voice.SaveWav("Your coffee is ready.", "coffee.wav");

short[] samples = voice.Synthesize("Your coffee is ready.");      // 24 kHz, mono, 16-bit

voice.Synthesize("Your coffee is ready.", block => player.Write(block));      // as soon as they are made, up to 8 ms at a time
```

- English only. It reads numbers, prices, times, dates and units as words.
- The same text and `Seed` always give the same samples.
- A `KantiVoice` is for one call at a time. To speak on several threads, make one for each; they share the model.
- Text with nothing to say (empty, or only quotes, brackets, dashes and the like) throws an `ArgumentException`.
- Needs .NET 10. Works with trimming and Native AOT.

## Speed

Time to speak 50 sentences, 128 seconds of audio, on one thread. It includes the start of the program.

| | 50 sentences | One sentence |
|---|---|---|
| Kanti.Tts, .NET 10 | 1.6 s | 0.15 s |
| Kanti.Tts, Native AOT | 1.9 s | 0.07 s |
| C version, `-O3 -mavx2` | 3.7 s | 0.10 s |
| C version, `-O3` as in its makefile | 6.8 s | 0.18 s |

Measured on an AMD Ryzen 9 5900HS with Linux (WSL) and clang 21; the median of 5 runs. Kanti.Tts uses AVX2 when the processor has it. The C
version has vector code of its own only for ESP32 chips; on a PC it relies on the compiler.

## Difference from the C version

The C version stops at 1,023 phonemes, about 950 characters, and drops the rest. This one splits longer text behind a sentence and speaks all
of it, each part as if it were a text of its own.

## Contributing

Pull requests are not accepted. Bug reports and ideas are welcome as issues, and you are free to fork the project.

For work on a fork, `CONTRIBUTING.md` in the source tells how to build and test, what must stay bit-exact, and where the test data comes from.

## Licence

[Apache-2.0](LICENSE), like the original. Ship [NOTICE](NOTICE) and [CMUDICT-LICENSE](CMUDICT-LICENSE) with your product.
