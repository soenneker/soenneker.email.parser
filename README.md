[![](https://img.shields.io/nuget/v/soenneker.email.parser.svg?style=for-the-badge)](https://www.nuget.org/packages/soenneker.email.parser/)
[![](https://img.shields.io/github/actions/workflow/status/soenneker/soenneker.email.parser/build-and-test.yml?style=for-the-badge)](https://github.com/soenneker/soenneker.email.parser/actions/workflows/build-and-test.yml)
[![](https://img.shields.io/nuget/dt/soenneker.email.parser.svg?style=for-the-badge)](https://www.nuget.org/packages/soenneker.email.parser/)
[![](https://img.shields.io/github/actions/workflow/status/soenneker/soenneker.email.parser/codeql.yml?style=for-the-badge)](https://github.com/soenneker/soenneker.email.parser/actions/workflows/codeql.yml)

# ![](https://user-images.githubusercontent.com/4441470/224455560-91ed3ee7-f510-4041-a8d2-3fc093025112.png) Soenneker.Email.Parser
### A high-performance span-based email address parser and validator for .NET with international SMTPUTF8 support

## Installation

```
dotnet add package Soenneker.Email.Parser
```

## Parse a mailbox

```csharp
using Soenneker.Email.Parser;

if (EmailParser.TryParse("δοκιμή@παράδειγμα.δοκιμή", out var address))
{
    ReadOnlySpan<char> local = address.LocalPart;
    ReadOnlySpan<char> domain = address.Domain;
    ReadOnlySpan<char> lastLabel = address.TopLevelDomain;
    bool needsSmtpUtf8 = address.RequiresSmtpUtf8;
}

bool valid = EmailParser.IsValid("user+tag@example.com");
bool asciiOnly = EmailParser.IsValid("user@example.com", allowInternational: false);
bool singleLabel = EmailParser.IsValid("postmaster@dk", allowTopLevelDomains: true);
```

Both methods accept a string or a `ReadOnlySpan<char>`. Empty input returns false. The result is a borrowed `readonly ref struct`. It preserves spelling, quotes and escapes. Copy any part you need to retain beyond the input lifetime. `TopLevelDomain` is the last label and is empty for address literals.

## Validation scope

This library parses one bare [SMTP mailbox](https://www.rfc-editor.org/rfc/rfc5321#section-4.1.2) with the [SMTPUTF8 extensions](https://www.rfc-editor.org/rfc/rfc6531#section-3.3). It accepts dot strings, quoted local parts, international local parts, DNS names, IPv4 literals and tagged IPv6 literals. It enforces a 64-octet local part and a 254-octet mailbox inside the SMTP path. Single-label names require explicit opt-in. International input is enabled by default. ASCII Punycode remains available in ASCII-only mode.

Unicode domain labels must be valid [IDNA2008](https://www.rfc-editor.org/rfc/rfc5891) U-labels in NFC. The parser checks A-labels, encoded DNS lengths, [contextual rules](https://www.rfc-editor.org/rfc/rfc5892#appendix-A) and [bidirectional text](https://www.rfc-editor.org/rfc/rfc5893). Supply canonical U-labels directly. The parser does not perform browser-style mappings or normalize mailbox names. For example, a decomposed accent in the local part is preserved, while a decomposed domain that requires NFC composition is rejected.

Display names, comments, angle brackets, address lists and folded headers belong to a message-header parser. Syntax validation does not establish deliverability, DNS existence, sender identity or whether a server supports SMTPUTF8.

## Benchmarks

```sh
dotnet run -c Release --project benchmarks/Soenneker.Email.Parser.Benchmarks
```

The benchmark compares warmed `IsValid` calls to `EmailValidation` 1.4.0 with international input enabled and single-label names disabled. It checks agreement on each timed input and alternates measurement order. The implementations differ outside those sets. For instance, the parser rejects emoji domain labels and enforces local-part limits in UTF-8 bytes.

## Unicode data

The runtime library has no package dependencies. To regenerate its tables, install `unicodedata2==18.0.0` in a Python environment and run `python tools/unicode.py <ucd-directory>` with an extracted [Unicode 18 character database](https://www.unicode.org/Public/18.0.0/ucd/). The data license is included in `UNICODE-LICENSE.txt`.
