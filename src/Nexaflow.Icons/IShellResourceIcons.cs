namespace Nexaflow.Icons;

/// <summary>
/// Where an icon kept in a file's resources (<see cref="ShellIconRef"/>) is asked for, at an edge in pixels: answered at once when
/// it has been drawn before, otherwise handed back later on the asking thread. A request never touches the disk.
/// </summary>
public interface IShellResourceIcons
{
    /// <summary>
    /// The icon <paramref name="icon"/> names, <paramref name="pixels"/> wide, as far as it is known now. One still to be drawn is
    /// handed to <paramref name="arrived"/> on <paramref name="thread"/>, unless the returned ticket is disposed first; one the file
    /// does not hold never arrives.
    /// </summary>
    ShellIconLookup Request(ShellIconRef icon, int pixels, IAnswerThread thread, Action<ShellIconPixels> arrived);
}
