using System.ComponentModel;
using System.Globalization;

namespace ManiaTemplates.Runtime;

/// <summary>
/// Fills the typed model of a template from a dictionary, for templates compiled at run time: typed casts and the conversions
/// between primitive types, nothing that goes through reflection.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ModelBinding
{
    /// <summary>The value of a property that has no default.</summary>
    public static T Required<T>(IReadOnlyDictionary<string, object?> data, string name) =>
        data.TryGetValue(name, out var value) ? Convert<T>(value, name) : throw new ArgumentException($"The model has no value for the property '{name}'.", nameof(data));

    /// <summary>The value as the type of the property: itself, an enum from its name, or a primitive converted with the invariant culture.</summary>
    public static T Convert<T>(object? value, string name)
    {
        if (value is T typed)
        {
            return typed;
        }

        var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        if (value is null)
        {
            return default!;
        }

        try
        {
            if (target.IsEnum && value is string text)
            {
                return (T)Enum.Parse(target, text, ignoreCase: true);
            }

            if (value is IConvertible && (target.IsPrimitive || target == typeof(string) || target == typeof(decimal)))
            {
                return (T)System.Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
            }
        }
        catch (Exception exception) when (exception is FormatException or InvalidCastException or OverflowException or ArgumentException)
        {
            throw new InvalidCastException($"The value of '{name}' is not a {typeof(T).Name}: {value}", exception);
        }

        throw new InvalidCastException($"The value of '{name}' is a {value.GetType().Name}, not a {typeof(T).Name}.");
    }
}
