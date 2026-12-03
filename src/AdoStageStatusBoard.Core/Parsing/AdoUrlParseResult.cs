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

    public string Input { get; }

    public AdoReference? Reference { get; }

    public string? Error { get; }

    [MemberNotNullWhen(true, nameof(Reference))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool Success => Reference is not null;

    internal static AdoUrlParseResult Parsed(string input, AdoReference reference) => new(input, reference, null);

    internal static AdoUrlParseResult Failed(string input, string error) => new(input, null, error);
}
