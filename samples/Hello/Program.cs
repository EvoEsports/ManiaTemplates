using System.Runtime.Loader;
using ManiaTemplates.Compiler;
using ManiaTemplates.Language;
using Hello;

// Hello.mt is compiled with the project: a class and a model; shared script names get the root namespace as prefix
var built = HelloTemplate.Render(new HelloModel { who = "world" }).Xml;
Console.WriteLine(built);
Check(built.Contains("""<label text="Hello world" />""") && built.Contains("Hello_Clicks"), "build-time template", built);

// A template known only at run time, compiled with ManiaTemplates.Compiler and filled from a dictionary
var compiled = TemplateCompiler.Compile([new MtSource("Bye.mt", """<component><property type="int" name="n"/><template><label text="{{ n }}"/></template></component>""")],
    new CompileOptions(), AssemblyLoadContext.Default);
Check(compiled.Diagnostics.Count == 0, "run-time compile", string.Join("\n", compiled.Diagnostics));
var rendered = compiled.Render("Bye", new Dictionary<string, object?> { ["n"] = 3 }).Xml;
Console.WriteLine(rendered);
Check(rendered.Contains("""<label text="3" />"""), "run-time template", rendered);

// CI runs this program against the packed packages: a wrong result fails the build
static void Check(bool ok, string what, string detail)
{
    if (!ok)
    {
        Console.Error.WriteLine($"{what} failed:\n{detail}");
        Environment.Exit(1);
    }
}
