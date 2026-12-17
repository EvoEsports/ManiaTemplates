using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ManiaTemplates.Runtime;

/// <summary>
/// The scripts of a manialink contradict each other: a directive defined twice differently, or two different <c>main()</c>.
/// </summary>
public sealed class ManiaScriptException(string message) : InvalidOperationException(message);

/// <summary>
/// Collects the scripts of the components of a manialink into the one script block: directives (<c>#Include</c>, <c>#Const</c>,
/// <c>#Struct</c>, <c>#Extends</c>, <c>#RequireContext</c>) are moved to the top and merged, a script marked <c>once</c> is
/// written once, and there is at most one different <c>main()</c>. Variables declared <c>for UI</c> or <c>for LocalUser</c> and the names of
/// custom events (<c>SendCustomEvent("Name"</c> and comparisons with <c>CustomEventType</c>) get the prefix, so two plugins' pages do not meet
/// in them; a script that is <c>shared</c> keeps its names.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed partial class ScriptAssembler
{
    private readonly string _prefix;
    private readonly Dictionary<string, string> _includes = new();
    private readonly Dictionary<string, string> _constants = new();
    private readonly Dictionary<string, string> _structs = new();
    private readonly List<string> _extends = new();
    private readonly List<string> _requireContext = new();
    private readonly HashSet<string> _once = new();
    private readonly List<string> _bodies = new();
    private readonly StringBuilder _current = new();
    private string? _main;
    private bool _open;
    private bool _shared;

    /// <param name="prefix">Put before shared variables and custom event names; empty for none.</param>
    internal ScriptAssembler(string prefix = "") => _prefix = prefix;

    [GeneratedRegex(@"^\s*main\s*\(\s*\)", RegexOptions.Multiline)]
    private static partial Regex MainMethod();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>Starts a script. With a key the script is written once per manialink: false means it is already there and nothing is to be added.</summary>
    public bool Begin(string? onceKey = null, bool shared = false)
    {
        if (_open)
        {
            throw new InvalidOperationException("A script is already started.");
        }

        if (onceKey is not null && !_once.Add(onceKey))
        {
            return false;
        }

        _open = true;
        _shared = shared;
        _current.Clear();
        return true;
    }

    /// <summary>The text the author wrote.</summary>
    public void Literal(string text) => _current.Append(text);

    /// <summary>The value of <c>{{ expr }}</c>: the content of a ManiaScript string, so quotes, backslashes and line breaks are escaped.</summary>
    public void Escaped(object? value) =>
        _current.Append(Convert.ToString(value, CultureInfo.InvariantCulture)?
            .Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal));

    /// <summary>The value of <c>{! expr !}</c>: code, inserted as it is.</summary>
    public void Raw(object? value) => _current.Append(Convert.ToString(value, CultureInfo.InvariantCulture));

    /// <summary>Ends the script: its directives are collected and the rest is kept.</summary>
    public void End()
    {
        if (!_open)
        {
            throw new InvalidOperationException("No script is started.");
        }

        _open = false;
        var body = ExtractDirectives(_current.ToString());
        if (_prefix.Length > 0 && !_shared)
        {
            body = Prefixed(body, _prefix);
        }

        if (MainMethod().IsMatch(body))
        {
            var normalized = Whitespace().Replace(body, " ").Trim();
            if (_main is not null && _main != normalized)
            {
                throw new ManiaScriptException("A manialink has one main(); found a second, different one.");
            }

            _main = normalized;
        }

        if (body.Trim().Length > 0)
        {
            _bodies.Add(Tidy(body));
        }
    }

    [GeneratedRegex(@"\bdeclare\s+(?:(?:persistent|metadata|netread|netwrite)\s+)*[\w:]+(?:\s*\[[^\]]*\])*\s+(\w+)\s+for\s+(?:UI|LocalUser)\b")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"(SendCustomEvent\s*\(\s*|CustomEventType\s*[=!]=\s*)""([^""]*)""")]
    private static partial Regex EventName();

    [GeneratedRegex(@"""([^""]*)""(\s*[=!]=\s*[\w.]*CustomEventType)")]
    private static partial Regex EventNameFirst();

    /// <summary>The names of shared variables and custom events with the prefix; strings and comments are left alone, but event names are in strings.</summary>
    private static string Prefixed(string body, string prefix)
    {
        var parts = CodeParts(body);
        var names = parts.Where(static p => p.Code).SelectMany(p => Declaration().Matches(p.Text).Select(static m => m.Groups[1].Value)).Distinct().ToList();
        if (names.Count > 0)
        {
            var use = new Regex(@"(?<![\w.:])(" + string.Join("|", names.Select(Regex.Escape)) + @")\b");
            body = string.Concat(parts.Select(p => p.Code ? use.Replace(p.Text, prefix + "$1") : p.Text));
        }

        body = EventName().Replace(body, m => $"{m.Groups[1].Value}\"{prefix}{m.Groups[2].Value}\"");
        return EventNameFirst().Replace(body, m => $"\"{prefix}{m.Groups[1].Value}\"{m.Groups[2].Value}");
    }

    /// <summary>The text cut into code and the rest (strings and comments).</summary>
    private static List<(bool Code, string Text)> CodeParts(string text)
    {
        var parts = new List<(bool, string)>();
        var start = 0;
        var i = 0;
        void Cut(int end, bool code)
        {
            if (end > start)
            {
                parts.Add((code, text.Substring(start, end - start)));
                start = end;
            }
        }

        while (i < text.Length)
        {
            if (text.AsSpan(i).StartsWith("//"))
            {
                Cut(i, true);
                var end = text.IndexOf('\n', i);
                i = end < 0 ? text.Length : end;
                Cut(i, false);
            }
            else if (text.AsSpan(i).StartsWith("/*"))
            {
                Cut(i, true);
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 2;
                Cut(i, false);
            }
            else if (text[i] == '"')
            {
                Cut(i, true);
                var triple = text.AsSpan(i).StartsWith("\"\"\"");
                i += triple ? 3 : 1;
                while (i < text.Length && !(triple ? text.AsSpan(i).StartsWith("\"\"\"") : text[i] == '"'))
                {
                    i += text[i] == '\\' && !triple ? 2 : 1;
                }

                i = Math.Min(text.Length, i + (triple ? 3 : 1));
                Cut(i, false);
            }
            else
            {
                i++;
            }
        }

        Cut(text.Length, true);
        return parts;
    }

    /// <summary>Removes the indentation all lines share, the blanks at the ends of lines and the blank lines around.</summary>
    private static string Tidy(string body)
    {
        var lines = body.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(static l => l.TrimEnd()).ToList();
        var indent = lines.Where(static l => l.Length > 0).Min(static l => l.Length - l.TrimStart().Length);
        return string.Join("\n", lines.Select(l => l.Length == 0 ? l : l.Substring(indent))).Trim('\n');
    }

    /// <summary>The text of the script block, or null when there is no script.</summary>
    internal string? Build()
    {
        if (_open)
        {
            throw new InvalidOperationException("A script is still open.");
        }

        var lines = new List<string>();
        lines.AddRange(_requireContext);
        lines.AddRange(_extends);
        lines.AddRange(_includes.Select(static i => $"#Include \"{i.Value}\" as {i.Key}"));
        lines.AddRange(_structs.Values);
        lines.AddRange(_constants.Values);
        lines.AddRange(_bodies);
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    private string ExtractDirectives(string script)
    {
        script = Include().Replace(script, match =>
        {
            var (library, alias) = (match.Groups[1].Value, match.Groups[2].Value);
            if (!_includes.TryAdd(alias, library) && _includes[alias] != library)
            {
                throw new ManiaScriptException($"Can't include {library} as {alias}: {_includes[alias]} is included as {alias}.");
            }

            return "";
        });
        script = Constant().Replace(script, match =>
        {
            Add(_constants, match.Groups[1].Value, match.Value.Trim(), "constant");
            return "";
        });
        script = Struct().Replace(script, match =>
        {
            Add(_structs, match.Groups[1].Value, match.Value.Trim(), "struct");
            return "";
        });
        script = Single().Replace(script, match =>
        {
            var list = match.Groups[1].Value == "Extends" ? _extends : _requireContext;
            if (!list.Contains(match.Value.Trim()))
            {
                list.Add(match.Value.Trim());
            }

            return "";
        });

        return script;
    }

    [GeneratedRegex(@"^[ \t]*#Include\s+""(.+?)""\s+as\s+(\w+)[ \t]*\r?\n?", RegexOptions.Multiline)]
    private static partial Regex Include();

    [GeneratedRegex(@"^[ \t]*#Const\s+(\w+).*\r?\n?", RegexOptions.Multiline)]
    private static partial Regex Constant();

    // A struct has no nested braces, so its end is the first closing brace
    [GeneratedRegex(@"^[ \t]*#Struct\s+(\w+)\s*\{.*?\}[ \t]*\r?\n?", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Struct();

    [GeneratedRegex(@"^[ \t]*#(Extends|RequireContext)\b.*\r?\n?", RegexOptions.Multiline)]
    private static partial Regex Single();

    private void Add(Dictionary<string, string> target, string name, string definition, string kind)
    {
        if (!target.TryAdd(name, definition) && Whitespace().Replace(target[name], " ") != Whitespace().Replace(definition, " "))
        {
            throw new ManiaScriptException($"Can't define the {kind} {name} again: it is already defined as {target[name]}.");
        }
    }
}
