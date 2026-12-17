using System.Collections.Frozen;
using System.Reflection;
using FluentAssertions;

namespace ManiaTemplates.Runtime.Tests;

public class ArchitectureTests
{
    [Fact]
    public void The_Runtime_Has_No_Mutable_Static_State()
    {
        // Generated code (the regexes) holds no data of a template
        var fields = typeof(ManialinkWriter).Assembly.GetTypes()
            .Where(static t => !t.Name.StartsWith('<') && !t.FullName!.Contains("<>"))
            .SelectMany(static t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(static f => !f.IsLiteral && !f.Name.Contains('<'))
            .ToList();

        fields.Where(static f => !f.IsInitOnly || !IsImmutable(f.FieldType))
            .Select(static f => $"{f.DeclaringType!.Name}.{f.Name}: {f.FieldType.Name}")
            .Should().BeEmpty();
    }

    private static bool IsImmutable(Type type) =>
        type.IsPrimitive || type == typeof(string) || (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(FrozenDictionary<,>)
            || type.GetGenericTypeDefinition() == typeof(FrozenSet<>)));
}
