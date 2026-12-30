// The command-line program of the C version (kanti.c).
//   kanti "Some text." out.wav     write a 24 kHz mono WAV
//   kanti --lines FILE             print the reference checks for each line: number, samples, checksum
using System.Globalization;
using Kanti.Tts;

if (args.Length != 2)
{
    Console.Error.WriteLine("usage: kanti \"Some text.\" out.wav\n       kanti --lines FILE");
    return 2;
}
KantiVoice voice = new(KantiTiny.Model);
try
{
    if (args[0] == "--lines")
    {
        int number = 0;
        foreach (string line in File.ReadLines(args[1]))
        {
            uint sum = 2166136261u;
            int samples = 0;
            voice.Synthesize(line, block =>
            {
                samples += block.Length;
                foreach (short sample in block)
                {
                    sum = (sum ^ (byte)sample) * 16777619u;
                    sum = (sum ^ (byte)(sample >> 8)) * 16777619u;
                }
            });
            Console.Out.Write($"{++number} {samples} {sum}\n");
        }
        return 0;
    }
    voice.SaveWav(args[0], args[1]);
    double seconds = (new FileInfo(args[1]).Length - 44) / (2.0 * KantiVoice.SampleRate);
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
