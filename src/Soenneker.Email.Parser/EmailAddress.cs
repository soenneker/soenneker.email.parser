using System;

namespace Soenneker.Email.Parser;

/// <summary>A borrowed, case-preserving view of a parsed SMTP mailbox. Keep the input unchanged while using it.</summary>
public readonly ref struct EmailAddress
{
    internal EmailAddress(ReadOnlySpan<char> local, ReadOnlySpan<char> domain, bool international)
    {
        LocalPart = local;
        Domain = domain;
        RequiresSmtpUtf8 = international;
    }

    /// <summary>The local part as supplied, including any surrounding quotes and escapes.</summary>
    public ReadOnlySpan<char> LocalPart { get; }

    /// <summary>The original domain, including brackets for an address literal.</summary>
    public ReadOnlySpan<char> Domain { get; } 

    /// <summary>The last DNS label, or an empty span for address literals.</summary>
    public ReadOnlySpan<char> TopLevelDomain => IsAddressLiteral ? default : Domain[(Domain.LastIndexOf('.') + 1)..];

    /// <summary>Whether the domain is a bracketed SMTP address literal.</summary>
    public bool IsAddressLiteral => Domain.Length != 0 && Domain[0] == '[';

    /// <summary>Whether sending this exact spelling requires SMTPUTF8.</summary>
    public bool RequiresSmtpUtf8 { get; }
}
