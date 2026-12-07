using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;

namespace Nexaflow.Interaction.Grid;

/// <summary>
/// A dotted path of properties — <c>Name</c>, <c>Owner.Name</c> — read off any object. Each step is compiled, once per type it
/// meets, into a delegate that reads the property directly, so reading it for every row of a sort costs what a property read
/// costs rather than what reflection does.
/// </summary>
public sealed class MemberPath
{
    private static readonly ConcurrentDictionary<(Type, string), Func<object, object?>?> Readers = new();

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
            var read = Readers.GetOrAdd((at.GetType(), step), static key => Compile(key.Item1, key.Item2));
            if (read is null) return null;
            at = read(at);
        }
        return at;
    }

    /// <summary>A delegate reading <paramref name="name"/> off an instance of <paramref name="type"/>; null where it has no such property.</summary>
    private static Func<object, object?>? Compile(Type type, string name)
    {
        if (type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance) is not { CanRead: true } property
            || property.GetIndexParameters().Length > 0)
            return null;

        var instance = Expression.Parameter(typeof(object), "row");
        var read = Expression.Property(Expression.Convert(instance, type), property);
        return Expression.Lambda<Func<object, object?>>(Expression.Convert(read, typeof(object)), instance).Compile();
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
