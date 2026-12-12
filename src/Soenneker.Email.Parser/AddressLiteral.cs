using System;

namespace Soenneker.Email.Parser;

internal static class AddressLiteral
{
    internal static bool IsValid(ReadOnlySpan<char> text)
    {
        if (!text.StartsWith("IPv6:", StringComparison.OrdinalIgnoreCase))
            return IPv4(text);

        text = text[5..];
        int gap = text.IndexOf("::");
        if (gap < 0)
            return Groups(text, true) == 8;

        int left = gap == 0 ? 0 : Groups(text[..gap], false);
        int right = gap + 2 == text.Length ? 0 : Groups(text[(gap + 2)..], true);
        return left >= 0 && right >= 0 && left + right < 8;
    }

    private static int Groups(ReadOnlySpan<char> text, bool allowIPv4)
    {
        int count = 0;
        foreach (Range segment in text.Split(':'))
        {
            ReadOnlySpan<char> group = text[segment];
            if (allowIPv4 && segment.End.Value == text.Length && group.Contains('.'))
                return IPv4(group) ? count + 2 : -1;
            if (group.Length is 0 or > 4)
                return -1;
            foreach (char c in group)
                if (!char.IsAsciiHexDigit(c))
                    return -1;
            count++;
        }
        return count;
    }

    private static bool IPv4(ReadOnlySpan<char> text)
    {
        int count = 0;
        foreach (Range segment in text.Split('.'))
        {
            ReadOnlySpan<char> octet = text[segment];
            if (++count > 4 || octet.Length is 0 or > 3)
                return false;
            int value = 0;
            foreach (char c in octet)
            {
                if (!char.IsAsciiDigit(c))
                    return false;
                value = value * 10 + c - '0';
            }
            if (value > 255)
                return false;
        }
        return count == 4;
    }
}
