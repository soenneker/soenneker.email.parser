using System;
using System.Buffers;

namespace Soenneker.Email.Parser;

internal static class MailDomain
{
    private static readonly SearchValues<char> Ldh = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-");

    internal static bool IsValid(ReadOnlySpan<char> domain, bool allowInternational, bool allowSingle, int localBytes, ref bool international)
    {
        if (!allowSingle && !domain.Contains('.'))
            return false;

        int asciiBytes = domain.Length;
        int wireBytes = domain.Length + localBytes + 1;
        bool rtl = false, bidiViolation = false;
        foreach (Range range in domain.Split('.'))
        {
            ReadOnlySpan<char> label = domain[range];
            if (label.IsEmpty || label[0] == '-' || label[^1] == '-')
                return false;

            bool ace = label.Length >= 4 && label[2] == '-' && label[3] == '-' &&
                       (label[0] | 32) == 'x' && (label[1] | 32) == 'n';
            int other = label.IndexOfAnyExcept(Ldh);
            if (other < 0)
            {
                if (label.Length > 63)
                    return false;
                if (!ace)
                {
                    bidiViolation |= char.IsAsciiDigit(label[0]);
                    continue;
                }
            }
            else
            {
                if (!allowInternational || ace || char.IsAscii(label[other]))
                    return false;
                international = true;
                if (domain.Length <= 30 && Idna.IsSimpleLabel(label, ref rtl))
                    continue;
            }

            if (!Idna.CheckLabel(label, ace, domain.Length <= 30, ref asciiBytes, ref wireBytes, ref rtl, ref bidiViolation))
                return false;
        }

        return asciiBytes <= 253 && wireBytes <= 254 && !(rtl && bidiViolation);
    }
}
