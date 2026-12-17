using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ManiaTemplates.Runtime.Tests;

public class UnloadTests
{
    private const string Source = """
        using ManiaTemplates.Runtime;

        public sealed class Model { public override string ToString() => "model"; }

        public static class Template
        {
            public static string Render()
            {
                var context = new RenderContext(localizer: static (key, _) => key + typeof(Model).Name);
                var w = new ManialinkWriter("Key", context);
                w.StartElement("label");
                w.StartAttribute("text");
                w.Value(new Model());
                w.Value(context.T("K"));
                w.EndAttribute();
                w.EndElement();
                w.Scripts.Begin("once");
                w.Scripts.Raw(new Model());
                w.Scripts.End();
                return w.Finish().Xml;
            }
        }
        """;

    private static byte[] Compile()
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(ManialinkWriter).Assembly.Location)
            .Select(static p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("Template", [CSharpSyntaxTree.ParseText(Source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        result.Success.Should().BeTrue(string.Join("\n", result.Diagnostics));
        return stream.ToArray();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RenderInCollectibleContext(byte[] image, out string xml)
    {
        var context = new AssemblyLoadContext("template", isCollectible: true);
        var assembly = context.LoadFromStream(new MemoryStream(image));
        xml = (string)assembly.GetType("Template")!.GetMethod("Render")!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, null, null)!;
        context.Unload();
        return new WeakReference(context);
    }

    [Fact]
    public void A_Template_Of_A_Collectible_Context_Can_Be_Unloaded_After_It_Rendered()
    {
        var reference = RenderInCollectibleContext(Compile(), out var xml);

        xml.Should().Be("""<manialink version="3" name="Key"><label text="modelKModel" /><script><![CDATA[model]]></script></manialink>""");
        for (var i = 0; i < 10 && reference.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        reference.IsAlive.Should().BeFalse();
    }
}
