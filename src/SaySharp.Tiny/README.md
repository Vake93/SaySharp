# SaySharp.Tiny

A small voice for [SaySharp](https://www.nuget.org/packages/SaySharp), English text to speech for .NET in managed C# only. The model
is part of the assembly, 0.2 MB.

```csharp
using SaySharp;

SpeechVoice voice = new(TinyVoice.Model);
voice.SaveWav("Your coffee is ready.", "coffee.wav");
```

The model is loaded at the first use of `TinyVoice.Model` and then shared by all voices.

The voice is that of [Kanti Tiny](https://github.com/kantiai/kanti-tts) 1.0.1; this package is not made or endorsed
by Kanti AI. Licence: Apache-2.0, like the original. Ship `NOTICE` with your product, and the `CMUDICT-LICENSE` of SaySharp.
