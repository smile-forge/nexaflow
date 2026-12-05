namespace Nexaflow.Shell.Platform;

/// <summary>Lets the instance a launch is forwarded to bring its window to the front, which a background process may not do
/// unless the foreground one allows it.</summary>
public interface IForegroundHandoff
{
    void AllowAny();
}
