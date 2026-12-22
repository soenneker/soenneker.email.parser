using System;

namespace Soenneker.Email.Parser.Tests;

public sealed class ParserBoundaryTests
{
    [Test]
    public void Separator_and_character_checks_cover_each_vector_boundary()
    {
        // Pass a slice with invalid neighbors to catch accidental reads outside the input.
        Span<char> storage = stackalloc char[74];
        for (int length = 5; length <= 68; length++)
        {
            storage.Fill('@');
            Span<char> text = storage.Slice(2, length);
            for (int at = 1; at <= length - 4; at++)
            {
                text.Fill('a');
                text[at] = '@';
                text[^2] = '.';
                if (length - at - 3 > 63)
                {
                    Reject(text);
                    continue;
                }
                if (!EmailParser.TryParse(text, out EmailAddress parsed) ||
                    !parsed.LocalPart.SequenceEqual(text[..at]) || !parsed.Domain.SequenceEqual(text[(at + 1)..]) ||
                    parsed.RequiresSmtpUtf8)
                    throw new Exception($"Incorrect slices at length {length}, separator {at}.");

                for (int i = 0; i < length; i++)
                {
                    if (i == at || i == length - 2)
                        continue;
                    text[i] = '@';
                    Reject(text);
                    text[i] = '\uD800';
                    Reject(text);
                    text[i] = '\u0141'; // Low byte matches ASCII 'A'.
                    if (EmailParser.IsValid(text, allowInternational: false))
                        throw new Exception("Non-ASCII character accepted in ASCII-only mode.");
                    text[i] = '+';
                    if (EmailParser.IsValid(text) != (i < at))
                        throw new Exception("Plus is only permitted before the separator.");
                    text[i] = '.';
                    bool interior = i > 0 && i < length - 3 && i != at - 1 && i != at + 1;
                    if (EmailParser.IsValid(text) != interior)
                        throw new Exception($"Incorrect dot handling at {i}, length {length}, separator {at}.");
                    text[i] = 'a';
                }
            }
        }
    }

    [Test]
    public void Mixed_syntax_keeps_byte_limits_and_international_options()
    {
        string atLimit = new string('例', 21) + "a@example.io";
        if (!EmailParser.TryParse(atLimit, out EmailAddress value) || !value.RequiresSmtpUtf8)
            throw new Exception("Expected a 64-octet local part.");
        Reject("a" + atLimit);
        Reject("a@a--.example");
        Reject("a@abc-1234567890_é.com");
        Reject("x@abc-1234567890Aé.com");
        Reject("user@ab--cdefghijklmé.com");
        Reject("a@x..z");
        Reject("a@[IPv6:1:2:3:4:5:6:7::8]");
        Reject("a@[IPv6:1:2:3:4:5:6:7:]");
        Reject("a@[IPv6:::ffff:1.2.3.]");
        if (!EmailParser.IsValid("a@[IPv6:::]") || !EmailParser.IsValid("a@[IPv6:1:2:3:4:5:6:7::]"))
            throw new Exception("Valid compressed IPv6 literal rejected.");

        foreach (string local in new[] { "a$b", "a/b", "a=b", "a?b", "a^b", "a'b", "a|b" })
            if (!EmailParser.IsValid(local + "@example.com", allowInternational: false))
                throw new Exception($"ASCII punctuation rejected in {local}.");
    }

    [Test]
    public void Repeated_mixed_scalars_cross_the_encoded_label_limit()
    {
        // Independently encoded with Python's Punycode codec, including the xn-- prefix.
        string label = string.Concat(System.Linq.Enumerable.Repeat("éa例", 17));
        if (!EmailParser.IsValid("a@" + label[..50] + ".com"))
            throw new Exception("63-octet A-label rejected.");
        Reject("a@" + label + ".com");
    }

    private static void Reject(ReadOnlySpan<char> text)
    {
        if (EmailParser.IsValid(text))
            throw new Exception($"Unexpectedly accepted {text}.");
    }

    [Test]
    public void Domain_hyphens_must_be_inside_a_label()
    {
        if (!EmailParser.IsValid("user@my-company.org") ||
            !EmailParser.IsValid("a-b@example.co-uk") ||
            !EmailParser.IsValid("user@my-company", allowTopLevelDomains: true) ||
            EmailParser.IsValid("user@my-company") ||
            EmailParser.IsValid("user@-example.org") ||
            EmailParser.IsValid("user@example-.org") ||
            EmailParser.IsValid("user@example.-org") ||
            EmailParser.IsValid("user@example.org-"))
            throw new Exception("Incorrect hyphen boundary.");
    }
}
