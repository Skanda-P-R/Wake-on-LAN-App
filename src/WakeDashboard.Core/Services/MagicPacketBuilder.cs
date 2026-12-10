using System.Globalization;

namespace WakeDashboard.Core.Services;

public static class MagicPacketBuilder
{
    public const int MagicPacketLength = 102;
    private const int MacByteLength = 6;
    private const int HeaderLength = 6;
    private const int MacRepetitions = 16;

    /// <summary>
    /// Parses a MAC address formatted with ':', '-', '.' or no separators into 6 bytes.
    /// </summary>
    public static byte[] ParseMacAddress(string macAddress)
    {
        if (string.IsNullOrWhiteSpace(macAddress))
        {
            throw new FormatException("MAC address cannot be empty.");
        }

        Span<char> hexChars = stackalloc char[12];
        var count = 0;

        foreach (var c in macAddress.Trim())
        {
            if (c is ':' or '-' or '.' or ' ')
            {
                continue;
            }

            if (!Uri.IsHexDigit(c))
            {
                throw new FormatException($"Invalid character '{c}' in MAC address '{macAddress}'.");
            }

            if (count >= 12)
            {
                throw new FormatException($"MAC address '{macAddress}' has too many hexadecimal digits.");
            }

            hexChars[count++] = c;
        }

        if (count != 12)
        {
            throw new FormatException($"MAC address '{macAddress}' must contain exactly 12 hexadecimal digits.");
        }

        var bytes = new byte[MacByteLength];
        for (var i = 0; i < MacByteLength; i++)
        {
            bytes[i] = byte.Parse(hexChars.Slice(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        return bytes;
    }

    public static bool TryParseMacAddress(string macAddress, out byte[] macBytes)
    {
        try
        {
            macBytes = ParseMacAddress(macAddress);
            return true;
        }
        catch (FormatException)
        {
            macBytes = [];
            return false;
        }
    }

    public static string NormalizeMacAddress(string macAddress, char separator = '-')
    {
        var bytes = ParseMacAddress(macAddress);
        return string.Join(separator, bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Builds the standard 102-byte Wake-on-LAN magic packet: 6 bytes of 0xFF followed by 16 repetitions of the target MAC.
    /// </summary>
    public static byte[] Build(string macAddress)
    {
        var macBytes = ParseMacAddress(macAddress);
        var packet = new byte[MagicPacketLength];

        Array.Fill(packet, (byte)0xFF, 0, HeaderLength);
        for (var i = 0; i < MacRepetitions; i++)
        {
            Buffer.BlockCopy(macBytes, 0, packet, HeaderLength + (i * MacByteLength), MacByteLength);
        }

        return packet;
    }
}
