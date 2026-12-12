using System;
using System.Numerics;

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
            output[j] = input[j] | 32; // LDH bytes only; digits and hyphens already have bit 5 set.

        int n = 128, i = 0, bias = 72, pos = delimiter + 1;
        while (pos < input.Length)
        {
            int previous = i;
            long weight = 1;
            for (int k = 36; ; k += 36)
            {
                if (pos == input.Length)
                    return 0;
                char c = input[pos++];
                int digit = char.IsAsciiDigit(c) ? c - '0' + 26 : (c | 32) - 'a';
                long next = i + digit * weight;
                if ((uint)digit >= 36 || next > int.MaxValue)
                    return 0;
                i = (int)next;
                int threshold = Math.Clamp(k - bias, 1, 26);
                if (digit < threshold)
                    break;
                weight *= 36 - threshold;
                if (weight > int.MaxValue)
                    return 0;
            }

            count++;
            (int step, int slot) = Math.DivRem(i, count);
            if (step > 0x10FFFF - n)
                return 0;
            if (pos < input.Length)
                bias = Adapt(i - previous, count, previous == 0);
            n += step;
            i = slot;
            if (n is >= 0xD800 and <= 0xDFFF)
                return 0;
            if (i < count - 1)
                output[i..(count - 1)].CopyTo(output[(i + 1)..]);
            output[i++] = n;
        }
        return count;
    }

    internal static int EncodedLength(ReadOnlySpan<int> points)
    {
        // Sort non-basic scalars by (value, original position). A 63-octet
        // label fits in one bitset, so rank gives the insertion position
        // without rescanning every scalar for each distinct code point.
        Span<int> order = stackalloc int[63];
        int count = 0;
        ulong seen = 0;
        for (int i = 0; i < points.Length; i++)
        {
            if (points[i] < 128)
                seen |= 1UL << i;
            else
                order[count++] = (points[i] << 6) | i;
        }
        order = order[..count];
        order.Sort();

        int basic = points.Length - count;
        int length = 4 + basic + (basic > 0 ? 1 : 0);
        int n = 128, bias = 72, cursor = 0;
        for (int i = 0; i < count; i++)
        {
            int current = order[i] >> 6;
            ulong bit = 1UL << (order[i] & 63);
            int slot = BitOperations.PopCount(seen & (bit - 1));
            int size = basic + i + 1;
            int delta = (current - n) * size + slot - cursor;
            // Count digits by increasing the next threshold in delta
            // units, avoiding integer division for every output digit.
            int threshold = Math.Clamp(36 - bias, 1, 26);
            long limit = threshold, weight = 1;
            length++;
            for (int k = 72; delta >= limit; k += 36)
            {
                length++;
                weight *= 36 - threshold;
                threshold = Math.Clamp(k - bias, 1, 26);
                limit += weight * threshold;
            }
            if (length > 63)
                return length;
            if (i + 1 < count)
                bias = Adapt(delta, size, i == 0);
            cursor = slot + 1;
            n = current;
            seen |= bit;
        }
        return length;
    }

    private static int Adapt(int delta, int count, bool first)
    {
        delta /= first ? 700 : 2;
        if (delta >= count)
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
