using System;

namespace Soenneker.Email.Parser.Tests;

public sealed class EmailParserTests
{
    [Test]
    public void Preserves_borrowed_mailbox_parts()
    {
        const string value = "  \"É@x\\\"\"@例子.公司  ";
        if (!EmailParser.TryParse(value.AsSpan(2, value.Length - 4), out EmailAddress address)
            || !address.LocalPart.SequenceEqual("\"É@x\\\"\"") || !address.Domain.SequenceEqual("例子.公司")
            || !address.TopLevelDomain.SequenceEqual("公司") || !address.RequiresSmtpUtf8 || address.IsAddressLiteral)
            throw new Exception("Mailbox slices or SMTPUTF8 requirement were incorrect.");

        if (!EmailParser.TryParse("user@[IPv6:::1]", out address) || address.RequiresSmtpUtf8 ||
            !address.IsAddressLiteral || !address.TopLevelDomain.IsEmpty)
            throw new Exception("Incorrect address literal.");

        if (EmailParser.TryParse("broken", out address) || !address.LocalPart.IsEmpty || !address.Domain.IsEmpty)
            throw new Exception("Failure must clear the result.");
    }

    [Test]
    public void Supports_dot_strings_quoted_strings_and_SMTPUTF8()
    {
        Valid("simple@example.com", "a!#$%&'*+-/=?^_\u0060{|}~@1-a.example", "user+filter@sub.example.com",
            "\"\"@example.com", "\"a b@c\"@test.net", "\"a\\\"b\\\\c\"@example.org", "\"你好 🌍\"@example.org",
            "δοκιμή@παράδειγμα.δοκιμή", "用户@例子.公司", "अजय@डाटा.भारत", "我買@屋企.香港", "甲斐@黒川.日本",
            "مستخدم@مثال.إختبار", "почта@пример.рф", "u\u0301ser@example.com", "🌍@example.com",
            "faß@faß.de", "a@xn--fa-hia.de", "a@XN--BCHER-KVA.DE");
        Invalid("", "x", "@example.org", "a@", ".a@x.org", "a..b@x.org", "a.@x.org", "a@@x.org",
            "name <a@x.org>", "a(comment)@x.org", " a@x.org", "a@x.org ", "a@-x.org", "a@x-.org", "a@x..org",
            "a@.x.org", "a@x.org.", "a@x_y.org", "a b@x.org", "a\r\n@x.org", "\"x\\\"@x.org",
            "\"a\\é\"@x.org", "\"\t\"@x.org", "a\uD800@x.org", "a\uDC00@x.org", "a@x\uD800.org", "a@é_.org",
            "a@x.org\0", "a@x.org\n", "a@b.org@c.net");
    }

    [Test]
    public void Options_are_independent()
    {
        Invalid("postmaster@dk", "a@例子");
        if (!EmailParser.IsValid("postmaster@dk", allowTopLevelDomains: true) ||
            !EmailParser.IsValid("a@例子", allowTopLevelDomains: true) ||
            EmailParser.IsValid("测试@example.org", allowInternational: false) ||
            EmailParser.IsValid("a@例子.中国", allowInternational: false) ||
            EmailParser.IsValid("\"测试\"@example.org", allowInternational: false) ||
            !EmailParser.IsValid("a@xn--bcher-kva.de", allowInternational: false))
            throw new Exception("Unexpected mailbox option behavior.");
    }

    [Test]
    public void Enforces_octet_limits_after_UTF8_and_Punycode_encoding()
    {
        string local = new('a', 64);
        string label = new('b', 63);
        string domain = label + "." + label + "." + new string('c', 61);
        string emojis = string.Concat(System.Linq.Enumerable.Repeat("🌍", 16));
        Valid(local + "@" + domain, emojis + "@example.com", new string('é', 32) + "@x.org",
            "x@" + new string('é', 57) + ".com", "\"" + new string('a', 62) + "\"@x.org");
        Invalid(local + "a@example.org", local + "@" + domain + "a", emojis + "a@x.org",
            new string('é', 33) + "@x.org", "a@" + label + "z.org", "a@" + new string('é', 58) + ".org",
            "a@" + string.Join(".", System.Linq.Enumerable.Repeat("例", 34)),
            "a@" + string.Join(".", System.Linq.Enumerable.Repeat(new string('例', 20), 5)));
    }

    [Test]
    public void Enforces_IDNA_context_directionality_and_normalization()
    {
        Valid("a@l·l.cat", "a@カ・ナ.jp", "a@͵α.gr", "x@א׳.il", "x@क्‍ष.in", "x@نامه‌ای.ir",
            "x@bücher.de", "x@각.한국", "a@a\u0338.com", "a@é\u0301.fr");
        Invalid("a@😀.example", "a@a·b.cat", "x@・.jp", "x@abc・abc.jp", "x@͵a.gr", "x@a׳.il",
            "a@a\u200Cb.org", "a@a\u200Db.org", "a@אa.org", "a@1.مثال", "x@مثال١۲.org",
            "a@bu\u0308cher.de", "a@\u0301x.org", "a@ab--例.org", "a@xn--a.org", "a@xn--.org",
            "x@xn--e28h.org", "x@xn--" + new string('9', 55) + ".org", "a@例。中国.org",
            "x@é\u0323.fr", "x@a\u0315\u0300.com", "a@x\u00ady.com", "x@Dž.com", "x@aمثال.com", "x@a.مثال.1");
    }

    [Test]
    public void Validates_address_literals_without_permissive_IP_shortcuts()
    {
        Valid("a@[0.0.0.0]", "a@[255.001.2.3]", "a@[IPv6:::1]", "a@[ipv6:2001:db8::1]",
            "a@[IPv6:1:2:3:4:5:6:7:8]", "a@[IPv6:::ffff:192.0.2.1]");
        Invalid("a@[]", "a@[127.1]", "a@[256.1.1.1]", "a@[0x7f.0.0.1]", "a@[IPv6:1:2:3:4:5:6:7]",
            "a@[IPv6:1:2:3:4:5:6:7:8:9]", "a@[IPv6:1::2::3]", "a@[IPv6:fe80::1%2]", "a@[::1]",
            "a@[IPv6:1.2.3.4::]", "a@[IPv6:::ffff:192.0.2.999]", "a@[example:foo]");
    }

    [Test]
    public void Invalid_IP_and_IDN_inputs_do_not_throw()
    {
        var random = new Random(6531);
        const string alphabet = "abcXYZ-0.19:@[]é字\uD800\uDC00\0\u200C";
        Span<char> input = stackalloc char[256];
        for (int trial = 0; trial < 5000; trial++)
        {
            int size = random.Next(7, input.Length);
            "x@xn--".AsSpan().CopyTo(input);
            for (int i = 6; i < size; i++)
                input[i] = alphabet[random.Next(alphabet.Length)];
            EmailParser.TryParse(input[..size], out _, allowTopLevelDomains: true);
            "x@[IPv6:".AsSpan().CopyTo(input);
            input[size - 1] = ']';
            EmailParser.TryParse(input[..size], out _);
        }
    }

    private static void Valid(params string[] values) => Check(true, values);
    private static void Invalid(params string[] values) => Check(false, values);

    private static void Check(bool expected, string[] values)
    {
        foreach (string value in values)
            if (EmailParser.IsValid(value) != expected)
                throw new Exception($"Unexpected result for {value}, expected {expected}.");
    }
}
