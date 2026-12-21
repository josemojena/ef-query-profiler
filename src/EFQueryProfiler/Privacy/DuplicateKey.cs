using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace EFQueryProfiler.Privacy;

internal static class DuplicateKey
{
    // Lives only in this process, so a stored key can't be checked against guessed values.
    private static readonly byte[] SessionKey = RandomNumberGenerator.GetBytes(32);

    public static string? Compute(string sql, IReadOnlyList<CommandParameter> parameters)
    {
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, SessionKey);
        Append(hmac, Encoding.UTF8.GetBytes(sql));
        foreach (var parameter in parameters)
        {
            if (Encode(parameter.Value) is not { } encoded)
                return null;
            Append(hmac, Encoding.UTF8.GetBytes(parameter.Name));
            Append(hmac, [encoded.Type]);
            Append(hmac, encoded.Bytes);
        }
        return Convert.ToHexStringLower(hmac.GetHashAndReset());
    }

    // Each piece goes in with its length, so ("ab", "c") and ("a", "bc") never hash alike.
    private static void Append(IncrementalHash hash, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(length, data.Length);
        hash.AppendData(length);
        hash.AppendData(data);
    }

    private static (byte Type, byte[] Bytes)? Encode(object? value) => value switch
    {
        null or DBNull => (0, []),
        string text => (1, Encoding.UTF8.GetBytes(text)),
        bool flag => (2, [flag ? (byte)1 : (byte)0]),
        byte or sbyte or short or ushort or int or uint or long => (3, BitConverter.GetBytes(Convert.ToInt64(value))),
        float or double => (4, BitConverter.GetBytes(Convert.ToDouble(value))),
        decimal number => (5, MemoryMarshal.AsBytes(decimal.GetBits(number).AsSpan()).ToArray()),
        Guid id => (6, id.ToByteArray()),
        DateTime date => (7, BitConverter.GetBytes(date.ToBinary())),
        DateTimeOffset date => (8, [.. BitConverter.GetBytes(date.UtcTicks), .. BitConverter.GetBytes(date.Offset.Ticks)]),
        DateOnly date => (9, BitConverter.GetBytes(date.DayNumber)),
        TimeOnly time => (10, BitConverter.GetBytes(time.Ticks)),
        byte[] bytes => (11, bytes),
        _ => null,
    };
}
