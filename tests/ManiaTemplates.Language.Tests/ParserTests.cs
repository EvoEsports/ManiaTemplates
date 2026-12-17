using FluentAssertions;

namespace ManiaTemplates.Language.Tests;

public class ParserTests
{
    private static MtParseResult Parse(string text, string path = "Windows/Splits.mt") => MtParser.Parse(new MtSource(path, text));

    private static MtComponent Ok(string text)
    {
        var result = Parse(text);
        result.Diagnostics.Should().BeEmpty();
        return result.Component!;
    }

    private static string Error(string text, string code)
    {
        var result = Parse(text);
        result.Diagnostics.Should().Contain(d => d.Code == code, string.Join("\n", result.Diagnostics));
        return result.Diagnostics.First(d => d.Code == code).Message;
    }

    private static string Wrap(string template) => $"<component>\n<template>{template}</template>\n</component>";

    [Fact]
    public void A_Component_Has_Its_Declarations_And_The_Key_Of_Its_File()
    {
        var component = Ok("""
            <component>
                <using namespace="System.Linq"/>
                <property type="string" name="title" default="Untitled"/>
                <property type="List&lt;int&gt;" name="rows"/>
                <template layer="Scores {{ 1 }}"><frame/></template>
                <script once="true"><![CDATA[ log("{{ title }}"); ]]></script>
            </component>
            """);

        (component.Key, component.Name).Should().Be(("Windows.Splits", "Splits"));
        component.Usings.Single().Namespace.Should().Be("System.Linq");
        component.Properties.Select(static p => (p.Name, p.Type, p.Default)).Should().Equal(("title", "string", "Untitled"), ("rows", "List<int>", null));
        component.Template!.Layer!.IsConstant.Should().BeFalse();
        component.Scripts.Single().Once.Should().BeTrue();
        component.SignatureIn("Demo", null).Properties.Select(static p => p.Required).Should().Equal(false, true);
        component.FullName("Demo").Should().Be("Demo.Windows.Splits");
    }

    [Fact]
    public void Elements_Components_Fragments_And_Slots_Are_Told_Apart()
    {
        var component = Ok(Wrap("""<frame pos="{{ x }} 2"><Window title="T"><slot/><slot name="a"/></Window><template foreach="var i in xs">text {{ i }}</template><!--c--></frame>"""));

        var frame = (MtElement)component.Template!.Children.Single();
        frame.Attributes.Single().Value.Parts.Should().HaveCount(2);
        var use = (MtComponentUse)frame.Children[0];
        use.Tag.Should().Be("Window");
        use.Content.OfType<MtSlot>().Select(static s => s.Name).Should().Equal("", "a");
        var fragment = (MtFragment)frame.Children[1];
        fragment.Flow!.Kind.Should().Be(MtFlowKind.Foreach);
        fragment.Flow.Code.Should().Be("var i in xs");
        frame.Children[2].Should().BeOfType<MtComment>();
        component.Slots.Should().Equal("", "a");
    }

    [Theory]
    [InlineData("A.B.mt")]
    [InlineData("my-folder/Card.mt")]
    [InlineData("2Card.mt")]
    [InlineData("Ui/class.mt")]
    public void A_File_Or_Folder_That_Is_No_CSharp_Name_Is_Reported(string path)
    {
        var result = Parse(Wrap("<frame/>"), path);

        result.Component.Should().BeNull();
        result.Diagnostics.Should().ContainSingle().Which.Code.Should().Be(MtCodes.Name);
    }

    [Fact]
    public void A_Contextual_Keyword_Is_A_Valid_Name()
    {
        var component = Ok("<component><property type=\"int\" name=\"value\"/><property type=\"int\" name=\"var\"/></component>");

        component.Properties.Select(static p => p.Name).Should().Equal("value", "var");
    }

    [Fact]
    public void A_Qualified_Tag_Is_A_Component()
    {
        var component = Ok(Wrap("<EvoSC.Ui.Components.Window/>"));

        ((MtComponentUse)component.Template!.Children.Single()).Tag.Should().Be("EvoSC.Ui.Components.Window");
    }

    [Fact]
    public void A_Script_May_Be_Marked_Shared()
    {
        var component = Ok("<component><script shared=\"true\"><![CDATA[ x ]]></script><script/></component>");

        component.Scripts.Select(static s => s.Shared).Should().Equal(true, false);
    }

    [Fact]
    public void A_Script_Inside_The_Template_Is_Hoisted()
    {
        var component = Ok(Wrap("""<frame><script><!-- a --></script></frame>"""));

        component.Scripts.Should().HaveCount(1);
        ((MtElement)component.Template!.Children.Single()).Children.Should().BeEmpty();
    }

    [Fact]
    public void A_Fragment_Component_Takes_Fillers_And_Content()
    {
        var component = Ok(Wrap("""<Card><label/><template slot="footer"><label/></template></Card>"""));

        var use = (MtComponentUse)component.Template!.Children.Single();
        use.Content.Should().ContainSingle();
        use.Fillers.Single().Slot.Should().Be("footer");
    }

    [Theory]
    [InlineData("<a/>", MtCodes.Root)]
    [InlineData("<component><frame/></component>", MtCodes.Structure)]
    [InlineData("<component>text</component>", MtCodes.Structure)]
    [InlineData("<component><template/><template/></component>", MtCodes.Structure)]
    [InlineData("<component><property name=\"a\"/></component>", MtCodes.Property)]
    [InlineData("<component><property type=\"int\" name=\"class\"/></component>", MtCodes.Property)]
    [InlineData("<component><property type=\"int\" name=\"__a\"/></component>", MtCodes.Property)]
    [InlineData("<component><property type=\"int\" name=\"a\"/><property type=\"int\" name=\"a\"/></component>", MtCodes.Property)]
    [InlineData("<component><property type=\"string\" name=\"a\" default=\"{{ x }}\"/></component>", MtCodes.Property)]
    [InlineData("<component model=\"M\"><property type=\"int\" name=\"a\"/></component>", MtCodes.Property)]
    [InlineData("<component><import component=\"A\"/></component>", MtCodes.Import)]
    [InlineData("<component><template><a.window/></template></component>", MtCodes.Structure)]
    [InlineData("<component><template><Ns..Window/></template></component>", MtCodes.Structure)]
    [InlineData("<component><using/></component>", MtCodes.Structure)]
    [InlineData("<component><template><frame x=\"{{ a\"/></template></component>", MtCodes.Expression)]
    [InlineData("<component><template><a if=\"x\" foreach=\"y\"/></template></component>", MtCodes.ControlFlow)]
    [InlineData("<component><template><a else=\"\"/></template></component>", MtCodes.ControlFlow)]
    [InlineData("<component><template><a if=\"x\"/>t<a else=\"\"/></template></component>", MtCodes.ControlFlow)]
    [InlineData("<component><template><a if=\"x\"/><a else=\"\"/><a else-if=\"y\"/></template></component>", MtCodes.ControlFlow)]
    [InlineData("<component><template><a if=\"{{ x }}\"/></template></component>", MtCodes.ControlFlow)]
    [InlineData("<component><template><a else=\"x\"/></template></component>", MtCodes.ControlFlow)]
    [InlineData("<component><template><template x=\"1\"/></template></component>", MtCodes.ControlFlow)]
    [InlineData("<component><template><slot name=\"a b\"/></template></component>", MtCodes.Slot)]
    [InlineData("<component><template><slot if=\"x\"/></template></component>", MtCodes.Slot)]
    [InlineData("<component><template><slot x=\"1\"/></template></component>", MtCodes.Slot)]
    [InlineData("<component><template><slot>t</slot></template></component>", MtCodes.Slot)]
    [InlineData("<component><template><A><template slot=\"default\"/></A></template></component>", MtCodes.Slot)]
    [InlineData("<component><template><A><template slot=\"a\"/><template slot=\"a\"/></A></template></component>", MtCodes.Slot)]
    [InlineData("<component><template><A><template slot=\"a\" if=\"x\"/></A></template></component>", MtCodes.Slot)]
    [InlineData("<component><template><a><template slot=\"a\"/></a></template></component>", MtCodes.Slot)]
    public void A_Template_That_Breaks_A_Rule_Is_Reported(string text, string code) => Error(text, code);

    [Fact]
    public void Braces_In_An_If_Name_The_Fix()
    {
        var result = Parse(Wrap("""<a if="{{ x > 1 }}"/>"""));

        result.Diagnostics.Single().Hint.Should().Be("""Write if="x > 1".""");
    }

    [Fact]
    public void An_Xml_Error_Is_The_Only_Diagnostic_And_There_Is_No_Component()
    {
        var result = Parse(Wrap("""<a if="x < 1"/><b if="{{ y }}"/>"""));

        result.Component.Should().BeNull();
        result.Diagnostics.Should().ContainSingle().Which.Code.Should().Be(MtCodes.Xml);
    }

    [Fact]
    public void Positions_Point_Into_The_File()
    {
        var result = Parse("<component>\n  <template>\n    <label text=\"a &amp; {{ b }}\" if=\"{{ c }}\"/>\n  </template>\n</component>");

        var label = (MtElement)result.Component!.Template!.Children.Single();
        label.Position.Should().BeEquivalentTo(new MtPosition("Windows/Splits.mt", 3, 5));
        label.Attributes.Single().Value.Parts[1].Position.Should().BeEquivalentTo(new MtPosition("Windows/Splits.mt", 3, 29));
        result.Diagnostics.Single().Position.Should().BeEquivalentTo(new MtPosition("Windows/Splits.mt", 3, 39));
    }

    [Fact]
    public void Text_Nodes_Hold_Expressions_And_Cdata_Is_Literal()
    {
        var component = Ok(Wrap("<label>a {{ b }} &amp; <![CDATA[ &lt; ]]></label>"));

        var label = (MtElement)component.Template!.Children.Single();
        ((MtText)label.Children[0]).Value.Parts.Select(static p => p.Text).Should().Equal("a ", "b", " & ");
        ((MtText)label.Children[1]).Value.Text.Should().Be(" &lt; ");
    }
}
