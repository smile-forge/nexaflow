namespace Nexaflow.Features.Hex.Models;

/// <summary>What typing does to the bytes: nothing, put a byte in before the cursor, or replace the byte under it.</summary>
public enum HexEditMode { ReadOnly, Insert, Overwrite }

/// <summary>How the decoded pane reads the bytes. <see cref="Auto"/> sniffs a byte-order mark and falls back to ASCII.</summary>
public enum HexEncoding { Auto, Ascii, Utf8, Utf16LE, Utf16BE }
