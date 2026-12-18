namespace Nexaflow.Interaction.Grid;

/// <summary>
/// A row of a grid that heads the rows beneath it rather than being one of them — "Today", "Older" — drawn across the grid by
/// its own template. It is never selected and the keyboard passes over it; a press on it activates it, for its owner to fold or
/// open what it gathers.
/// </summary>
public interface IGridSection
{
    /// <summary>What the heading says, and what a screen reader names its row by.</summary>
    string Heading { get; }
}
