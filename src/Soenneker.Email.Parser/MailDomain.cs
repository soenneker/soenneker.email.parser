using System;
using System.Buffers;

namespace Soenneker.Email.Parser;

internal static class MailDomain
{
    private static readonly SearchValues<char> Ldh = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-");

    private static readonly SearchValues<char> Simple = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.");

    internal static bool IsValid(ReadOnlySpan<char> domain, bool allowInternational, bool allowSingle, int localBytes, ref bool international)
    {
        if (domain.Length <= 63 && !domain.ContainsAnyExcept(Simple))
            return domain[0] != '.' && domain[^1] != '.' && (allowSingle || domain.Contains('.')) && domain.IndexOf("..") < 0;
        return CheckLabels(domain, allowInternational, allowSingle, localBytes, ref international);
    }

    internal static bool CheckLabels(ReadOnlySpan<char> domain, bool allowInternational, bool allowSingle, int localBytes, ref bool international)
    {
        int asciiBytes = domain.Length;
        int wireBytes = domain.Length + localBytes + 1;
        bool rtl = false, bidiViolation = false;
        ReadOnlySpan<char> remaining = domain;
        while (true)
        {
            int end = remaining.IndexOf('.');
            if (end < 0 && remaining.Length == domain.Length && !allowSingle)
                return false;
            ReadOnlySpan<char> label = end < 0 ? remaining : remaining[..end];
            if (label.IsEmpty || label[0] == '-' || label[^1] == '-')
                return false;

            bool ace = label.Length >= 4 && label[2] == '-' && label[3] == '-' &&
                       (label[0] | 32) == 'x' && (label[1] | 32) == 'n';
            int other = label.IndexOfAnyExcept(Ldh);
            if (other < 0)
            {
                if (label.Length > 63)
                    return false;
                if (ace)
                {
                    if (!Idna.CheckLabel(label, true, false, ref asciiBytes, ref wireBytes, ref rtl, ref bidiViolation))
                        return false;
                }
                else
                    bidiViolation |= char.IsAsciiDigit(label[0]);
            }
            else
            {
                if (!allowInternational || ace || char.IsAscii(label[other]))
                    return false;
                international = true;
                if (!(domain.Length <= 30 && Idna.IsSimpleLabel(label, ref rtl)) &&
                    !Idna.CheckLabel(label, false, domain.Length <= 30, ref asciiBytes, ref wireBytes, ref rtl, ref bidiViolation))
                    return false;
            }

            if (end < 0)
                break;
            remaining = remaining[(end + 1)..];
        }

        return asciiBytes <= 253 && wireBytes <= 254 && !(rtl && bidiViolation);
    }
}
