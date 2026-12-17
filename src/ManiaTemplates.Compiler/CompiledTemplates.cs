using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using ManiaTemplates.CodeGen;
using ManiaTemplates.Language;
using ManiaTemplates.Runtime;

namespace ManiaTemplates.Compiler;

/// <summary>
/// The result of a compile. It holds the compiled assembly weakly: when the load context it was compiled into is unloaded, the
/// templates are gone, and rendering throws <see cref="ObjectDisposedException"/>.
/// </summary>
public sealed class CompiledTemplates
{
    // The delegates live and die with their assembly: a table keyed weakly by it
    private static readonly ConditionalWeakTable<Assembly, ConcurrentDictionary<(string, Type), Delegate>> _renderers = new();

    private readonly WeakReference<Assembly>? _assembly;
    private readonly string _rootNamespace;

    internal CompiledTemplates(IReadOnlyList<MtDiagnostic> diagnostics, IReadOnlyList<string> keys, Assembly? assembly, string rootNamespace)
    {
        Diagnostics = diagnostics;
        Keys = keys;
        _assembly = assembly is null ? null : new WeakReference<Assembly>(assembly);
        _rootNamespace = rootNamespace;
    }

    /// <summary>The errors of the templates and of their expressions; none if everything compiled.</summary>
    public IReadOnlyList<MtDiagnostic> Diagnostics { get; }

    /// <summary>The keys of the compiled templates.</summary>
    public IReadOnlyList<string> Keys { get; }

    /// <summary>Whether everything compiled.</summary>
    public bool Success => Diagnostics.Count == 0;

    /// <summary>The compiled assembly, for a compile that imports from this one; null when it is unloaded or did not compile.</summary>
    public Assembly? Assembly => _assembly is not null && _assembly.TryGetTarget(out var assembly) ? assembly : null;

    /// <summary>Whether the compiled assembly is still loaded.</summary>
    public bool IsLoaded => _assembly is not null && _assembly.TryGetTarget(out _);

    /// <summary>Renders a template with the entries of the dictionary as the values of its properties.</summary>
    public RenderedOutput Render(string key, IReadOnlyDictionary<string, object?> data, RenderContext? context = null) =>
        Renderer<IReadOnlyDictionary<string, object?>>(key, "RenderData")(data, context ?? new RenderContext());

    /// <summary>Renders a template with a model of its own type (<c>&lt;component model&gt;</c>), or the generated model.</summary>
    public RenderedOutput RenderModel<TModel>(string key, TModel model, RenderContext? context = null) =>
        Renderer<TModel>(key, "Render")(model, context ?? new RenderContext());

    private Func<TArgument, RenderContext, RenderedOutput> Renderer<TArgument>(string key, string method)
    {
        if (_assembly is null)
        {
            throw new InvalidOperationException("The templates did not compile: " + string.Join("; ", Diagnostics));
        }

        if (!_assembly.TryGetTarget(out var assembly))
        {
            throw new ObjectDisposedException(nameof(CompiledTemplates), "The load context of the templates is unloaded.");
        }

        return (Func<TArgument, RenderContext, RenderedOutput>)_renderers.GetValue(assembly, static _ => new()).GetOrAdd((key + "/" + method, typeof(TArgument)), _ =>
        {
            var type = assembly.GetType(CodeEmitter.TypeName(key, _rootNamespace)) ?? throw new KeyNotFoundException($"There is no template '{key}'.");
            var found = type.GetMethod(method, BindingFlags.Public | BindingFlags.Static, [typeof(TArgument), typeof(RenderContext)])
                ?? throw new InvalidOperationException($"The template '{key}' has no {method} for {typeof(TArgument).Name}.");
            return found.CreateDelegate<Func<TArgument, RenderContext, RenderedOutput>>();
        });
    }
}
