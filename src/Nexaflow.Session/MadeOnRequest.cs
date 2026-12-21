namespace Nexaflow.Session;

/// <summary>
/// A service of <see cref="ProviderManager"/>'s made the first time something asks for it — a provider built with it, or
/// <see cref="ProviderManager.Service{T}"/> — rather than when the session starts: what only the models on this machine need,
/// such as its graphics cards probed, waits for one of them to be used, and a workspace whose models all run elsewhere never
/// makes it.
/// </summary>
public sealed class MadeOnRequest<T>(Func<T> make) : IMadeOnRequest where T : class
{
    private readonly Lazy<T> _made = new(make, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The service, made now if it was not yet.</summary>
    public T Value => _made.Value;

    Type IMadeOnRequest.Made => typeof(T);

    object IMadeOnRequest.Value => Value;
}

/// <summary>A service made on request, as <see cref="ProviderManager"/> reads one among its services.</summary>
public interface IMadeOnRequest
{
    /// <summary>What it makes.</summary>
    Type Made { get; }

    /// <summary>The service, made now if it was not yet.</summary>
    object Value { get; }
}
