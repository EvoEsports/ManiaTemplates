# ManiaTemplates

Manialink templates: XML with C# expressions. A template is compiled to C# that writes the manialink, at build time by a source
generator or at run time by the compiler. Both use the same front end and emitter, so they agree.

* A template is well-formed XML (`.mt` file). Editors and XML tools work on it; Rider and Visual Studio can treat `*.mt` as XML.
* Expressions are C#: `{{ score + 1 }}`, `foreach="var player in players"`, `if="score > 3"`.
* Errors are build errors at the line and column of the `.mt` file, also the C# errors inside expressions.
* Output is invariant (culture never changes a number) and small: default and empty attributes are left out.

The language is specified in [`docs/spec-0.1.md`](https://github.com/EvoEsports/ManiaTemplates/blob/main/docs/spec-0.1.md); what changed from 0.0.x is in [`docs/changes-0.1.md`](https://github.com/EvoEsports/ManiaTemplates/blob/main/docs/changes-0.1.md), and how to move a project off the 0.0.x
engine in [`docs/migration-0.1.md`](https://github.com/EvoEsports/ManiaTemplates/blob/main/docs/migration-0.1.md).

## Getting started

```
dotnet add package ManiaTemplates            # the generator; brings ManiaTemplates.Runtime
dotnet add package ManiaTemplates.Compiler   # only if you compile templates at run time
```

Every `*.mt` file of the project is a template (and `*.ms` a script resource); nothing else to set up. `Views/Hello.mt`:

```xml
<component>
    <property type="string" name="who"/>
    <property type="int" name="count" default="3"/>
    <template>
        <frame size="40 10">
            <label text="Hello {{ who }}" pos="2 -2"/>
            <label foreach="var i in Enumerable.Range(1, count)" text="{{ i }}"/>
        </frame>
    </template>
</component>
```

The generator writes `HelloTemplate` and `HelloModel` in the namespace `<RootNamespace>.Views` (the folders of the file add to it):

```csharp
using ManiaTemplates.Runtime;

RenderedOutput page = HelloTemplate.Render(new HelloModel { who = "world" });
string xml = page.Xml;       // <manialink version="3" name="Views.Hello">...
```

[`samples/Hello`](https://github.com/EvoEsports/ManiaTemplates/blob/main/samples/Hello) is a runnable version, with a template
compiled at run time as well.

An optional `RenderContext` carries the translations (`t("Key", args)` in an expression; a property named `t` hides it). Numbers
are written invariant, so attributes stay valid whatever the culture; text for people is formatted in the expression or the model, and `$` of a `string` is escaped (use `FormattedText` for text that has `$` codes on purpose).

## Writing templates

* **Properties:** `<property type="..." name="..." default="..."/>`; without `default` it is required. They are the members of the
  generated model, and variables in every expression. `<component model="MyType">` uses a type of your own instead.
* **Expressions:** `{{ expr }}` in attributes and texts. One expression alone keeps its type (`size="{{ w }} {{ h }}"` is text,
  `width="{{ w }}"` on a component is a `double`). Literal braces: `{{ "{{" }}`. In an attribute `<` and `&` are written `&lt;` and
  `&amp;`: `if="a &lt; b"`.
* **Control flow:** `if`, `else-if`, `else`, `foreach` and `for` on any element or component, with C# as the value. Group without
  an element with `<template if="...">`.
* **Components:** a capitalised tag is a template of the project or of a referenced library, resolved like a C# type name
  (own namespace and the ones containing it, then usings; `<Ns.Name>` names it fully); attributes
  are its properties (type-checked), children fill its slots. `<slot/>` is the default slot, `<slot name="footer"/>` a named one,
  `<template slot="footer">` fills it. Content sees the caller's variables. A component may use itself.
* **`<using namespace="..."/>`** for the namespaces expressions and tags need; the project's C# global usings apply too.

## ManiaScript

`<script>` takes its text as CDATA (or a comment) or names a file: `<script resource="Window.ms"/>`. All scripts of all components
used on a page become one block; `#Include`, `#Const`, `#Struct` are moved to the top and merged, `once="true"` writes a script
once per page. `{{ expr }}` inserts a value as the content of a ManiaScript string, `{! expr !}` inserts code.

Variables declared `for UI` or `for LocalUser` and the names of custom events get a prefix, so two projects' pages do not meet
in them (`<script shared="true">` keeps its names). The prefix is the root namespace with `_` for `.` (`App.Ui` → `App_Ui_`),
or `ManiaTemplatesScriptPrefix` when set.

## Actions

A button's action is an expression like any other, so a host can generate typed helpers for its actions and templates call
them: EvoSC's Ui generates `Actions`, and `action="{{ Actions.QueueAdd(map.Uid) }}"` is checked at build time.

## Component libraries

Set `ManiaTemplatesPublic` to `true` and the templates become public classes marked `[MtComponent]`: a project that references
the library uses them through their namespace (a `<using>`, a global using or the qualified tag), with their properties and
slots checked. Templates of a plugin stay internal.

## At run time

The runtime compiler is the package `ManiaTemplates.Compiler` (it brings Roslyn).

```csharp
using ManiaTemplates.Compiler;
using ManiaTemplates.Language;   // MtSource, MtDiagnostic
using ManiaTemplates.Runtime;

var compiled = TemplateCompiler.Compile(
    [new MtSource("Splits.mt", text)], new CompileOptions(References: [typeof(MyModel).Assembly]), loadContext);
if (!compiled.Success) { /* compiled.Diagnostics: code, message, file, line, column */ }
RenderedOutput page = compiled.Render("Splits", new Dictionary<string, object?> { ["who"] = "world" });
```

The templates are compiled with Roslyn into the (collectible) load context you give; the result keeps a weak reference, so
unloading the context frees them. A later compile can use the components of an earlier one by naming its `Assembly` in
`References`. `TemplateRegistry` keeps the sources of one owner (`Add`, `Remove`, `Compile`).

## MSBuild properties

| Property | Meaning |
|---|---|
| `ManiaTemplatesPublic` | `true` makes the generated types public (a component library) |
| `ManiaTemplatesScriptPrefix` | Prefix for shared script variables and custom events; the root namespace with `_` for `.` if not set |

## Repository

| Project | |
|---|---|
| `ManiaTemplates.Language` | XML reader, expression scanner, binder, diagnostics and the emitter (netstandard2.0) |
| `ManiaTemplates.Generator` | Incremental source generator |
| `ManiaTemplates.Runtime` | `ManialinkWriter`, `ScriptAssembler`, `RenderContext`; the package `ManiaTemplates.Runtime` |
| `ManiaTemplates` | The package `ManiaTemplates`: the generator and the build props, depending on `ManiaTemplates.Runtime` |
| `ManiaTemplates.Compiler` | Run-time compiler; the package `ManiaTemplates.Compiler` |

## Licence

GPL-3.0-or-later; see [`LICENSE`](https://github.com/EvoEsports/ManiaTemplates/blob/main/LICENSE).
