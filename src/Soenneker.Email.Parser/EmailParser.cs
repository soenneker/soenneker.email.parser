using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Runtime.Intrinsics;
using System.Runtime.InteropServices;
using System.Numerics;

namespace Soenneker.Email.Parser;

/// <summary>
/// Parses one bare SMTP mailbox according to RFC 5321 and RFC 6531. Does not perform DNS lookups,
/// parse message headers or change the spelling of a local part.
/// </summary>
public static class EmailParser
{
    private static readonly SearchValues<char> Atom = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789!#$%&'*+-/=?^_\u0060{|}~.");

    /// <summary>Checks mailbox syntax and SMTP octet limits. International addresses are enabled by default.
    /// Enable <paramref name="allowTopLevelDomains"/> to permit a single DNS label.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsValid(ReadOnlySpan<char> email, bool allowInternational = true, bool allowTopLevelDomains = false) =>
        Validate(email, allowInternational, allowTopLevelDomains, out _, out _);

    /// <summary>Parses a mailbox into slices of the input. Invalid or empty input produces a default result.</summary>
    /// <param name="email">One mailbox without a display name, angle brackets, comments or surrounding whitespace.</param>
    /// <param name="address">A borrowed view of the mailbox on success.</param>
    /// <param name="allowInternational">Permit UTF-8 local parts and IDNA U-labels. ASCII A-labels are always supported.</param>
    /// <param name="allowTopLevelDomains">Allow a single DNS label, such as postmaster@dk.</param>
    public static bool TryParse(ReadOnlySpan<char> email, out EmailAddress address, bool allowInternational = true,
        bool allowTopLevelDomains = false)
    {
        if (!Validate(email, allowInternational, allowTopLevelDomains, out int at, out bool international))
        {
            address = default;
            return false;
        }

        address = new EmailAddress(email[..at], email[(at + 1)..], international);
        return true;
    }

    private static bool Validate(ReadOnlySpan<char> email, bool allowInternational, bool allowTopLevelDomains, out int at, out bool international)
    {
        at = 0;
        international = false;
        // A 256-octet SMTP path includes the surrounding angle brackets.
        if ((uint)(email.Length - 3) > 251)
            return false;

        if (Vector256.IsHardwareAccelerated && email.Length is >= 8 and <= 64 && email[0] != '"')
            return ShortMailbox(email, allowInternational, allowTopLevelDomains, out at, out international);

        bool quoted = email[0] == '"';
        at = quoted ? email.LastIndexOf('@') : email.IndexOf('@');
        if ((uint)(at - 1) >= 64 || at == email.Length - 1)
            return false;

        ReadOnlySpan<char> local = email[..at];
        ReadOnlySpan<char> domain = email[(at + 1)..];
        int bytes = at;
        if (quoted)
        {
            if (!Quoted(local, allowInternational, ref bytes))
                return false;
        }
        else
        {
            if (local[0] == '.' || local[^1] == '.' || local.IndexOf("..") >= 0)
                return false;
            int special = local.IndexOfAnyExcept(Atom);
            if (special >= 0 && (!allowInternational || !InternationalAtom(local[special..], ref bytes)))
                return false;
        }

        if (bytes > 64 || bytes + domain.Length + 1 > 254)
            return false;
        international = bytes != at;
        if (domain[0] == '[')
        {
            if (domain[^1] != ']' || !AddressLiteral.IsValid(domain[1..^1]))
                return false;
        }
        else if (!MailDomain.IsValid(domain, allowInternational, allowTopLevelDomains, bytes, ref international))
            return false;

        return true;
    }

    // Each block contains 8 to 32 code units. Both loads stay in the span,
    // and overlapping lanes map to the same bit in each result.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Classify(ReadOnlySpan<ushort> block, out uint separators, out uint dots, out uint ordinary, out uint punctuation)
    {
        ref ushort source = ref MemoryMarshal.GetReference(block);
        int length = block.Length;
        int shift;
        Vector256<ushort> first, last;
        if (length < 16)
        {
            shift = length - 8;
            first = Vector128.LoadUnsafe(ref source).ToVector256();
            last = Vector128.LoadUnsafe(ref source, (nuint)shift).ToVector256();
        }
        else
        {
            shift = length - 16;
            first = Vector256.LoadUnsafe(ref source);
            last = Vector256.LoadUnsafe(ref source, (nuint)shift);
        }

        separators = Mask(first, '@') | (Mask(last, '@') << shift);
        dots = Mask(first, '.') | (Mask(last, '.') << shift);
        ordinary = Alphanumeric(first) | (Alphanumeric(last) << shift);
        punctuation = LocalPunctuation(first) | (LocalPunctuation(last) << shift);
    }

    private static bool ShortMailbox(ReadOnlySpan<char> email, bool allowInternational, bool single, out int at, out bool international)
    {
        international = false;
        ReadOnlySpan<ushort> units = MemoryMarshal.Cast<char, ushort>(email);
        Classify(units[..Math.Min(32, units.Length)], out uint atLow, out uint dotLow, out uint normalLow, out uint punctLow);
        ulong separators = atLow, dots = dotLow, ordinary = normalLow, punctuation = punctLow;
        if (email.Length > 32)
        {
            int offset = email.Length - 32;
            Classify(units[offset..], out uint atHigh, out uint dotHigh, out uint normalHigh, out uint punctHigh);
            separators |= (ulong)atHigh << offset;
            dots |= (ulong)dotHigh << offset;
            ordinary |= (ulong)normalHigh << offset;
            punctuation |= (ulong)punctHigh << offset;
        }

        // One bit per UTF-16 code unit. Require exactly one @ before
        // assigning punctuation and dot rules to the two sides.
        at = BitOperations.TrailingZeroCount(separators);
        if (!BitOperations.IsPow2(separators) || at == 0 || at == email.Length - 1)
            return false;

        // Bits above @ belong to the domain. Dots cannot be adjacent,
        // at an endpoint or immediately before or after the delimiter.
        ulong domain = ~(separators | (separators - 1));
        ulong edges = 1UL | (1UL << (email.Length - 1)) | (separators << 1) | (separators >> 1);
        if ((dots & (edges | (dots << 1))) != 0)
            return false;

        // Domain punctuation needs additional checks, even when valid in a local part.
        ulong unusual = (ulong.MaxValue >> (64 - email.Length)) & ~(ordinary | dots | separators | (punctuation & ~domain));
        int bytes = at;
        if ((unusual & ~domain) != 0)
        {
            // Dots have already been checked. Only scan from the first
            // non-basic local character, including less common ASCII atoms.
            if (!InternationalAtom(email[BitOperations.TrailingZeroCount(unusual)..at], ref bytes) ||
                (bytes != at && !allowInternational) || bytes > 64)
                return false;
            international = bytes != at;
        }

        ulong special = unusual & domain;
        if (special == 0)
            return single || (domain & dots) != 0;

        // One internal hyphen cannot form an xn-- prefix. The entire host fits
        // within 62 characters here, so every label is within the DNS limit.
        if (BitOperations.IsPow2(special) && email[BitOperations.TrailingZeroCount(special)] == '-')
        {
            ulong boundaries = edges | (dots << 1) | (dots >> 1);
            return (special & boundaries) == 0 && (single || (domain & dots) != 0);
        }

        ReadOnlySpan<char> host = email[(at + 1)..];
        if (host[0] == '[')
            return host[^1] == ']' && AddressLiteral.IsValid(host[1..^1]);
        return MailDomain.CheckLabels(host, allowInternational, single, bytes, ref international);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Mask(Vector256<ushort> value, char c) =>
        Vector256.Equals(value, Vector256.Create((ushort)c)).ExtractMostSignificantBits();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Alphanumeric(Vector256<ushort> value)
    {
        var letters = (value | Vector256.Create((ushort)32)) - Vector256.Create((ushort)'a');
        var digits = value - Vector256.Create((ushort)'0');
        return (Vector256.LessThan(letters, Vector256.Create((ushort)26)) |
                Vector256.LessThan(digits, Vector256.Create((ushort)10))).ExtractMostSignificantBits();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint LocalPunctuation(Vector256<ushort> value) =>
        (Vector256.Equals(value, Vector256.Create((ushort)'+')) | Vector256.Equals(value, Vector256.Create((ushort)'-')) |
         Vector256.Equals(value, Vector256.Create((ushort)'_'))).ExtractMostSignificantBits();

    private static bool InternationalAtom(ReadOnlySpan<char> text, ref int bytes)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsAscii(text[i]))
            {
                if (!Atom.Contains(text[i]))
                    return false;
            }
            else if (!Scalar(text, ref i, ref bytes))
                return false;
        }
        return true;
    }

    private static bool Quoted(ReadOnlySpan<char> text, bool allowInternational, ref int bytes)
    {
        if (text.Length < 2 || text[^1] != '"')
            return false;
        for (int i = 1; i < text.Length - 1; i++)
        {
            char c = text[i];
            if (c == '\\')
            {
                // RFC 6531 extends qtextSMTP but quoted-pairSMTP stays printable ASCII.
                if (++i == text.Length - 1 || text[i] is < ' ' or > '~')
                    return false;
            }
            else if (c is '"' or < ' ' or '\x7f')
                return false;
            else if (!char.IsAscii(c) && (!allowInternational || !Scalar(text, ref i, ref bytes)))
                return false;
        }
        return true;
    }

    private static bool Scalar(ReadOnlySpan<char> text, ref int index, ref int bytes)
    {
        if (Rune.DecodeFromUtf16(text[index..], out Rune rune, out int count) != OperationStatus.Done)
            return false;
        index += count - 1;
        bytes += rune.Utf8SequenceLength - count;
        return true;
    }
}
