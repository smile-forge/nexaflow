using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Nexaflow.Features.Common;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Features.Projects.Views;

/// <summary>The colours and words the Projects views draw a model's values in.</summary>
public static class ProjectConverters
{
    /// <summary>A <c>Swatch.*</c> key → its brush in the theme's shared bank (grey for a key the bank has not).</summary>
    public static readonly IValueConverter SwatchBrush = new FuncValueConverter<string?, IBrush>(SwatchPalette.Resolve);

    /// <summary>A <c>Swatch.*</c> key → its hue's name, in the user's language.</summary>
    public static readonly IValueConverter SwatchName =
        new FuncValueConverter<string?, string>(key => key is null ? string.Empty : SwatchPalette.HueName(key));

    /// <summary>A <see cref="ProjectBucket"/> ↔ the index of its tab, the tabs standing in the enum's order.</summary>
    public static readonly IValueConverter BucketTab = new BucketTabConverter();

    private sealed class BucketTabConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is ProjectBucket bucket ? (int)bucket : -1;

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is int index && Enum.IsDefined(typeof(ProjectBucket), index) ? (ProjectBucket)index : BindingOperations.DoNothing;
    }

    /// <summary>A completion criterion's status → its word, from the language pack.</summary>
    public static readonly IValueConverter CriterionWord = new FuncValueConverter<CompletionStatus, string>(status => status switch
    {
        CompletionStatus.Should   => Str.Get("Projects.Detail.Criterion.Should"),
        CompletionStatus.Shouldnt => Str.Get("Projects.Detail.Criterion.Shouldnt"),
        CompletionStatus.Done     => Str.Get("Projects.Detail.Criterion.Done"),
        _                         => Str.Get("Projects.Detail.Criterion.Faulted"),
    });

    /// <summary>Who an item is for → the word for them, from the language pack.</summary>
    public static readonly IValueConverter AssigneeWord = new FuncValueConverter<BacklogAssignee, string>(ProjectWords.Assignee);

    /// <summary>A group of the project's memory → its name, from the language pack.</summary>
    public static readonly IValueConverter GroupWord = new FuncValueConverter<NoteGroup, string>(ProjectWords.Group);
}
