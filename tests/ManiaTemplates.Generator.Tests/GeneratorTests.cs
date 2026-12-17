using FluentAssertions;

namespace ManiaTemplates.Generator.Tests;

public class GeneratorTests
{
    private const string Header = "<manialink version=\"3\" name=\"{0}\"";

    private static string Render(string key, string template, string model = "", params (string Path, string Text)[] others)
    {
        var path = key.Replace('.', '/') + ".mt";
        var name = key.Split('.').Last();
        var ns = key.Contains('.') ? "Demo." + string.Join('.', key.Split('.').SkipLast(1)) : "Demo";
        var outcome = Harness.Run($"public static class Driver {{ public static string Run() => {ns}.{name}Template.Render(new {ns}.{name}Model {model}).Xml; }}",
            [(path, template), .. others]);
        outcome.Diagnostics.Should().BeEmpty(string.Join("\n", outcome.Diagnostics) + "\n" + string.Join("\n", outcome.Sources.Values));
        return outcome.Xml!;
    }

    private static string Body(string xml, string name = "Main") =>
        xml.Replace($"<manialink version=\"3\" name=\"{name}\">", "").Replace("</manialink>", "");

    [Fact]
    public void Elements_Attributes_Text_And_Typed_Properties()
    {
        var xml = Render("Main", """
            <component>
                <property type="string" name="title"/>
                <property type="int" name="count" default="3"/>
                <property type="double" name="w" default="1.5"/>
                <template>
                    <frame pos="0 0" size="{{ w }} 2">
                        <label text="Score: {{ title }} ({{ count }})" id="x" scale="1"/>
                        <label>a &amp; {{ count }}</label>
                        <!-- note -->
                    </frame>
                </template>
            </component>
            """, "{ title = \"A$b\" }");

        xml.Should().Be("""<manialink version="3" name="Main"><frame size="1.5 2"><label text="Score: A$$b (3)" id="x" /><label>a &amp; 3</label><!-- note --></frame></manialink>""");
    }

    [Fact]
    public void Conditions_Chains_Loops_And_Fragments()
    {
        var xml = Render("Main", """
            <component>
                <using namespace="System.Collections.Generic"/>
                <using namespace="System.Linq"/>
                <property type="int" name="n"/>
                <property type="List&lt;string&gt;" name="names" default="new()"/>
                <template>
                    <label if="n &gt; 5" text="big"/>
                    <!-- between -->
                    <label else-if="n &gt; 2" text="medium"/>
                    <label else="" text="small"/>
                    <template foreach="(int i, var name) in names.Index()">
                        <label text="{{ i }}:{{ name }}"/>
                    </template>
                    <template for="int i = 0; i &lt; 2; i++"><quad id="{{ i }}"/></template>
                </template>
            </component>
            """, "{ n = 3, names = new() { \"a\", \"b\" } }");

        Body(xml).Should().Be("""<label text="medium" /><!-- between --><label text="0:a" /><label text="1:b" /><quad id="0" /><quad id="1" />""");
    }

    [Fact]
    public void Components_Take_Properties_Content_And_Named_Slots_And_Fillers_See_The_Callers_Variables()
    {
        var xml = Render("Main", """
            <component>
                <property type="string" name="who"/>
                <template>
                    <Card title="Hi {{ who }}" size="{{ 2 + 3 }}" shown="true">
                        <label text="{{ who }}"/>
                        <template slot="footer"><label text="foot {{ who }}"/></template>
                    </Card>
                    <Card title="Plain"/>
                </template>
            </component>
            """, "{ who = \"Zed\" }",
            ("Card.mt", """
                <component>
                    <property type="string" name="title"/>
                    <property type="int" name="size" default="1"/>
                    <property type="bool" name="shown" default="false"/>
                    <template>
                        <frame class="card" shown="{{ shown }}" size="{{ size }}"><label text="{{ title }}"/><slot/>
                            <frame><slot name="footer"/></frame></frame>
                    </template>
                </component>
                """));

        Body(xml).Should().Be("""<frame class="card" shown="1" size="5"><label text="Hi Zed" /><label text="Zed" /><frame><label text="foot Zed" /></frame></frame><frame class="card" shown="0" size="1"><label text="Plain" /><frame /></frame>""");
    }

    [Fact]
    public void A_Nullable_String_Property_Takes_Text_And_Formatted_Text_Keeps_The_Authors_Codes_But_Escapes_Values()
    {
        var xml = Render("Main", """
            <component>
                <property type="string" name="who"/>
                <template>
                    <Tag name="Plain" text="$oBold {{ who }}"/>
                </template>
            </component>
            """, "{ who = \"a$b\" }",
            ("Tag.mt", """
                <component>
                    <property type="string?" name="name" default="none"/>
                    <property type="ManiaTemplates.Runtime.FormattedText" name="text"/>
                    <template>
                        <label name="{{ name }}" text="{{ text }}"/>
                    </template>
                </component>
                """));

        Body(xml).Should().Be("""<label name="Plain" text="$oBold a$$b" />""");
    }

    [Fact]
    public void A_Component_May_Use_Itself_And_Sit_In_A_Folder()
    {
        var xml = Render("Trees.Tree", """
            <component>
                <property type="int" name="depth"/>
                <template>
                    <frame id="{{ depth }}"><Tree if="depth &lt; 2" depth="{{ depth + 1 }}"/></frame>
                </template>
            </component>
            """, "{ depth = 0 }");

        Body(xml, "Trees.Tree").Should().Be("""<frame id="0"><frame id="1"><frame id="2" /></frame></frame>""");
    }

    [Fact]
    public void Scripts_Are_Merged_Once_And_Escaped()
    {
        var xml = Render("Main", """
            <component>
                <property type="string" name="name"/>
                <template>
                    <Lib/><Lib/>
                    <frame/>
                </template>
                <script><![CDATA[
                    #Include "TextLib" as TL
                    main() { log("{{ name }}"); sleep({! 5 !}); }
                ]]></script>
            </component>
            """, "{ name = \"a\\\"b\" }",
            ("Lib.mt", """
                <component>
                    <template><label/></template>
                    <script once="true"><!-- #Const C 1
                    Helper() {} --></script>
                    <script resource="Lib.ms"/>
                </component>
                """),
            ("Lib.ms", "Resource() {}"));

        Body(xml).Should().Be("<label /><label /><frame /><script><![CDATA[#Include \"TextLib\" as TL\n#Const C 1\n"
            + "main() { log(\"a\\\"b\"); sleep(5); }\nHelper() {}\nResource() {}\nResource() {}]]></script>");
    }

    [Fact]
    public void Properties_May_Be_Called_Ctx_And_T_And_A_Template_Renders_Without_A_Context()
    {
        var xml = Render("Main", """
            <component>
                <property type="string" name="ctx"/>
                <property type="string" name="t"/>
                <template><label text="{{ ctx }} {{ t }}"/></template>
            </component>
            """, """{ ctx = "a", t = "b" }""");

        xml.Should().Be("""<manialink version="3" name="Main"><label text="a b" /></manialink>""");
    }

    [Fact]
    public void Shared_Script_Names_Get_The_Root_Namespace_As_Prefix_Unless_The_Project_Sets_One()
    {
        const string template = """<component><template><frame/></template><script><![CDATA[ declare Integer Clicks for UI; ]]></script></component>""";
        const string driver = "public static class Driver { public static string Run() => MainTemplate.Render(new MainModel()).Xml; }";

        Harness.Run(driver, new Harness.Settings("App.Ui"), ("Main.mt", template)).Xml.Should().Contain("App_Ui_Clicks");
        Harness.Run(driver, new Harness.Settings("App.Ui", Properties: new Dictionary<string, string> { ["build_property.ManiaTemplatesScriptPrefix"] = "X_" }),
            ("Main.mt", template)).Xml.Should().Contain("X_Clicks").And.NotContain("App_Ui_");
    }

    [Fact]
    public void The_Layer_And_The_Translation_Function()
    {
        var outcome = Harness.Run("public static class Driver { public static string Run() => MainTemplate.Render(new MainModel { n = 2 }, new RenderContext(localizer: (k, a) => k + a[0])).Xml; }",
            ("Main.mt", """
                <component>
                    <property type="int" name="n"/>
                    <template layer="Top{{ n }}"><label text="{{ t(&quot;Hello&quot;, n) }}"/></template>
                </component>
                """));

        outcome.Diagnostics.Should().BeEmpty(string.Join("\n", outcome.Diagnostics));
        outcome.Xml.Should().Be("""<manialink version="3" name="Main" layer="Top2"><label text="Hello2" /></manialink>""");
    }

    [Fact]
    public void An_Error_In_A_Template_Is_Reported_At_Its_Place_In_The_File()
    {
        var outcome = Harness.Run("public static class Driver { public static string Run() => \"\"; }",
            ("Main.mt", "<component>\n  <template>\n    <label if=\"{{ x }}\" text=\"a &lt; b\"/>\n  </template>\n</component>"),
            ("Broken.mt", "<component>\n  <template>\n    <Missing/>\n  </template>\n</component>"));

        outcome.Diagnostics.Where(static d => d.Id.StartsWith("MT")).Select(static d => (d.Id, d.Location.GetLineSpan().Path, d.Location.GetLineSpan().StartLinePosition.Line + 1))
            .Should().BeEquivalentTo([("MT0006", "/project/Main.mt", 3), ("MT0009", "/project/Broken.mt", 3)]);
    }

    [Fact]
    public void An_Error_In_An_Expression_Comes_From_The_Compiler_At_The_Place_In_The_File()
    {
        var outcome = Harness.Run("public static class Driver { public static string Run() => \"\"; }",
            ("Main.mt", "<component>\n  <template>\n    <label text=\"{{ missing }}\"/>\n  </template>\n</component>"));

        var diagnostic = outcome.Diagnostics.Single(static d => d.Id == "CS0103");
        var span = diagnostic.Location.GetMappedLineSpan();
        (span.Path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1).Should().Be(("/project/Main.mt", 3, 21));
    }

    private const string Model = "public sealed class Settings { public required string Title { get; init; } public int Count { get; set; } = 2; }";

    [Fact]
    public void A_Component_Can_Use_A_Model_Type_Of_Its_Own()
    {
        var outcome = Harness.Run(Model + "\npublic static class Driver { public static string Run() => MainTemplate.Render(new Settings { Title = \"T\" }).Xml; }",
            ("Main.mt", "<component model=\"Settings\"><template><label text=\"{{ Title }} {{ Count }}\"/><Row Title=\"in\"/></template></component>"),
            ("Row.mt", "<component model=\"Settings\"><template><quad id=\"{{ Title }}{{ Count }}\"/></template></component>"));

        outcome.Diagnostics.Should().BeEmpty(string.Join("\n", outcome.Diagnostics) + "\n" + string.Join("\n", outcome.Sources.Values));
        outcome.Xml.Should().Be("""<manialink version="3" name="Main"><label text="T 2" /><quad id="in2" /></manialink>""");
    }

    [Theory]
    [InlineData("<Row/>", "MT0012")]
    [InlineData("<Row Title=\"a\" Size=\"1\"/>", "MT0011")]
    public void A_Use_Of_A_Component_With_An_Own_Model_Is_Checked(string use, string code)
    {
        var outcome = Harness.Run(Model + "\npublic static class Driver { public static string Run() => \"\"; }",
            ("Main.mt", $"<component><template>{use}</template></component>"),
            ("Row.mt", "<component model=\"Settings\"><template><quad/></template></component>"));

        outcome.Diagnostics.Select(static d => d.Id).Should().Contain(code);
    }

    [Fact]
    public void A_Model_Type_That_Does_Not_Exist_Is_Reported_At_The_Component()
    {
        var outcome = Harness.Run("public static class Driver { public static string Run() => \"\"; }",
            ("Main.mt", "<component model=\"Missing\"><template><quad/></template></component>"));

        outcome.Diagnostics.Single(static d => d.Id.StartsWith("MT")).Id.Should().Be("MT0016");
    }
}
