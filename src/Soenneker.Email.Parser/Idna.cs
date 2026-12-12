using System;
using System.Buffers;
using System.Text;

namespace Soenneker.Email.Parser;

// IDNA2008, including the contextual rules in RFC 5892 Appendix A
// and the domain-wide directionality check in RFC 5893.
internal static class Idna
{
    private const int Mark = 8, Virama = 16, Joining = 224, Script = 768;
    private const int Left = 32, Right = 64, Dual = 96, Transparent = 128;
    private const int Greek = 256, Hebrew = 512, Japanese = 768;
    private const int L = 1, R = 2, EN = 3, AN = 4, NSM = 5;

    // Uniform-direction BMP labels need no decomposition or context scans
    // when every scalar is already NFC-stable. A domain of <= 30 UTF-16 units
    // fits even at three UTF-8 octets per unit plus a 64-octet local part.
    internal static bool IsSimpleLabel(ReadOnlySpan<char> label, ref bool rtlDomain)
    {
        if (label.Length >= 4 && label[2] == '-' && label[3] == '-')
            return false;

        if (label.Length > 11)
            return char.IsAsciiLetterLower(label[0]) && IsSimpleMixedLabel(label);

        int direction = Canonical.Properties(label[0]) & 7;
        if (direction is not (L or R))
            return false;
        int aggregate = 0;
        foreach (char c in label)
        {
            int flags = Canonical.Properties(c);
            if ((flags & (Mark | 7)) != direction || flags >= 2048)
                return false;
            aggregate |= c;
        }

        // For at most 11 scalars below U+0800, delta < 12 * 2048,
        // so each needs at most five Punycode digits, plus the prefix.
        if (label.Length > 7 && aggregate >= 2048)
            return false;
        rtlDomain |= direction == R;
        return true;
    }

    // A few non-ASCII letters embedded in an otherwise ASCII label.
    // The caller already checked the endpoints and the short-domain bound.
    private static bool IsSimpleMixedLabel(ReadOnlySpan<char> label)
    {
        int upper = 5 + label.Length;
        foreach (char c in label)
        {
            if (char.IsAscii(c))
            {
                if (!char.IsAsciiLetterLower(c) && c != '-')
                    return false;
                continue;
            }

            upper += 7;
            int flags = Canonical.Properties(c);
            if (upper > 63 || (flags & (Mark | 7)) != L || flags >= 2048)
                return false;
        }
        return true;
    }

    internal static bool CheckLabel(ReadOnlySpan<char> label, bool ace, bool shortDomain, ref int asciiBytes, ref int wireBytes,
        ref bool rtlDomain, ref bool bidiViolation)
    {
        // Each scalar needs at least one octet after the four-octet ACE prefix.
        Span<int> points = stackalloc int[59];
        int count = 0;
        if (ace)
        {
            count = Punycode.Decode(label[4..], points);
            if (count == 0)
                return false;
        }
        else
        {
            ReadOnlySpan<char> remaining = label;
            while (!remaining.IsEmpty)
            {
                if (count == points.Length)
                    return false;
                char c = remaining[0];
                if (!char.IsSurrogate(c))
                {
                    wireBytes += c < 128 ? 0 : c < 2048 ? 1 : 2;
                    points[count++] = c;
                    remaining = remaining[1..];
                }
                else
                {
                    if (Rune.DecodeFromUtf16(remaining, out Rune rune, out int length) != OperationStatus.Done)
                        return false;
                    wireBytes += 2;
                    points[count++] = rune.Value;
                    remaining = remaining[length..];
                }
            }
        }

        points = points[..count];
        if (points[0] == '-' || points[^1] == '-' || (count >= 4 && points[2] == '-' && points[3] == '-'))
            return false;

        Span<int> properties = stackalloc int[59];
        properties = properties[..count];
        int last = 0, combined = 0, directions = 0;
        for (int i = 0; i < count; i++)
        {
            int cp = points[i];
            int flags = Canonical.Properties(cp);
            combined |= flags;
            if ((flags & 7) == 0 || (i == 0 && (flags & Mark) != 0))
                return false;
            properties[i] = flags;
            int direction = flags & 7;
            directions |= 1 << direction;
            if (direction != NSM)
                last = direction;
        }

        if (combined >= 4096 && !Canonical.IsNfc(points, properties))
            return false;

        bool rtl = (directions & ((1 << R) | (1 << AN))) != 0;
        bool latin = (directions & (1 << L)) != 0;
        const int digits = (1 << EN) | (1 << AN);
        rtlDomain |= rtl;
        int first = properties[0] & 7;
        bidiViolation |= rtl
            ? first != R || latin || (directions & digits) == digits || last is not (R or EN or AN)
            : first != L || last is not (L or EN);

        if ((combined & 2048) != 0 && !CheckContext(points, properties))
            return false;

        if (ace)
            return true;

        // At most eight encoded digits per scalar: delta < 64 * 0x110000,
        // and each step reduces it by at least a factor of ten. For short
        // domains even this upper bound fits both DNS size limits.
        if (count <= 7 && shortDomain)
            return true;

        int encoded = Punycode.EncodedLength(points);
        asciiBytes += encoded - label.Length;
        return encoded <= 63;
    }

    private static bool CheckContext(ReadOnlySpan<int> points, ReadOnlySpan<int> properties)
    {
        int count = points.Length;
        bool arabicDigits = false, extendedDigits = false;
        for (int i = 0; i < count; i++)
        {
            if ((properties[i] & 2048) == 0)
                continue;
            arabicDigits |= points[i] is >= 0x660 and <= 0x669;
            extendedDigits |= points[i] is >= 0x6F0 and <= 0x6F9;
            bool valid = points[i] switch
            {
                0xB7 => i > 0 && i + 1 < count && points[i - 1] == 'l' && points[i + 1] == 'l',
                0x375 => i + 1 < count && (properties[i + 1] & Script) == Greek,
                0x5F3 or 0x5F4 => i > 0 && (properties[i - 1] & Script) == Hebrew,
                0x30FB => HasJapanese(properties),
                0x200D => i > 0 && (properties[i - 1] & Virama) != 0,
                0x200C => ValidJoin(properties, i),
                _ => true
            };
            if (!valid)
                return false;
        }

        return !(arabicDigits && extendedDigits);
    }

    private static bool HasJapanese(ReadOnlySpan<int> properties)
    {
        foreach (int flags in properties)
            if ((flags & Script) == Japanese)
                return true;
        return false;
    }

    private static bool ValidJoin(ReadOnlySpan<int> flags, int i)
    {
        if (i > 0 && (flags[i - 1] & Virama) != 0)
            return true;
        int before = i - 1, after = i + 1;
        while (before >= 0 && (flags[before] & Joining) == Transparent)
            before--;
        while (after < flags.Length && (flags[after] & Joining) == Transparent)
            after++;
        return before >= 0 && after < flags.Length && (flags[before] & Joining) is Left or Dual &&
               (flags[after] & Joining) is Right or Dual;
    }
}
