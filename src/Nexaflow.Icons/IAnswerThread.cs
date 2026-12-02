namespace Nexaflow.Icons;

/// <summary>
/// The UI thread a shell answer is handed to. A toolkit gives each of its threads one instance, so the answers waiting for a
/// thread are handed over together; each is run behind that thread's input and layout.
/// </summary>
public interface IAnswerThread
{
    /// <summary>Runs <paramref name="action"/> on the thread, behind its input and layout. Callable from any thread.</summary>
    void Post(Action action);
}
