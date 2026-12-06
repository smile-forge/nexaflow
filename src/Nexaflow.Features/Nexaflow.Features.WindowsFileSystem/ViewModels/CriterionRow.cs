using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.WindowsFileSystem.FileActions;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;

/// <summary>
/// One file-matching rule as an Options editor edits it: what it matches by and the value, and whether the value can
/// work for that kind of rule — a field that cannot is ringed in the danger colour and holds Save back.
/// </summary>
/// <param name="typeOptions">The kinds of rule the editor offers: every kind for a viewer's mapping, extension and path
/// patterns for an external app.</param>
public sealed partial class CriterionRow(IReadOnlyList<ChoiceOption> typeOptions) : ObservableObject
{
    /// <summary>Every kind of rule a viewer's mapping can use.</summary>
    public static IReadOnlyList<ChoiceOption> AllTypes => ChoiceOption.CriteriaTypes(Enum.GetValues<CriteriaType>());

    /// <summary>The kinds an external app honours: an extension glob or a full-path glob.</summary>
    public static IReadOnlyList<ChoiceOption> ExternalAppTypes => ChoiceOption.CriteriaTypes(CriteriaType.Extension, CriteriaType.PathPattern);

    public IReadOnlyList<ChoiceOption> TypeOptions { get; } = typeOptions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    private string _typeName = nameof(CriteriaType.Extension);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    private string _value = string.Empty;

    /// <summary>False when the value cannot work for the chosen kind of rule.</summary>
    public bool IsValid => CriterionValidity.IsValid(TypeName, Value);

    public FileSelectionCriteria ToCriteria() => new()
    {
        Type  = Enum.TryParse<CriteriaType>(TypeName, out var type) ? type : CriteriaType.Extension,
        Value = Value,
    };

    public static CriterionRow From(FileSelectionCriteria criteria, IReadOnlyList<ChoiceOption> typeOptions) => new(typeOptions)
    {
        TypeName = criteria.Type.ToString(),
        Value    = criteria.Value,
    };
}
