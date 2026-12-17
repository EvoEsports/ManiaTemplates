using FluentAssertions;

namespace ManiaTemplates.Runtime.Tests;

public class ScriptTests
{
    private static void Add(ScriptAssembler scripts, string text, string? once = null)
    {
        if (scripts.Begin(once))
        {
            scripts.Literal(text);
            scripts.End();
        }
    }

    [Fact]
    public void No_Script_Is_No_Block()
    {
        new ScriptAssembler().Build().Should().BeNull();
    }

    [Fact]
    public void Directives_Move_To_The_Top_Merged_And_Once()
    {
        var scripts = new ScriptAssembler();
        Add(scripts, "#Include \"TextLib\" as TL\n#Const C_A 1\nmain() {\n  log(TL::ToText(C_A));\n}");
        Add(scripts, "#Include \"TextLib\" as TL\n#Const C_A   1\n#Struct S {\n  Integer A;\n}\nFoo() {}");
        Add(scripts, "#Struct S {\n Integer A;\n}\n#Include \"MathLib\" as ML\nBar() {}");

        scripts.Build().Should().Be(string.Join("\n",
            "#Include \"TextLib\" as TL", "#Include \"MathLib\" as ML", "#Struct S {\n  Integer A;\n}", "#Const C_A 1",
            "main() {\n  log(TL::ToText(C_A));\n}", "Foo() {}", "Bar() {}"));
    }

    [Theory]
    [InlineData("#Include \"A\" as X", "#Include \"B\" as X")]
    [InlineData("#Const C 1", "#Const C 2")]
    [InlineData("#Struct S { Integer A; }", "#Struct S { Integer B; }")]
    [InlineData("main() { a(); }", "main() { b(); }")]
    public void Conflicting_Definitions_Are_Errors(string first, string second)
    {
        var scripts = new ScriptAssembler();
        Add(scripts, first);

        scripts.Invoking(s => Add(s, second)).Should().Throw<ManiaScriptException>();
    }

    [Fact]
    public void The_Same_Main_Twice_Is_Fine()
    {
        var scripts = new ScriptAssembler();
        Add(scripts, "main() {\n a();\n}");

        scripts.Invoking(s => Add(s, "main()   {  a();  }")).Should().NotThrow();
    }

    [Fact]
    public void A_Once_Script_Is_Written_Once_And_The_Second_Use_Emits_Nothing()
    {
        var scripts = new ScriptAssembler();
        Add(scripts, "Foo() {}", once: "k");
        Add(scripts, "Foo() {}", once: "k");
        Add(scripts, "Bar() {}");

        scripts.Build().Should().Be("Foo() {}\nBar() {}");
    }

    [Fact]
    public void Values_Are_Escaped_As_The_Content_Of_A_String_Or_Inserted_As_Code()
    {
        var scripts = new ScriptAssembler();
        scripts.Begin();
        scripts.Literal("log(\"");
        scripts.Escaped("a\"b\\c\nd");
        scripts.Literal("\"); x = ");
        scripts.Raw(1.5);
        scripts.Literal(";");
        scripts.End();

        scripts.Build().Should().Be("log(\"a\\\"b\\\\c\\nd\"); x = 1.5;");
    }

    [Fact]
    public void A_Brace_In_A_String_Does_Not_End_A_Struct()
    {
        var scripts = new ScriptAssembler();
        Add(scripts, "#Struct S {\n Text A; // }\n}\nFoo() {}");

        scripts.Build().Should().StartWith("#Struct S {").And.EndWith("Foo() {}");
    }

    [Fact]
    public void Prefixes_Are_Put_Before_Shared_Names_Only()
    {
        var scripts = new ScriptAssembler("P_");
        scripts.Begin();
        scripts.Literal("declare Integer A for UI;\nA = 1; // A stays here\nlog(\"A\"); B.A = 2; declare Integer C for Page; X::A = 1;");
        scripts.End();

        scripts.Build().Should().Be("declare Integer P_A for UI;\nP_A = 1; // A stays here\nlog(\"A\"); B.A = 2; declare Integer C for Page; X::A = 1;");
    }
}
