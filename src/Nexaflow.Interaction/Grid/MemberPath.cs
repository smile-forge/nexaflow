using System.Collections.Concurrent;
using System.Reflection;

namespace Nexaflow.Interaction.Grid;

/// <summary>
/// A dotted path of properties — <c>Name</c>, <c>Owner.Name</c> — read off any object, each step's property found once per type
/// and kept, so reading it for every row of a sort costs a dictionary lookup a step.
/// </summary>
public sealed class MemberPath
{
    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> Properties = new();

    private readonly string[] _steps;

    public MemberPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = path;
        _steps = path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public string Path { get; }

    /// <summary>The value at the end of the path, or null where any step has none.</summary>
    public object? Read(object? from)
    {
        var at = from;
        foreach (var step in _steps)
        {
            if (at is null) return null;
            var property = Properties.GetOrAdd((at.GetType(), step),
                static key => key.Item1.GetProperty(key.Item2, BindingFlags.Public | BindingFlags.Instance));
            if (property is null) return null;
            at = property.GetValue(at);
        }
        return at;
    }

    /// <summary>Orders rows by the value at this path, as a header click sorts: text as the user's language orders it, ignoring case.</summary>
    public IComparer<object?> Comparer(bool ascending) => new ByMember(this, ascending);

    private sealed class ByMember(MemberPath path, bool ascending) : IComparer<object?>
    {
        public int Compare(object? x, object? y)
        {
            var order = CompareValues(path.Read(x), path.Read(y));
            return ascending ? order : -order;
        }
    }

    /// <summary>Two values as a sort orders them: nothing first, text by the user's language, anything else by its own order.</summary>
    public static int CompareValues(object? a, object? b)
    {
        if (a is null) return b is null ? 0 : -1;
        if (b is null) return 1;
        if (a is string sa && b is string sb) return string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase);
        if (a is IComparable comparable && a.GetType() == b.GetType()) return comparable.CompareTo(b);
        return string.Compare(a.ToString(), b.ToString(), StringComparison.CurrentCultureIgnoreCase);
    }
}
