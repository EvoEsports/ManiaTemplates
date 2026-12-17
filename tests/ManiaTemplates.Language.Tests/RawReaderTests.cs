using FluentAssertions;
using ManiaTemplates.Language;

namespace ManiaTemplates.Language.Tests;

public class RawReaderTests
{
    private static (RawNode? Root, SourceText Source, DiagnosticBag Bag) Read(string text)
    {
        var source = new SourceText("t.mt", text);
        var bag = new DiagnosticBag();
        return (RawReader.Read(source, bag), source, bag);
    }

    [Fact]
    public void Offsets_Of_Elements_Attributes_And_Text_Point_Into_The_File()
    {
        const string text = "<a>\n  <b x = \"1\" y='2'>hi &amp; <![CDATA[c]]><!--d--></b>\n</a>";
        var (root, source, _) = Read(text);

        var b = root!.Children.Single();
        text[b.Offset].Should().Be('<');
        source.At(b.Offset).Should().BeEquivalentTo(new MtPosition("t.mt", 2, 3));
        text[b.Attributes[0].NameOffset].Should().Be('x');
        text[b.Attributes[0].ValueOffset].Should().Be('1');
        text[b.Attributes[1].ValueOffset].Should().Be('2');
        text[b.Children[0].Offset].Should().Be('h');
        b.Children[0].Value.Should().Be("hi & ");
        b.Children.Select(static c => c.Kind).Should().Equal(RawKind.Text, RawKind.CData, RawKind.Comment);
        text[b.Children[1].Offset].Should().Be('c');
        text[b.Children[2].Offset].Should().Be('d');
    }

    [Fact]
    public void A_Prefix_Is_Part_Of_The_Name_Without_A_Declaration()
    {
        var (root, _, bag) = Read("<a><ui:Window/></a>");

        bag.Items.Should().BeEmpty();
        root!.Children.Single().Name.Should().Be("ui:Window");
    }

    [Theory]
    [InlineData("<a>\n<b x=\"a < b\"/></a>", 2, 9)]
    [InlineData("<a>\n</b>", 2, 3)]
    [InlineData("<!DOCTYPE a [<!ENTITY x \"y\">]><a/>", 1, 1)]
    public void An_Xml_Error_Is_Reported_At_The_Position_Of_The_Parser(string text, int line, int column)
    {
        var (root, _, bag) = Read(text);

        root.Should().BeNull();
        var diagnostic = bag.Items.Single();
        diagnostic.Code.Should().Be(MtCodes.Xml);
        (diagnostic.Position.Line, diagnostic.Position.Column).Should().Be((line, column));
    }

    [Fact]
    public void A_Value_Maps_Back_Through_Entities_And_Line_Ends()
    {
        const string text = "<a x=\"p &lt; q\r\n&amp;&amp; r\"/>";
        var (root, source, _) = Read(text);

        var attribute = root!.Attributes.Single();
        var map = new ValueMap(source, attribute.ValueOffset, attribute.Value, false);
        attribute.Value.Should().Be("p < q\r\n&& r");
        map.At(4).Should().BeEquivalentTo(new MtPosition("t.mt", 1, 14));
        map.At(7).Should().BeEquivalentTo(new MtPosition("t.mt", 2, 1));
        map.At(10).Should().BeEquivalentTo(new MtPosition("t.mt", 2, 12));
    }
}
