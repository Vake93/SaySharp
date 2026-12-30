# Kanti.Tts.Tiny

The Kanti Tiny voice for [Kanti.Tts](https://www.nuget.org/packages/Kanti.Tts), English text to speech for .NET in managed C# only. The model
is part of the assembly, 0.2 MB.

```csharp
using Kanti.Tts;

KantiVoice voice = new(KantiTiny.Model);
voice.SaveWav("Your coffee is ready.", "coffee.wav");
```

The model is loaded at the first use of `KantiTiny.Model` and then shared by all voices.

This is an unofficial port of [Kanti Tiny](https://github.com/kantiai/kanti-tts) 1.0.1. It is not made or endorsed by Kanti AI. Licence:
Apache-2.0, like the original. Ship `NOTICE` with your product, and the `CMUDICT-LICENSE` of Kanti.Tts.
