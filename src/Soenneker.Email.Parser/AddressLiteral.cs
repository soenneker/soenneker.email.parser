using System;

namespace Soenneker.Email.Parser;

internal static class AddressLiteral
{
    internal static bool IsValid(ReadOnlySpan<char> text)
    {
        if (text.Length < 7)
            return false;
        if (char.IsAsciiDigit(text[0]))
            return IPv4(text);
        if (!text.StartsWith("IPv6:", StringComparison.OrdinalIgnoreCase))
            return false;

        ReadOnlySpan<char> ip = text[5..];
        int start = 0, groups = 0;
        bool compressed = ip.StartsWith("::");
        if (compressed)
            start = 2;

        while (start < ip.Length)
        {
            int end = start;
            while (end < ip.Length && char.IsAsciiHexDigit(ip[end]))
                end++;
            if (end == start || end - start > 4)
                return false;
            if (end < ip.Length && ip[end] == '.')
            {
                if (!IPv4(ip[start..]))
                    return false;
                groups += 2;
                break;
            }

            groups++;
            if (end == ip.Length)
                break;
            if (ip[end] != ':' || end + 1 == ip.Length)
                return false;
            start = end + 1;
            if (ip[start] == ':')
            {
                if (compressed)
                    return false;
                compressed = true;
                start++;
            }
        }
        return compressed ? groups < 8 : groups == 8;
    }

    private static bool IPv4(ReadOnlySpan<char> text)
    {
        if ((uint)(text.Length - 7) > 8)
            return false;
        int count = 0, value = 0, digits = 0;
        foreach (char c in text)
        {
            if (char.IsAsciiDigit(c))
            {
                if (++digits > 3)
                    return false;
                value = value * 10 + c - '0';
            }
            else
            {
                if (c != '.' || digits == 0 || value > 255 || ++count > 3)
                    return false;
                digits = value = 0;
            }
        }
        return count == 3 && digits != 0 && value <= 255;
    }
}
