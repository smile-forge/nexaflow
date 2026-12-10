namespace Nexaflow.IO.Common.Shell;

/// <summary>Whether the app is started, ready and windowless, when the user signs in.</summary>
public interface ILoginStartup
{
    /// <summary>True while the app is set to start at sign-in.</summary>
    bool IsEnabled { get; }

    /// <summary>Sets the app to start at sign-in, or not, from the next sign-in. Best effort: a failure is not the caller's.</summary>
    void Set(bool enabled);
}
