using System.Runtime.Loader;
using ManiaTemplates.Language;
using ManiaTemplates.Runtime;

namespace ManiaTemplates.Compiler;

/// <summary>
/// The templates of one owner, such as a module: add and remove sources, compile them all into one load context, render by key.
/// Safe to use from several threads; a render uses the last compile that succeeded.
/// </summary>
public sealed class TemplateRegistry(CompileOptions options, AssemblyLoadContext loadContext)
{
    private readonly object _lock = new();
    private readonly SortedDictionary<string, string> _sources = new(StringComparer.Ordinal);
    private volatile CompiledTemplates? _current;

    /// <summary>The last compile that succeeded; null before the first.</summary>
    public CompiledTemplates? Current => _current;

    /// <summary>Adds or replaces a template. The path relative to the project names it, as in <see cref="MtSource"/>.</summary>
    public void Add(string path, string text)
    {
        lock (_lock)
        {
            _sources[path] = text;
        }
    }

    /// <summary>Removes a template; true when there was one.</summary>
    public bool Remove(string path)
    {
        lock (_lock)
        {
            return _sources.Remove(path);
        }
    }

    /// <summary>Compiles all templates; the result replaces <see cref="Current"/> when it has no errors.</summary>
    public CompiledTemplates Compile(CancellationToken cancellationToken = default)
    {
        List<MtSource> sources;
        lock (_lock)
        {
            sources = _sources.Select(static s => new MtSource(s.Key, s.Value)).ToList();
        }

        var result = TemplateCompiler.Compile(sources, options, loadContext, cancellationToken);
        if (result.Success)
        {
            _current = result;
        }

        return result;
    }

    /// <summary>Renders the template <paramref name="key"/> of the last compile with the values of <paramref name="data"/>.</summary>
    public RenderedOutput Render(string key, IReadOnlyDictionary<string, object?> data, RenderContext? context = null) =>
        (_current ?? throw new InvalidOperationException("Nothing is compiled: call Compile first.")).Render(key, data, context);
}
