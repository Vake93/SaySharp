# SaySharp

English text to speech for .NET, in managed C# only: no native libraries and nothing to download at run time.

This package is the engine, with the dictionary. The voice comes in a package of its own:

| Package | Voice | Model |
|---|---|---|
| `SaySharp.Tiny` | that of Kanti Tiny | 0.2 MB |

```sh
dotnet add package SaySharp.Tiny      # brings SaySharp with it
```

SaySharp is an unofficial port of [Kanti Tiny](https://github.com/kantiai/kanti-tts) 1.0.1, a C program. It makes the same samples, bit for bit.
It is not made or endorsed by Kanti AI.

```csharp
using SaySharp;

SpeechVoice voice = new(TinyVoice.Model);
voice.SaveWav("Your coffee is ready.", "coffee.wav");

short[] samples = voice.Synthesize("Your coffee is ready.");      // 24 kHz, mono, 16-bit

voice.Synthesize("Your coffee is ready.", block => player.Write(block));      // as soon as they are made, up to 8 ms at a time
```

- English only. It reads numbers, prices, times, dates and units as words.
- The same text and `Seed` always give the same samples.
- A `SpeechVoice` is for one call at a time. To speak on several threads, make one for each; they share the model.
- Text with nothing to say (empty, or only quotes, brackets, dashes and the like) throws an `ArgumentException`.
- Needs .NET 10. Works with trimming and Native AOT.

## Speed

Time to speak 50 sentences, 128 seconds of audio, on one thread. It includes the start of the program.

| | Ryzen 9 5900HS | Raspberry Pi 5 | Apple M1 |
|---|---|---|---|
| SaySharp, .NET 10 | 1.6 s | 3.6 s | 1.5 s |
| SaySharp, Native AOT | 1.9 s | 3.3 s | 1.6 s |
| C version, built for the processor | 3.7 s | 7.5 s | not measured |
| C version, `-O3` as in its makefile | 6.8 s | 10.3 s | not measured |

The same for one sentence, where the start of the program counts most:

| | Ryzen 9 5900HS | Raspberry Pi 5 | Apple M1 |
|---|---|---|---|
| SaySharp, .NET 10 | 0.15 s | 0.27 s | 0.14 s |
| SaySharp, Native AOT | 0.07 s | 0.11 s | 0.06 s |
| C version, built for the processor | 0.10 s | 0.20 s | not measured |
| C version, `-O3` as in its makefile | 0.18 s | 0.27 s | not measured |

The median of 5 runs on the Ryzen (Linux in WSL, clang 21, `-mavx2`) and of 3 on the others (Raspberry Pi: gcc 14, `-mcpu=cortex-a76`).
SaySharp picks the vector instructions of the processor it runs on. The C version has vector code of its own only for ESP32 chips; elsewhere
it relies on the compiler.

## Difference from the C version

The C version stops at 1,023 phonemes, about 950 characters, and drops the rest. This one splits longer text behind a sentence and speaks all
of it, each part as if it were a text of its own.

## Contributing

Pull requests are not accepted. Bug reports and ideas are welcome as issues, and you are free to fork the project.

For work on a fork, [CONTRIBUTING.md](https://github.com/Vake93/SaySharp/blob/main/CONTRIBUTING.md) tells how to build and test, what must stay bit-exact, and where the test data comes from.

## Licence

[Apache-2.0](https://github.com/Vake93/SaySharp/blob/main/LICENSE), like the original. Ship [NOTICE](https://github.com/Vake93/SaySharp/blob/main/NOTICE) and
[CMUDICT-LICENSE](https://github.com/Vake93/SaySharp/blob/main/CMUDICT-LICENSE) with your product.
