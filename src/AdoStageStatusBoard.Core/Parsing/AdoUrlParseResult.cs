using System.Diagnostics.CodeAnalysis;
using AdoStageStatusBoard.Core.Models;

namespace AdoStageStatusBoard.Core.Parsing;

/// <summary>Outcome of parsing one user-supplied URL: either a reference or a reason it was rejected.</summary>
public sealed record AdoUrlParseResult
{
    private AdoUrlParseResult(string input, AdoReference? reference, string? error)
    {
        Input = input;
        Reference = reference;
        Error = error;
    }

    public string? Error { get; }

    public string Input { get; }

    public AdoReference? Reference { get; }

    [MemberNotNullWhen(true, nameof(Reference)), MemberNotNullWhen(false, nameof(Error))]
    public bool Success => Reference is not null;

    internal static AdoUrlParseResult Failed(string input, string error)
    {
        return new AdoUrlParseResult(input, null, error);
    }

    internal static AdoUrlParseResult Parsed(string input, AdoReference reference)
    {
        return new AdoUrlParseResult(input, reference, null);
    }
}
