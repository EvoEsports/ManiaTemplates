using System.Globalization;
using FluentAssertions;

namespace ManiaTemplates.Runtime.Tests;

public class WriterTests
{
    private static ManialinkWriter Writer(string? layer = null) => new("Key", RenderContext.Empty, layer);

    [Fact]
    public void The_Envelope_Has_The_Version_The_Name_And_The_Layer()
    {
        var plain = Writer().Finish();
        var layered = Writer("ScoresTable").Finish();

        plain.Xml.Should().Be("""<manialink version="3" name="Key" />""");
        layered.Xml.Should().Be("""<manialink version="3" name="Key" layer="ScoresTable" />""");
        plain.TemplateName.Should().Be("Key");
    }

    [Fact]
    public void Elements_Are_Written_Without_Indentation_And_Empty_Ones_Self_Closing()
    {
        var w = Writer();
        w.StartElement("frame");
        w.Attribute("class", "outer");
        w.StartElement("label");
        w.EndElement();
        w.StartElement("label");
        w.Attribute("text", "a");
        w.EndElement();
        w.EndElement();

        w.Finish().Xml.Should().Be("""<manialink version="3" name="Key"><frame class="outer"><label /><label text="a" /></frame></manialink>""");
    }

    [Fact]
    public void An_Attribute_Is_Made_Of_Literals_And_Values_And_Is_Escaped()
    {
        var w = Writer();
        w.StartElement("label");
        w.StartAttribute("text");
        w.Literal("a <b> & ");
        w.Value("x\"y");
        w.EndAttribute();
        w.EndElement();

        w.Finish().Xml.Should().Contain("""text="a &lt;b&gt; &amp; x&quot;y" """.Trim());
    }

    [Fact]
    public void A_String_Has_Its_Dollar_Escaped_Unless_It_Is_Formatted_Text()
    {
        var w = Writer();
        w.StartElement("label");
        w.StartAttribute("text");
        w.Value("$o" + "nick");
        w.Literal(" $w ");
        w.Value(new FormattedText("$fffred"));
        w.EndAttribute();
        w.Text("$$");
        w.EndElement();

        w.Finish().Xml.Should().Contain("""text="$$onick $w $fffred">$$$$</label>""");
    }

    [Theory]
    [InlineData("pos", "0 0")]
    [InlineData("SIZE", "0 0")]
    [InlineData("z-index", "0")]
    [InlineData("scale", "1")]
    [InlineData("opacity", "1")]
    [InlineData("valign", "top")]
    [InlineData("halign", "left")]
    public void An_Attribute_That_Equals_The_Default_Is_Left_Out(string name, string value)
    {
        var w = Writer();
        w.StartElement("quad");
        w.Attribute(name, value);
        w.EndElement();

        w.Finish().Xml.Should().Contain("<quad />");
    }

    [Fact]
    public void An_Empty_Attribute_Is_Left_Out_But_A_Blank_One_Stays()
    {
        var w = Writer();
        w.StartElement("label");
        w.Attribute("action", "");
        w.Attribute("text", " ");
        w.EndElement();

        w.Finish().Xml.Should().Contain("""<label text=" " />""");
    }

    [Fact]
    public void A_Computed_Default_Is_Left_Out_And_Another_Value_Stays()
    {
        var w = Writer();
        w.StartElement("quad");
        w.StartAttribute("scale");
        w.Value(1.0);
        w.EndAttribute();
        w.StartAttribute("opacity");
        w.Value(0.5);
        w.EndAttribute();
        w.StartAttribute("pos");
        w.Value(0);
        w.Literal(" ");
        w.Value(0);
        w.EndAttribute();
        w.EndElement();

        w.Finish().Xml.Should().Contain("""<quad opacity="0.5" />""");
    }

    [Fact]
    public void Numbers_And_Booleans_Are_Written_Invariant_Whatever_The_Culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var w = Writer();
            w.StartElement("label");
            w.StartAttribute("size");
            w.Value(1234.5);
            w.Literal(" ");
            w.Value(0.05f);
            w.EndAttribute();
            w.StartAttribute("data");
            w.Value(true);
            w.Literal(" ");
            w.Value(1234567L);
            w.Literal(" ");
            w.Value(12.5m);
            w.EndAttribute();
            w.EndElement();

            w.Finish().Xml.Should().Contain("""size="1234.5 0.05" data="1 1234567 12.5" """.Trim());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Characters_Xml_Does_Not_Allow_Are_Replaced()
    {
        var w = Writer();
        w.StartElement("label");
        w.Attribute("text", "a\u0001b\uD800c\U0001F600");
        w.Text("x\u0000y");
        w.EndElement();

        w.Finish().Xml.Should().Contain("text=\"a�b�c\U0001F600\">x�y</label>");
    }

    [Fact]
    public void A_Comment_Cannot_Contain_Two_Dashes()
    {
        var w = Writer();
        w.Comment("a -- b --- c-");

        w.Finish().Xml.Should().Contain("<!--a - - b - - - c-->");
    }

    [Fact]
    public void The_Script_Is_Written_Last_As_One_Cdata_Block_With_A_Guard()
    {
        var w = Writer();
        w.StartElement("frame");
        w.EndElement();
        w.Scripts.Begin();
        w.Scripts.Literal("a ]]> b");
        w.Scripts.End();

        var xml = w.Finish().Xml;
        xml.Should().EndWith("<script><![CDATA[a ]]]]><![CDATA[> b]]></script></manialink>");
        System.Xml.Linq.XDocument.Parse(xml).Descendants("script").Single().Value.Should().Be("a ]]> b");
    }

    [Fact]
    public void An_Unclosed_Element_Is_An_Error()
    {
        var w = Writer();
        w.StartElement("frame");

        w.Invoking(static x => x.Finish()).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void The_Context_Translates_Through_Its_Localizer()
    {
        new RenderContext().T("Hello").Should().Be("Hello");
        new RenderContext(localizer: static (key, args) => $"{key}:{args[0]}").T("Hello", 1).Should().Be("Hello:1");
    }
}
