# ManiaTemplates 0.1: language specification

Status: implemented. What changes for authors of 0.0.x templates is in `changes-0.1.md`.
Words in **bold** below are decisions.

## 1. Principles

* A template is XML-like markup with C# expressions. It is compiled to C# that writes the manialink: at build time by a
  source generator, or at run time by the compiler package. Both use the same front end and the same emitter, so they
  agree by construction.
* **A template is well-formed XML.** The parser is `System.Xml` (`XmlReader` with line information, DTDs and resolvers
  prohibited); there is no tokenizer of our own, and editors, formatters and XML tooling work on `.mt` files.
* A feature stays only if it earns its cost. Compatibility with 0.0.x is not a reason; a template that no longer fits is
  reported by the normal diagnostics with the line and column of the `.mt` file.
* Where C# already does the job, the template passes C# through (`foreach`, `for`, expressions) instead of defining
  rules of its own.
* Output formatting is invariant (culture and platform never change a value) and as small as the game allows.

## 2. Decision table

Keep = as in 0.0.x. Change = kept in another form. Drop = gone; `changes-0.1.md` says what to write instead.

| Area | Feature | Decision | Reason |
|---|---|---|---|
| Structure | `<component>`, `<template>`, `<property>`, `<using>` | Keep | Core; every real template uses them |
| | `layer` on `<template>` | Keep | Used by two old templates; trivial |
| | `<import>` | Drop | A tag resolves like a C# type name: own namespace and those containing it, then usings (section 6) |
| | Components found without an import | Change | In scope through namespaces, like C# types; a qualified tag names any component |
| | Core components built into the engine | Drop | Move to the component library (`EvoSC.Ui.Components`) |
| | Unknown capitalised tag rendered as an element | Change | Build error (catches typos); lowercase tags are elements |
| | Comments, static text | Keep | |
| Expressions | `{{ expr }}` in attributes | Keep | |
| | `{{ expr }}` in text | Change | Evaluated in text nodes too (0.0.x left it literal) |
| | One typed expression vs interpolated string | Keep | `width="{{ w }}"` is typed; anything else is a string |
| | `<`, `&` unescaped in attribute values | Drop | Templates are XML: write `&lt;` and `&amp;` (`>` is allowed) |
| | Single-quoted attributes | Keep | XML |
| | Braces optional in `if`/`else-if` | Drop | Bare C# only (section 7) |
| | Invariant culture | Keep | Fixes the 0.0.x built-ins that used the current culture |
| | `dynamic` property type, dynamic or expando models | Drop | The model is a generated or own type |
| Control flow | `if`, `else-if`, `else` | Keep | |
| | `foreach` | Change | The attribute is the C# `foreach` header, passed through |
| | `for` | Keep | The attribute is the C# `for` header, passed through |
| | `__index`, `__index2` | Drop | `foreach="(int i, var x) in xs.Index()"` |
| | Fragments `<template if/foreach/for>` | Keep | Grouping without an element |
| | `if` and loops on components | Keep | |
| Slots | Default and named slots, `<template slot="x">` | Keep | |
| | Slot names | Change | Case-sensitive; unknown filler is an error |
| | `<template slot="default">` | Drop | Plain children are the default slot |
| | Control flow on `<slot>` | Drop | Wrap it: `<template if="x"><slot/></template>` |
| | Slot arguments, forwarding | Drop | Nothing real uses them; may return later |
| | Slot content sees the caller's variables | Keep | |
| | Recursion | Keep | Falls out of the generated code; no special rule |
| | Fallthrough attributes | Drop | One use; give the component an explicit property |
| Data | Global variables, `GlobalVariables` | Drop | Static classes via `<using>`, or properties |
| | Typed properties with defaults | Keep | Defaults: text for `string`, a C# constant otherwise |
| Scripts | Inline `<script>`, `resource`, `once` | Keep | `once`: second use emits nothing |
| | Script authoring forms | Change | CDATA or comment body (XML); `<script>` is not raw text |
| | Script output form | Change | CDATA by default (section 9) |
| | `<script main>` attribute | Drop | `main()` is detected |
| | `{{ expr }}` in script | Keep | Escaped as the content of a ManiaScript string |
| | `{! expr !}` | Keep | Verbatim code; the only raw form; the emitter uses an internal helper |
| | `--` guard | Change | Replaced by the `]]>` guard (CDATA) |
| | `#Include`, `#Const`, `#Struct` hoisting | Keep | |
| | `+++Marker+++` | Drop | Never an engine feature |
| Output | Default attributes omitted | Keep | One table, section 9 |
| | Empty elements | Change | Self-closing when empty |
| | `Mt<key>` ids, `NamePrefix`, id collisions, `Hide` | Drop | The Ui owns ids and hiding |
| API | `GenerateCode`, per-kind exceptions, `components.md` test | Change | Generated files on disk; build diagnostics (`MT` codes) |

## 3. Files and lexical structure

A template is a `.mt` file: a UTF-8 XML document, parsed with `System.Xml` (`XmlTextReader` with line information, DTD processing
prohibited, no resolver, no namespace processing: a colon is part of a name and `xmlns` is an ordinary attribute). Everything
else XML allows is allowed (comments, CDATA, entities, single or double quotes), and everything XML refuses is an error reported
at the position the XML parser gives.

* In an attribute value `<` and `&` are written `&lt;` and `&amp;` (`>` may stay): `if="a &lt; b &amp;&amp; c"`. The
  expression the C# compiler sees is the decoded value.
* The parser reports the **first** XML error only; a document with an XML error yields that one diagnostic.
* Line breaks in attribute values are kept (the reader does not normalize them), so a multi-line `{{ }}` expression stays
  multi-line in the generated code.
* Positions: elements and attributes carry the line and column of the file. A diagnostic inside an expression points at the
  expression itself: the decoded value is mapped back through entities and line ends.
* A generic type in an attribute is written with entities: `type="List&lt;int&gt;"`.
* A `.mt` file may start with a byte order mark.

## 4. Expressions

* `{{ expr }}` holds one C# expression in the decoded value of an attribute or text node. The end is found by scanning C#
  lexically (string and character literals are skipped), so `{{ c == '}' }}` and `{{ "}}" }}` are fine. A `{{` inside an
  expression, or a missing `}}`, is an error. Written in the file, `a && b` is `a &amp;&amp; b`.
* A value that is **exactly one** `{{ expr }}` is a typed expression: it is passed to a component property as its own type
  and, in an attribute of an element, written with invariant formatting.
* Any other value is an **interpolated string**: literal text and expressions concatenated, each expression formatted with the
  invariant culture (`text="Score: {{ score }} of {{ max }}"`).
* A value without `{{ }}` for a property that is not a string is a C# constant of that type (`width="200"` for a `double`).
  For a `string` property it is text.
* Expressions see: the component's properties, the model, variables of enclosing `foreach`/`for` and slot content's caller scope
  (section 7), and the namespaces of `<using>`.
* In text nodes `{{ expr }}` is evaluated and XML-escaped. A literal `{{` is written `{{ "{{" }}`.
* Expressions are kept as opaque C# text with their position; the template parser never parses them. Errors inside them come from
  the C# compiler and are mapped back to the `.mt` line.

## 5. Components and properties

```xml
<component>
    <using namespace="System.Linq"/>
    <property type="string" name="title" default="Untitled"/>
    <property type="int" name="count" default="3"/>
    <template layer="ScoresTable">
        <frame><label text="{{ title }}"/></frame>
    </template>
    <script> ... </script>
</component>
```

* The root is `<component>`; it holds at most one `<template>`, any number of `<property>`, `<using>` and `<script>`, and
  nothing else. Misspelled children, duplicate properties, `<import>` (removed) and a second `<template>` are errors.
* `<property type name default>`: `type` is a C# type; `name` is a C# identifier that is not a keyword and does not start
  with `__`. A property without `default` is required. With `model` on `<component>` there are no `<property>` elements. A `default` is text for a `string`, and a C# constant for every
  other type (numbers, `true`, enum members); an expression (`{{ }}`, `{! !}`) in a default is an error.
* **The model** is generated from the properties: a record with the declared types and defaults. A template may name a
  model type of its own instead: `<component model="MyType">` (the full name, or the name with a `<using>` of the component), whose
  public properties with a public setter or `init` are then the properties; a `required` one is required. The type has to be known to
  the compilation or, at run time, to a referenced assembly; otherwise MT0016. `<property>` is not allowed with it. Such a template has
  no dictionary bridge at run time: it is rendered with a model of the type (`RenderModel`).
* `layer` on `<template>` sets the manialink layer; its value may be an interpolated string.
* Capitalised tags are components, lowercase tags are elements (written as they are, with their attributes, whatever their
  names). A capitalised tag that resolves to no component is an error.

## 6. Component names and resolution

* A template is a class: `<Name>Template` in the namespace `RootNamespace` plus one segment per folder (`Windows/Splits.mt`
  in a project with root namespace `App` is `App.Windows.SplitsTemplate`, its model `App.Windows.SplitsModel`). The file name
  and the folder names must be C# names (letters, digits, `_`, no keyword); otherwise the template is an error. Two templates
  that make the same class (also differing only in case) are errors.
* A component's full name is the namespace and the name (`App.Windows.Splits`, `EvoSC.Ui.Components.Window`).
* A tag resolves as C# resolves the type name `<Name>Template` in the generated file:
  1. a qualified tag (`<EvoSC.Ui.Components.Window>`, dots are allowed in XML names) names exactly that component;
  2. a simple tag (`<Window>`) is looked up in the template's namespace, then in each namespace that contains it up to the
     global namespace; the first hit wins;
  3. otherwise in the namespaces of the template's `<using namespace="..."/>` and the project's C# global usings
     (`global using X;`, `<Using Include="X"/>`). Two hits there are an ambiguous tag, settled by the qualified tag.
  Sibling namespaces are in scope only through a using. A tag that is found nowhere names the namespaces that have the name.
* A component library is an assembly built with `ManiaTemplatesPublic` set: the generator writes its templates as public classes
  marked `[MtComponent]`, and a project that references it reads the properties (the model) and slots (the `Slots` class) from
  the symbols. Its components take part in resolution like any type: through their namespace or a qualified tag. Templates of
  a plugin are internal and cannot be used by another assembly. A template never names an assembly.
* `<import>` is removed; there are no aliases and no prefixes.

## 7. Control flow and slots

* **`if`, `else-if`, `else`** on any element or component. The value of `if` and `else-if` is a bare C# expression
  (`if="score > 3"`); braces there are an error with the fix named. `else` has the empty value (`else=""`). A chain is
  adjacent siblings with only whitespace and comments between; an `else-if` or `else` without a preceding `if` is an error.
* **`foreach`** and **`for`** take the C# header as the value and pass it through unchanged:
  `foreach="var player in players"`, `foreach="(var name, int score) in scores"`, `for="int i = 0; i < 3; i++"`.
  Nothing of C# is re-specified: its scoping, shadowing and deconstruction rules apply, and its errors are reported.
  Counting uses `.Index()`: `foreach="(int i, var x) in xs.Index()"`.
* `if` and a loop on the same node, or `foreach` and `for` on the same node, are an error: nest them with a fragment.
* **Fragments:** `<template if|else-if|else|foreach|for>` groups children without writing an element. Other attributes on
  it are an error. An empty fragment writes nothing. A fragment may be a component's root.
* **Slots:** `<slot/>` is the default slot and `<slot name="header"/>` a named one; a slot may be used at several places.
  The caller's children that are not `<template slot="...">` are the default content; `<template slot="header">` fills the
  named slot. Slot names are case-sensitive identifiers (letters, digits, underscores). A filler for an unknown slot, two
  fillers for one slot, `slot="default"`, control flow on a filler, control flow on a `<slot>`, and attributes on a
  `<slot>` other than `name`, content inside a `<slot>` and content for a component that has no default slot are errors. Slot content is evaluated in the caller's scope, so it sees the caller's properties
  and loop variables.
* A component may use itself.

## 8. ManiaScript

* A component has any number of `<script>` elements; a manialink has **one** script block in the output, assembled from all
  scripts of all components used, wherever each `<script>` stands in its template (inside `<template>` too).
* Forms: `<script><![CDATA[ ... ]]></script>` (recommended: `<`, `&` and `]]>`-free text need no escaping), the body in a comment
  `<script><!-- ... --></script>` (the markers are stripped), or `<script resource="Window.ms"/>` with the file's text (path relative to the template, supplied to the generator as an
  additional file). `once` on a script emits it once per manialink however often its component is used; later uses emit nothing.
* `{{ expr }}` in script text inserts the value **escaped as the content of a ManiaScript string** (`\` and `"` and line
  breaks escaped); write the quotes yourself: `log("{{ name }}")`. `{! expr !}` inserts the text verbatim, as code
  (a number, an identifier, a prepared array literal). They are the only two forms.
* `#Include`, `#Const`, `#Struct` (and `#Extends`, `#RequireContext`) lines are moved to the top and merged; identical lines
  are written once, conflicting ones (the same alias for different libraries, the same name with another value) are errors.
* A manialink may have **one** `main()`; the same function written by several uses of a component counts once, different
  ones are an error.
* **Prefix.** The names of variables declared `for UI` or `for LocalUser` (any modifiers and
  type) and the names of custom events (`SendCustomEvent("Name"` and comparisons of `CustomEventType` with a string) get the prefix
  in every script of a page, library scripts included, so two projects' pages do not meet in them. The prefix is
  `ManiaTemplatesScriptPrefix`, or the root namespace with `_` for `.` and a trailing `_` (`App.Ui` → `App_Ui_`) when it is not set. Strings and comments are not
  rewritten, nor is a member (`x.Name`) or a qualified name (`Lib::Name`). `<script shared="true">` keeps its names: a library
  declares variables that are meant to be shared that way.

## 9. Output

* **Envelope:** `<manialink version="3" name="Key" [layer="..."]>`; no `id`, because the Ui assigns it.
* **Attributes** are written in the order the author wrote them, XML-escaped, values with invariant formatting
  (a `bool` as `1` or `0`, which is what the game reads in its attributes, numbers without grouping; in a text node a `bool` is `true` or `false`). Output has no indentation or line breaks between elements.
* **Default attributes are left out** when the final value is empty or equals the game's default. One table applies to every
  element (names compared ignoring case, values compared as the final text):

  | `pos` `0 0` | `size` `0 0` | `z-index` `0` | `rot` `0` | `scriptevents` `0` | `textemboss` `0` | `autonewline` `0` |
  |---|---|---|---|---|---|---|
  | `maxline` `0` | `translate` `0` | `scale` `1` | `opacity` `1` | `valign` `top` | `halign` `left` | |

  The check is made when the attribute is written, for literals and computed values alike.
* **Empty elements** are written self-closing (`<label />`).
* **Scripts** are written as one `<script><![CDATA[ ... ]]></script>` block. A `]]>` in the text is split across two CDATA
  sections, so no value can close the block. The game runs a script in a CDATA block (checked on a Trackmania server).
* The text of a script keeps its line breaks; leading and trailing blank lines are trimmed.

## 10. Services and context

* **`RenderContext`** is optional (`Render(model, context = null)`) and carries the localizer, nothing else. No global
  variables. Output is invariant; text for people is formatted in an expression or the model.
* **Localization:** `t("Key", args)` is a function available in every expression, resolved through the `RenderContext`; without
  a context it returns the key. A property named `t` hides it.
* **Actions:** a button's action is an expression that yields the action's text, `action="{{ Actions.QueueAdd(map.Uid) }}"`. The
  engine knows no actions: the host generates the helpers (EvoSC's Ui writes `Actions` from its `[ManialinkAction]` methods).
* **Per-player or per-locale pages** are rendered by the caller; the engine has no audience logic.
* **Templates compiled at run time** also get `RenderData(IReadOnlyDictionary<string, object?>, RenderContext? = null)`, which
  fills the generated model with typed casts and the conversions between primitive types (invariant culture); no reflection.

## 11. Diagnostics

Every error found at build time is a diagnostic with a code, the file, line and column of the `.mt` source, and a fix hint. The codes are fixed
with the language project (`MT0001` onward); the cases the specification already defines:

| Case | Where |
|---|---|
| Missing or duplicate `<component>`, `<template>`, property; `<import>` | section 5 |
| File or folder name that is no C# name; two templates of one class | section 6 |
| Misspelled child of `<component>`; invalid property name or default; expression in a default | section 5 |
| Unresolved or ambiguous component; capitalised tag that is no component | sections 5, 6 |
| Unbalanced `{{ }}`, nested `{{`, braces in `if`/`else-if` | sections 4, 7 |
| `else`/`else-if` without `if`; `if` with a loop on one node; attributes on a fragment | section 7 |
| Unknown or duplicate slot filler; control flow or arguments on `<slot>`; `slot="default"` | section 7 |
| C# errors and warnings inside expressions (the project's warning settings apply; generated code has none) | mapped to the `.mt` position |

Two different `main()` or conflicting directives (section 8) come from components combined at run time, so they are found when
a page is rendered: a `ManiaScriptException`.
