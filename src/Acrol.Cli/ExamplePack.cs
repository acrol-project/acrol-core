using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Acrol.Cli;

/// <summary>Writes a complete source pack whose audio and logos are generated here, as a starting point and for tests.</summary>
public static class ExamplePack
{
    private const int Rate = 48000;

    public static void Write(string folder)
    {
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) throw new IOException($"'{folder}' is not empty.");
        Directory.CreateDirectory(Path.Combine(folder, "audio"));

        double[][] scales = { [261.63, 329.63, 392.00, 523.25], [220.00, 261.63, 329.63, 440.00], [293.66, 369.99, 440.00, 587.33] };
        for (int t = 0; t < scales.Length; t++) Wav($"track-{t + 1}", Tones(scales[t], 48 + 8 * t, 0.5));
        Wav("intro-1", Tones([110, 165], 12, 0.25));
        Wav("chatter-1", Tones([110, 98, 110, 165], 24, 0.25));
        Wav("ident-1", Tones([880, 1108.73, 1318.51], 12, 0.3));
        Wav("ad-1", Tones([440, 440, 660, 660], 24, 0.3));

        File.WriteAllBytes(Path.Combine(folder, "logo.png"), Logo(512, mono: false));
        File.WriteAllBytes(Path.Combine(folder, "logo-mono.png"), Logo(128, mono: true));

        using Stream manifest = typeof(ExamplePack).Assembly.GetManifestResourceStream("synthetic-fm.station.json")!;
        using FileStream target = File.Create(Path.Combine(folder, "station.json"));
        manifest.CopyTo(target);

        void Wav(string name, short[] samples)
        {
            using var w = new BinaryWriter(File.Create(Path.Combine(folder, "audio", name + ".wav")));
            w.Write("RIFF"u8); w.Write(36 + 2 * samples.Length); w.Write("WAVEfmt "u8);
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(2 * samples.Length);
            foreach (short s in samples) w.Write(s);
        }
    }

    private static short[] Tones(double[] notes, int count, double seconds)
    {
        int length = (int)(Rate * seconds);
        var samples = new short[count * length];
        for (int i = 0; i < samples.Length; i++)
        {
            double inNote = (double)(i % length) / length;
            double envelope = Math.Min(1, inNote * 40) * Math.Exp(-3 * inNote);
            samples[i] = (short)(9000 * envelope * Math.Sin(2 * Math.PI * notes[i / length % notes.Length] * i / Rate));
        }
        return samples;
    }

    /// <summary>Three rings around a dot: on a dark square, or white on transparent.</summary>
    private static byte[] Logo(int size, bool mono)
    {
        var raw = new MemoryStream();
        for (int y = 0; y < size; y++)
        {
            raw.WriteByte(0);       // no line filter
            for (int x = 0; x < size; x++)
            {
                double d = Math.Sqrt(Math.Pow(x - size / 2.0 + 0.5, 2) + Math.Pow(y - size / 2.0 + 0.5, 2)) / size;
                bool ink = d < 0.08 || d is > 0.16 and < 0.21 || d is > 0.28 and < 0.33 || d is > 0.40 and < 0.45;
                raw.Write(mono ? [255, 255, 255, (byte)(ink ? 255 : 0)] : ink ? [255, 190, 60, 255] : [28, 24, 48, 255]);
            }
        }

        var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) raw.WriteTo(z);

        var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, size);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), size);
        header[8] = 8;              // bits per channel
        header[9] = 6;              // red, green, blue, alpha
        Chunk("IHDR", header);
        Chunk("IDAT", packed.ToArray());
        Chunk("IEND", []);
        return png.ToArray();

        void Chunk(string type, byte[] data)
        {
            byte[] body = [.. Encoding.ASCII.GetBytes(type), .. data];
            var number = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            png.Write(number);
            png.Write(body);
            BinaryPrimitives.WriteUInt32BigEndian(number, Crc(body));
            png.Write(number);
        }
    }

    private static uint Crc(byte[] data)
    {
        uint crc = uint.MaxValue;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }
}
