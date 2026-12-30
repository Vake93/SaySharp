using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace SaySharp;

/// <summary>Writes samples of the voice as a WAV file.</summary>
public static class WavFile
{
    private const int HeaderSize = 44;

    /// <summary>Writes a 24 kHz mono WAV file with 16-bit samples.</summary>
    /// <param name="stream">Where to write; it stays open.</param>
    /// <param name="samples">Samples from <see cref="SpeechVoice"/>.</param>
    public static void Write(Stream stream, ReadOnlySpan<short> samples)
    {
        ArgumentNullException.ThrowIfNull(stream);
        int bytes = checked(samples.Length * sizeof(short));
        Span<byte> header = stackalloc byte[HeaderSize];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], (uint)bytes + HeaderSize - 8);
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], 16); // size of the format block
        BinaryPrimitives.WriteInt16LittleEndian(header[20..], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(header[22..], 1); // one channel
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], SpeechVoice.SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(
            header[28..],
            SpeechVoice.SampleRate * sizeof(short)
        ); // bytes per second
        BinaryPrimitives.WriteInt16LittleEndian(header[32..], sizeof(short)); // bytes per frame
        BinaryPrimitives.WriteInt16LittleEndian(header[34..], 16); // bits per sample
        "data"u8.CopyTo(header[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[40..], bytes);
        stream.Write(header);
        if (BitConverter.IsLittleEndian)
        {
            stream.Write(MemoryMarshal.AsBytes(samples));
            return;
        }
        Span<byte> sample = stackalloc byte[sizeof(short)];
        foreach (short s in samples)
        {
            BinaryPrimitives.WriteInt16LittleEndian(sample, s);
            stream.Write(sample);
        }
    }
}
