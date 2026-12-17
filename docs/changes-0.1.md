# Changes from 0.0.x to 0.1

There is no migration tool and no compatibility mode: a template that no longer fits is reported by the normal diagnostics.
This lists what changed and what to write instead. The reasons are in `spec-0.1.md`.

## Dropped

| 0.0.x | Write instead |
|---|---|
| `__index`, `__index2` | `foreach="(int i, var x) in xs.Index()"` |
| Slot arguments, forwarding (`<slot item="{{ x }}"/>`) | Properties on the component, or a component for the row. May return later. |
| `if`, `foreach` or `for` on `<slot>` | `<template if="x"><slot/></template>` |
| `<template slot="default">` | The plain children of the component tag |
| Fallthrough attributes (attributes that are not properties go to the root element) | A property on the component and the attribute written on its root |
| Global variables (`GlobalVariables`, `Theme.`, `Icons.`) | A property, or a static class reached with `<using namespace="...">` |
| `dynamic` properties; dictionary, expando or anonymous-object models | A generated model (the `<property>` declarations) or `<component model="MyType">` |
| `<script main="true">` | Nothing: `main()` is detected |
| `+++Marker+++` placeholders | Nothing: they were never processed by the engine |
| Built-in components without an import (Window, Widget, Pagination, RoundedQuad, WindowTitleBar, Label, Quad, Frame, Graph) | The same names from the component library (`EvoSC.Ui.Components`), rewritten |
| `Mt<key>` manialink ids and `NamePrefix`, the id collision check, `engine.Hide(key)` | The Ui assigns ids and hides pages |
| `GenerateCode(key)` | The generated files on disk |
| The per-kind exception types | Build diagnostics with codes and `.mt` positions |

## Changed

| 0.0.x | 0.1 |
|---|---|
| `if="{{ x }}"`, `else-if="{{ x }}"` (braces optional) | `if="x"`: bare C# only; braces are an error that says to remove them |
| `foreach="int i in xs"` with its own rules (explicit type, no `var`, `ref` dropped, nested reuse rejected) | The attribute is the C# `foreach` header, so `var`, deconstruction and `KeyValuePair` work and C# reports its own errors |
| `for` with its own parser | The attribute is the C# `for` header |
| Slot names case-insensitive; unknown filler ignored | Case-sensitive; an unknown filler is an error |
| Capitalised unknown tag rendered as an element | An error; use a lowercase tag for an element |
| `{{ }}` in text left literal | Evaluated and escaped; write `{{ "{{" }}` for a literal `{{` |
| `import` needed to use a component from another template | `<import>` removed: a tag resolves like a C# type name (own and containing namespaces, `<using>`, global usings, or the qualified tag `<Ns.Name>`) |
| Any file name; the key of a template | File and folder names must be C# names; the template is the class `<RootNamespace>.<folders>.<Name>Template` |
| `ManiaTemplatesNamespace` | Removed: `RootNamespace` and the folders |
| Script written as `<script><!-- ... --></script>` | CDATA (recommended) or the comment form; both are XML |
| Script written to the game inside a comment, with a `--` guard | A CDATA block with a `]]>` guard |
| `once` script emitted an empty `<script>` on the second use | The second use emits nothing |
| A `<script>` inside `<template>` was written as an element | Hoisted into the manialink's one script block |
| Numbers built in expressions used the current culture in some built-ins (`0,05`) | Invariant everywhere |
| Empty elements as `<frame></frame>` or `<label />` | Always self-closing |
| Elements indented with line breaks | No indentation or line breaks between elements |

## Stricter

| 0.0.x | 0.1 |
|---|---|
| `<` and `&` in attribute values (`if="a < b && c"`) were made valid by a pre-pass | A template is well-formed XML: `if="a &lt; b &amp;&amp; c"` (`>` is allowed); generic types are `type="List&lt;int&gt;"`. Only the first XML error is reported. |

## Kept

Default attribute omission (the same 13-entry table), `{{ }}` in attributes, single-quoted
attributes, `if`/`else-if`/`else`, `foreach`, `for`, fragments with `<template>`, default and named slots with
`<template slot="x">`, slot content seeing the caller's variables, recursion, typed properties with defaults, `<using>`,
`layer`, `{{ }}` and `{! !}` in scripts, `#Include`/`#Const`/`#Struct` hoisting, one `main()` per manialink,
`once` and `resource` scripts.
