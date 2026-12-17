using System.Collections.Generic;

namespace ManiaTemplates.Language;

/// <summary>A place in a template file. Line and column count from 1.</summary>
public readonly record struct MtPosition(string File, int Line, int Column)
{
    /// <summary><c>File(Line,Column)</c>, as compilers write a place.</summary>
    public override string ToString() => $"{File}({Line},{Column})";
}

/// <summary>An error in a template, with the position and a hint on the fix.</summary>
public sealed record MtDiagnostic(string Code, string Message, string? Hint, MtPosition Position)
{
    /// <summary>The diagnostic as a compiler writes it: place, code, message and hint.</summary>
    public override string ToString() => $"{Position}: error {Code}: {Message}{(Hint is null ? "" : " " + Hint)}";
}

/// <summary>
/// The diagnostic codes of the language library.
/// </summary>
internal static class MtCodes
{
    public const string Xml = "MT0001";
    public const string Root = "MT0002";
    public const string Structure = "MT0003";
    public const string Property = "MT0004";
    public const string Expression = "MT0005";
    public const string ControlFlow = "MT0006";
    public const string Slot = "MT0007";
    public const string Import = "MT0008";
    public const string Unresolved = "MT0009";
    public const string Ambiguous = "MT0010";
    public const string UnknownProperty = "MT0011";
    public const string MissingProperty = "MT0012";
    public const string UnknownSlot = "MT0013";
    public const string Unsupported = "MT0014";
    public const string Resource = "MT0015";
    public const string Model = "MT0016";
    public const string Name = "MT0017";
    public const string Duplicate = "MT0018";
}

internal sealed class DiagnosticBag
{
    private readonly List<MtDiagnostic> _items = new();

    public IReadOnlyList<MtDiagnostic> Items => _items;

    public void Add(string code, string message, string? hint, MtPosition position) =>
        _items.Add(new MtDiagnostic(code, message, hint, position));
}
