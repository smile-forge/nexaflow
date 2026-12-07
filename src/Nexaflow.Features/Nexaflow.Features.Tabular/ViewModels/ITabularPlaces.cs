namespace Nexaflow.Features.Tabular.ViewModels;

/// <summary>
/// What the grid's row list asks of the page, which alone knows which row of the file each place shows: where a row is shown, that a place
/// is wanted, the rows at a run of places, and the first place whose cell begins with what was typed.
/// </summary>
internal interface ITabularPlaces
{
    /// <summary>Where <paramref name="row"/> of the file is shown, or -1.</summary>
    int PlaceOf(int row);

    /// <summary>The grid wants the row at <paramref name="place"/>, which is not read: the window there is read, soon.</summary>
    void Want(int place);

    /// <summary>The rows at <paramref name="count"/> places from <paramref name="first"/>, read from the file — every one of them.</summary>
    Task<IReadOnlyList<TabularRowViewModel>> ReadPlacesAsync(int first, int count, CancellationToken ct);

    /// <summary>
    /// The first place from <paramref name="from"/> on, going round past the last, whose cell in <paramref name="column"/> begins with
    /// <paramref name="prefix"/>; -1 where none does.
    /// </summary>
    Task<int> FindPlaceAsync(int column, string prefix, int from, CancellationToken ct);

    /// <summary>Orders the rows by <paramref name="column"/>, read as its type, one way or the other — a small file's, which it holds whole.</summary>
    void SortBy(int column, bool ascending);

    /// <summary>Puts the rows back in the file's own order.</summary>
    void RestoreFileOrder();
}
