using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace ProPig.Habits;

internal static partial class GeuttunDeckArtwork
{
    internal static bool CanImportExtension(string extension, bool legacyFormats) => extension.ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" => true,
        ".gif" or ".bmp" or ".ico" => legacyFormats,
        _ => false
    };

    // The three original public/widgets/mirabox GIFs have matching, pre-rendered native sprite sheets.
    // A user's own image keeps its artwork even when it uses the same name as a distributed GIF.
    internal static bool IsBundledGif(Stream verifiedFile, string? brand)
    {
        var expected = brand switch
        {
            "google" => "F64076DC7F500527F1B17FA12EFBFC0182BC3AA4EC63759FE6698E4D30D9F865",
            "youtube" => "62789D391966D00C65EC197F50C64588489E53176FA3324E5E4C2E36F5BE85A4",
            "propig" => "2F05ABD3570B7523F218A42BD1ED3764DE4FD9FA6EECA63EABF234E26C0446B4",
            _ => null
        };
        if (expected == null) return false;
        verifiedFile.Position = 0;
        return Convert.ToHexString(SHA256.HashData(verifiedFile)) == expected;
    }

    private static InvalidDataException InvalidLegacyImage() => new("지원하지 않거나 손상된 키 이미지입니다.");
    private static byte[] LegacyStill(byte[] data)
    {
        var source = data.AsSpan();
        if (source.StartsWith("BM"u8)) return data;
        if (source.StartsWith("GIF87a"u8) || source.StartsWith("GIF89a"u8)) return FirstGifFrame(data);
        if (source.StartsWith((ReadOnlySpan<byte>)[0, 0, 1, 0])) return IconVariant(data);
        throw InvalidLegacyImage();
    }

    // WIC only receives a single GIF frame, regardless of the number of frames in the source.
    private static byte[] FirstGifFrame(byte[] data)
    {
        if (data.Length < 13) throw InvalidLegacyImage();
        int pos = 13;
        void Skip(int count)
        {
            if (count > data.Length - pos) throw InvalidLegacyImage();
            pos += count;
        }
        void Table(byte flags) { if ((flags & 128) != 0) Skip(3 * (2 << (flags & 7))); }
        void Blocks()
        {
            for (;;)
            {
                Skip(1);
                if (data[pos - 1] is 0) return;
                Skip(data[pos - 1]);
            }
        }
        Table(data[10]);
        while (pos < data.Length)
        {
            byte marker = data[pos++];
            if (marker == 0x21) { Skip(1); Blocks(); continue; }
            if (marker != 0x2c) throw InvalidLegacyImage();
            Skip(9); Table(data[pos - 1]); Skip(1); Blocks();
            var frame = new byte[pos + 1];
            data.AsSpan(0, pos).CopyTo(frame);
            frame[pos] = 0x3b;
            return frame;
        }
        throw InvalidLegacyImage();
    }

    private static byte[] IconVariant(byte[] data)
    {
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4));
        if (count is < 1 or > 256 || data.Length < 6 + count * 16) throw InvalidLegacyImage();
        int best = -1, bestScore = int.MaxValue, offset = 0, length = 0;
        for (int i = 0; i < count; ++i)
        {
            var entry = data.AsSpan(6 + i * 16, 16);
            var size = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]);
            var start = BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
            if (size <= 0 || start < 6 + count * 16 || start > data.Length - size) throw InvalidLegacyImage();
            int edge = Math.Min(entry[0] == 0 ? 256 : entry[0], entry[1] == 0 ? 256 : entry[1]);
            int score = edge >= Pixels ? edge - Pixels : 256 + Pixels - edge;
            if (score >= bestScore) continue;
            (best, bestScore, offset, length) = (i, score, start, size);
        }
        var result = new byte[22 + length];
        data.AsSpan(0, 6).CopyTo(result);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(4), 1);
        data.AsSpan(6 + best * 16, 16).CopyTo(result.AsSpan(6));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(18), 22);
        data.AsSpan(offset, length).CopyTo(result.AsSpan(22));
        return result;
    }
}
