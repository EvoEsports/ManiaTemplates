# Migrating from 0.0.x to 0.1

0.1 has no engine. In 0.0.x a `ManiaTemplateEngine` held the templates, loaded from embedded resources, and rendered them by
key at run time. In 0.1 every `.mt` file of the project is compiled to a class at build time, and you call that class.
What changed in the template language itself is in [`changes-0.1.md`](changes-0.1.md).

## 1. The project

Reference the package as before; it now brings the source generator, and the small runtime the generated code calls comes
with it as the dependency `ManiaTemplates.Runtime`.

```
dotnet add package ManiaTemplates
dotnet add package ManiaTemplates.Compiler   # only if you compile templates given as strings at run time
```

Remove what made the templates embedded resources: every `*.mt` (and `*.ms`) file of the project is the generator's input
without a build action, and an `EmbeddedResource` item would only put a second copy into the assembly.

```xml
<!-- remove -->
<ItemGroup>
  <None Remove="Templates\**\*" />
  <EmbeddedResource Include="Templates\**\*" />
</ItemGroup>
```

A template's class is named after its file and placed in `RootNamespace` plus its folders: `Templates/MapRow.mt` becomes
`MapRowTemplate` and `MapRowModel` in `<RootNamespace>.Templates`. File and folder names must therefore be C# names.

A tag finds a component the way C# finds a type: in the template's namespace and the ones containing it, then through
`<using namespace="..."/>` and the project's global usings, or fully qualified (`<App.Shared.MapRow>`). There is no
`<import>`: replace `<import component="X.Y"/>` with `<using namespace="X"/>`, and an alias with the qualified tag.

## 2. The engine's calls

| 0.0.x | 0.1 |
|---|---|
| `new ManiaTemplateEngine()` | Nothing to create |
| `LoadTemplateFromEmbeddedResource("App.Templates.MapRow.mt")`, `AddTemplateFromString(key, text)` | The `.mt` file in the project; for text known only at run time, `TemplateRegistry.Add(path, text)` of `ManiaTemplates.Compiler` |
| `PreProcess`, `PreProcessAsync` | Nothing: templates are compiled with the project |
| `RenderAsync(key, data, assemblies)` returning the XML | `MapRowTemplate.Render(new MapRowModel { ... })`, synchronous, returning `RenderedOutput` (`.Xml`) |
| `dynamic`, dictionary or anonymous-object data | The generated model with the template's `<property>` declarations, or your own type with `<component model="MyType">`; dictionaries only with the run-time compiler (`TemplateRegistry.Render(key, values)`) |
| The `assemblies` parameter, for components of other assemblies | A project reference to a component library built with `ManiaTemplatesPublic=true`; at run time `CompileOptions.References` |
| `AddManiaScriptFromString(key, script)`, `GetManiaScript(key)` | A `.ms` file next to the template and `<script resource="Name.ms"/>` |
| `RemoveTemplate`, `RemoveManiaScript` | Delete the file; at run time `TemplateRegistry.Remove(path)` and `Compile()` |
| `GetComponent(key)`, `GenerateComponentsMarkdown()` | The generated classes |
| `GlobalVariables` | A property, or a static class reached with `<using namespace="..."/>` |
| Manialink ids (`Mt<key>`, `NamePrefix`) and `Hide(key)` | The host that shows the page assigns ids and hides it |

An optional `RenderContext` carries a localizer for `t("Key", args)`. Output is always invariant (numbers and dates in attributes
must be); format text for people in the expression (`{{ score.ToString("N1", CultureInfo.CurrentCulture) }}`) or in the model.

## 3. An example

Before:

```csharp
var engine = new ManiaTemplateEngine();
engine.LoadTemplateFromEmbeddedResource("App.Templates.MapRow.mt");
var mapList = engine.LoadTemplateFromEmbeddedResource("App.Templates.MapList.mt");
var xml = await mapList.RenderAsync(new { maps = GetMaps() });
```

After (`Templates/MapList.mt` declares `<property type="IReadOnlyList&lt;Map&gt;" name="maps"/>` and uses `<MapRow .../>` by name):

```csharp
using App.Templates;
using ManiaTemplates.Runtime;

var xml = MapListTemplate.Render(new MapListModel { maps = GetMaps() }).Xml;
```

## 4. The templates

Build the project: a template that doesn't fit 0.1 any more is a build error at its line in the `.mt` file, with a hint.
[`changes-0.1.md`](changes-0.1.md) lists what was dropped, changed or made stricter, and what to write instead; the
built-in components (Window, Label, ...) moved to a component library.
