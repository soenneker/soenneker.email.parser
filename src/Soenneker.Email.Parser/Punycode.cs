using System;

namespace Soenneker.Email.Parser;

// RFC 3492 with fixed DNS-label bounds. Decoding checks overflow before
// multiplication. Encoding only needs to count bytes for the 63-octet limit.
internal static class Punycode
{
    internal static int Decode(ReadOnlySpan<char> input, Span<int> output)
    {
        int delimiter = input.LastIndexOf('-');
        if (delimiter == 0 || delimiter == input.Length - 1)
            return 0;

        int count = Math.Max(0, delimiter);
        for (int j = 0; j < count; j++)
            output[j] = char.ToLowerInvariant(input[j]);

        int n = 128, i = 0, bias = 72, pos = delimiter + 1;
        while (pos < input.Length)
        {
            int previous = i;
            int weight = 1;
            for (int k = 36; ; k += 36)
            {
                if (pos == input.Length)
                    return 0;
                char c = input[pos++];
                int digit = char.IsAsciiDigit(c) ? c - '0' + 26 : (c | 32) - 'a';
                if ((uint)digit >= 36 || digit > (int.MaxValue - i) / weight)
                    return 0;
                i += digit * weight;
                int threshold = Math.Clamp(k - bias, 1, 26);
                if (digit < threshold)
                    break;
                if (weight > int.MaxValue / (36 - threshold))
                    return 0;
                weight *= 36 - threshold;
            }

            count++;
            if (i / count > 0x10FFFF - n)
                return 0;
            bias = Adapt(i - previous, count, previous == 0);
            n += i / count;
            i %= count;
            if (n is >= 0xD800 and <= 0xDFFF)
                return 0;
            output[i..(count - 1)].CopyTo(output[(i + 1)..]);
            output[i++] = n;
        }
        return count;
    }

    internal static int EncodedLength(ReadOnlySpan<int> points)
    {
        int basic = 0;
        foreach (int point in points)
            if (point < 128)
                basic++;

        int length = 4 + basic + (basic > 0 ? 1 : 0);
        int handled = basic, n = 128, delta = 0, bias = 72;
        while (handled < points.Length && length <= 63)
        {
            int next = int.MaxValue;
            foreach (int point in points)
                if (point >= n && point < next)
                    next = point;

            delta += (next - n) * (handled + 1);
            n = next;
            foreach (int point in points)
            {
                if (point < n)
                    delta++;
                if (point != n)
                    continue;

                int q = delta;
                for (int k = 36; ; k += 36)
                {
                    length++;
                    int threshold = Math.Clamp(k - bias, 1, 26);
                    if (q < threshold)
                        break;
                    q = (q - threshold) / (36 - threshold);
                }
                bias = Adapt(delta, handled + 1, handled == basic);
                delta = 0;
                handled++;
            }
            delta++;
            n++;
        }
        return length;
    }

    private static int Adapt(int delta, int count, bool first)
    {
        delta /= first ? 700 : 2;
        delta += delta / count;
        int k = 0;
        while (delta > 455)
        {
            delta /= 35;
            k += 36;
        }
        return k + 36 * delta / (delta + 38);
    }
}
