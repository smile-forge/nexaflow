namespace Nexaflow.Fonts;

/// <summary>Where one table of a face sits in the file that holds it.</summary>
public readonly record struct SfntTable(uint Tag, uint Checksum, int Offset, int Length);
