using System;
using System.Runtime.CompilerServices;

namespace Soenneker.Email.Parser;

// Unicode 18 NFC for IDNA-eligible scalars. The generated data excludes
// singleton NFC failures and conjoining Hangul Jamo from valid labels.
internal static class Canonical
{
    private const int Mask = 0x1FFFFF;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Properties(int cp)
    {
        int page = UnicodeData.Pages[cp >> 8];
        return UnicodeData.Properties[UnicodeData.Offsets[(page << 8) | (cp & 255)]];
    }

    internal static bool IsNfc(ReadOnlySpan<int> input, ReadOnlySpan<int> properties)
    {
        // NFC_QC=Yes for every scalar and ordered combining classes prove NFC.
        int previousClass = 0;
        foreach (int flags in properties)
        {
            int current = flags >> 13;
            if (current != 0 && previousClass > current)
                return false;
            if ((flags & 4096) != 0)
                return CheckComposition(input);
            previousClass = current;
        }
        return true;
    }

    private static bool CheckComposition(ReadOnlySpan<int> input)
    {
        // Canonically decompose and order non-starters. The data generator
        // verifies the maximum four-scalar expansion for this Unicode version.
        Span<int> buffer = stackalloc int[input.Length * 4];
        int length = 0;
        foreach (int cp in input)
            Expand(cp, buffer, ref length);

        int starter = -1, previous = 0, written = 0;
        for (int i = 0; i < length; i++)
        {
            int cp = buffer[i];
            int combining = Properties(cp) >> 13;
            if (starter >= 0 && (previous == 0 || previous < combining))
            {
                ulong pair = ((ulong)buffer[starter] << 21) | (uint)cp;
                ulong match = Find(UnicodeData.Compositions, pair, 21);
                if (match != 0)
                {
                    buffer[starter] = (int)(match & Mask);
                    continue;
                }
            }
            if (combining == 0)
                starter = written;
            previous = combining;
            buffer[written++] = cp;
        }
        return buffer[..written].SequenceEqual(input);
    }

    private static void Expand(int cp, Span<int> buffer, ref int length)
    {
        ulong pair = Find(UnicodeData.Decompositions, (uint)cp, 42);
        if (pair != 0)
        {
            Expand((int)((pair >> 21) & Mask), buffer, ref length);
            Expand((int)(pair & Mask), buffer, ref length);
            return;
        }

        int pos = length++;
        int combining = Properties(cp) >> 13;
        while (combining != 0 && pos > 0 && (Properties(buffer[pos - 1]) >> 13) > combining)
        {
            buffer[pos] = buffer[pos - 1];
            pos--;
        }
        buffer[pos] = cp;
    }

    private static ulong Find(ReadOnlySpan<ulong> table, ulong key, int shift)
    {
        int low = 0, high = table.Length - 1;
        while (low <= high)
        {
            int mid = (low + high) >>> 1;
            ulong current = table[mid] >> shift;
            if (current == key)
                return table[mid];
            if (current < key)
                low = mid + 1;
            else
                high = mid - 1;
        }
        return 0;
    }
}
