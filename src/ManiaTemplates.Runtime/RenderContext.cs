
namespace ManiaTemplates.Runtime;

/// <summary>
/// What a render may get besides the model: the translations for <c>t("Key", args)</c>. Output is always written with the
/// invariant culture, so attributes like <c>pos="1.5 -2"</c> stay valid; text for people is formatted by the caller or in an
/// expression.
/// </summary>
public sealed class RenderContext
{
    private readonly Func<string, object?[], string>? _localizer;

    /// <param name="localizer">Translates a key with arguments; without one <see cref="T"/> returns the key.</param>
    public RenderContext(Func<string, object?[], string>? localizer = null) => _localizer = localizer;

    /// <summary>A context without translations.</summary>
    public static RenderContext Empty { get; } = new();

    /// <summary>The translation of a key; what <c>t("Key", args)</c> in a template calls.</summary>
    public string T(string key, params object?[] arguments) => _localizer is null ? key : _localizer(key, arguments);
}

/// <summary>
/// Text that already is in the game's format ($-codes are meant). Written as it is, where a <see cref="string"/> has its '$' escaped.
/// A <see cref="string"/> converts to it escaped, so a component property of this type keeps the author's $-codes and escapes data.
/// </summary>
public readonly record struct FormattedText(string Value)
{
    /// <summary>A plain string, with its '$' escaped.</summary>
    public static implicit operator FormattedText(string? text) => new(ManialinkWriter.Format(text));

    /// <summary>The formatted text.</summary>
    public override string ToString() => Value;
}

/// <summary>The result of a render.</summary>
public sealed record RenderedOutput(string TemplateName, string Xml);

/// <summary>A template as the generator writes it: a typed model in, a manialink out.</summary>
public interface IManialinkTemplate<in TModel>
{
    /// <summary>Renders the manialink of <paramref name="model"/>.</summary>
    static abstract RenderedOutput Render(TModel model, RenderContext? context = null);
}

/// <summary>
/// Marks the class the generator wrote for a template as a component that other assemblies can use by its tag.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class MtComponentAttribute : Attribute;
