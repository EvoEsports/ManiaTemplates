using FluentAssertions;

namespace ManiaTemplates.Language.Tests;

public class InterpolationTests
{
    private static (MtValue Value, DiagnosticBag Bag) Split(string value, bool raw = false)
    {
        var source = new SourceText("t.mt", value);
        var bag = new DiagnosticBag();
        return (Interpolation.Split(value, new ValueMap(source, 0, value, false), raw, bag), bag);
    }

    private static string[] Shape(MtValue value) => value.Parts.Select(static p => $"{p.Kind}:{p.Text}").ToArray();

    [Theory]
    [InlineData("plain", "Text:plain")]
    [InlineData("{{ a }}", "Expression:a")]
    [InlineData("Score: {{ s }} of {{max}}!", "Text:Score: |Expression:s|Text: of |Expression:max|Text:!")]
    [InlineData("{{ c == '}' }}", "Expression:c == '}'")]
    [InlineData("{{ $\"{ $\"{x}}}\" }\" }}", "Expression:$\"{ $\"{x}}}\" }\"")]
    [InlineData("{{ \"\"\"\"a\"\"\"}}\"\"\"\" }}", "Expression:\"\"\"\"a\"\"\"}}\"\"\"\"")]
    [InlineData("{{ \"}}\"u8.Length }}", "Expression:\"}}\"u8.Length")]
    [InlineData("{{ \"}}\" }}", "Expression:\"}}\"")]
    [InlineData("{{ \"{{\" }}", "Expression:\"{{\"")]
    [InlineData("{{ new Foo {} }}", "Expression:new Foo {}")]
    [InlineData("{{ new Foo{}}}", "Expression:new Foo{}")]
    [InlineData("{{ $\"a{b}c}}\" }}", "Expression:$\"a{b}c}}\"")]
    [InlineData("{{ $\"{(x ? \"}\" : \"y\")}\" }}", "Expression:$\"{(x ? \"}\" : \"y\")}\"")]
    [InlineData("{{ @\"a\"\"}}\" }}", "Expression:@\"a\"\"}}\"")]
    [InlineData("{{ \"\"\"}}\"\"\" }}", "Expression:\"\"\"}}\"\"\"")]
    [InlineData("{{ a }}{{ b }}", "Expression:a|Expression:b")]
    public void Splits_Text_And_Expressions(string value, string expected)
    {
        var (result, bag) = Split(value);

        bag.Items.Should().BeEmpty();
        string.Join("|", Shape(result)).Should().Be(expected);
    }

    [Theory]
    [InlineData("{{ a")]
    [InlineData("{{ \"a }}")]
    [InlineData("{{ 'a }}")]
    [InlineData("{{ a {{ b }} }}")]
    public void A_Broken_Expression_Is_Reported_At_Its_Start(string value)
    {
        var (_, bag) = Split("x " + value);

        var diagnostic = bag.Items.Single();
        diagnostic.Code.Should().Be(MtCodes.Expression);
        diagnostic.Position.Column.Should().Be(3);
    }

    [Fact]
    public void A_Value_Is_A_Typed_Expression_Only_When_It_Is_Exactly_One()
    {
        Split("{{ a }}").Value.IsExpression.Should().BeTrue();
        Split(" {{ a }}").Value.IsExpression.Should().BeFalse();
        Split("{{ a }}{{ b }}").Value.IsExpression.Should().BeFalse();
        Split("200").Value.IsConstant.Should().BeTrue();
    }

    [Fact]
    public void An_Expression_Knows_Its_Position()
    {
        var (value, _) = Split("ab {{  x }}");

        value.Parts[1].Position.Column.Should().Be(8);
    }

    [Fact]
    public void A_Raw_Expression_Is_Only_Known_In_Scripts()
    {
        Shape(Split("a {! n !}").Value).Should().Equal("Text:a {! n !}");
        Shape(Split("a {! n !} {{ s }}", raw: true).Value).Should().Equal("Text:a ", "Raw:n", "Text: ", "Expression:s");
    }
}
