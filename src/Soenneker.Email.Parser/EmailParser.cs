using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;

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
        TryParse(email, out _, allowInternational, allowTopLevelDomains);

    /// <summary>Parses a mailbox into slices of the input. Invalid or empty input produces a default result.</summary>
    /// <param name="email">One mailbox without a display name, angle brackets, comments or surrounding whitespace.</param>
    /// <param name="address">A borrowed view of the mailbox on success.</param>
    /// <param name="allowInternational">Permit UTF-8 local parts and IDNA U-labels. ASCII A-labels are always supported.</param>
    /// <param name="allowTopLevelDomains">Allow a single DNS label, such as postmaster@dk.</param>
    public static bool TryParse(ReadOnlySpan<char> email, out EmailAddress address, bool allowInternational = true,
        bool allowTopLevelDomains = false)
    {
        address = default;
        // A 256-octet SMTP path includes the surrounding angle brackets.
        if ((uint)(email.Length - 3) > 251)
            return false;

        bool quoted = email[0] == '"';
        int at = quoted ? email.LastIndexOf('@') : email.IndexOf('@');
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
        bool international = bytes != at;
        if (domain[0] == '[')
        {
            if (domain[^1] != ']' || !AddressLiteral.IsValid(domain[1..^1]))
                return false;
        }
        else if (!MailDomain.IsValid(domain, allowInternational, allowTopLevelDomains, bytes, ref international))
            return false;

        address = new EmailAddress(local, domain, international);
        return true;
    }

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
