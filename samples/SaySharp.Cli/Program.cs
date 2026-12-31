// The same command-line program as that of the C version (kanti.c).
//   say "Some text." out.wav     write a 24 kHz mono WAV
//   say --lines FILE             print the reference checks for each line: number, samples, checksum
using System.Globalization;
using SaySharp;

if (args.Length != 2)
{
    Console.Error.WriteLine("usage: say \"Some text.\" out.wav\n       say --lines FILE");
    return 2;
}
SpeechVoice voice = new(TinyVoice.Model);
try
{
    if (args[0] == "--lines")
    {
        int number = 0;
        foreach (string line in File.ReadLines(args[1]))
        {
            uint sum = 2166136261u;
            int samples = 0;
            voice.Synthesize(
                line,
                block =>
                {
                    samples += block.Length;
                    foreach (short sample in block)
                    {
                        sum = (sum ^ (byte)sample) * 16777619u;
                        sum = (sum ^ (byte)(sample >> 8)) * 16777619u;
                    }
                }
            );
            Console.Out.Write($"{++number} {samples} {sum}\n");
        }
        return 0;
    }
    voice.SaveWav(args[0], args[1]);
    double seconds = (new FileInfo(args[1]).Length - 44) / (2.0 * SpeechVoice.SampleRate);
    Console.WriteLine(
        string.Create(CultureInfo.InvariantCulture, $"{args[1]}: {seconds:F2} s of speech")
    );
    return 0;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
