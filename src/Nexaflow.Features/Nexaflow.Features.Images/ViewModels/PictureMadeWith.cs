using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Interaction;
using Nexaflow.Localization;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>One line of how a picture was made, as the Made with flyout lists it.</summary>
public sealed record MadeWithRow(string Label, string Value);

/// <summary>
/// Made with: how the picture shown — or a canvas's active layer — was made, in plain words, with Recall, which sets up the form
/// that makes that kind of picture as it was, and Copy prompt.
/// </summary>
public sealed partial class PictureMadeWith : ObservableObject
{
    private readonly IShellServices? _shell;
    private readonly Action<MadeWith, bool> _recall;

    /// <param name="recall">Sets up the form that makes the picture's kind as it was made — for a batch of variations from new seeds
    /// where the second argument says so (More like this).</param>
    internal PictureMadeWith(IShellServices? shell, Action<MadeWith, bool> recall)
    {
        _shell  = shell;
        _recall = recall;
    }

    /// <summary>The record shown; null where the picture or layer carries none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecord))]
    [NotifyCanExecuteChangedFor(nameof(RecallCommand), nameof(MoreLikeThisCommand), nameof(CopyPromptCommand))]
    private MadeWith? _record;

    public bool HasRecord => Record is not null;

    /// <summary>The flyout is open.</summary>
    [ObservableProperty] private bool _isOpen;

    /// <summary>The record, line by line.</summary>
    public ObservableCollection<MadeWithRow> Rows { get; } = [];

    partial void OnRecordChanged(MadeWith? value)
    {
        Rows.Clear();
        if (value is null)
        {
            IsOpen = false;
            return;
        }
        foreach (var row in RowsOf(value)) Rows.Add(row);
    }

    /// <summary>The form that makes this kind of picture, set up as the record says.</summary>
    [RelayCommand(CanExecute = nameof(HasRecord))]
    private void Recall() => Ask(batch: false);

    /// <summary>More like this: the form set up as the record says, for as many variations as the model draws at once, from new seeds.</summary>
    [RelayCommand(CanExecute = nameof(HasRecord))]
    private void MoreLikeThis() => Ask(batch: true);

    private void Ask(bool batch)
    {
        if (Record is not { } made) return;
        IsOpen = false;
        _recall(made, batch);
    }

    [RelayCommand(CanExecute = nameof(HasRecord))]
    private async Task CopyPrompt()
    {
        if (Record is not { } made || _shell is null) return;
        if (await _shell.Clipboard.WriteAsync(ComposedPayload.OfText(made.Prompt))) _shell.ShowNotification(Str.Get("Images.Made.PromptCopied"));
    }

    /// <summary>The record in plain words: what kind of making it was, what was asked, and what the model drew with.</summary>
    internal static IReadOnlyList<MadeWithRow> RowsOf(MadeWith made)
    {
        var rows = new List<MadeWithRow>
        {
            new(Str.Get("Images.Made.How"), Str.Get($"Images.Made.Kind.{made.Kind}")),
            new(made.Kind is MakingKind.Drawn or MakingKind.Layer ? Str.Get("Images.Made.Prompt") : Str.Get("Images.Made.Instruction"), made.Prompt),
        };
        if (made.NegativePrompt is { Length: > 0 } keptOut) rows.Add(new(Str.Get("Images.Made.KeptOut"), keptOut));
        rows.Add(new(Str.Get("Images.Made.Model"), made.Model.Foreign ? Str.Format("Images.Made.ForeignFormat", made.Model.Name) : made.Model.Name));
        if (made.Width > 0 && made.Height > 0) rows.Add(new(Str.Get("Images.Made.Size"), $"{made.Width} × {made.Height}"));
        if (made.Seed is { } seed) rows.Add(new(Str.Get("Images.Made.Seed"), seed.ToString(CultureInfo.CurrentCulture)));
        if (made.Steps is { } steps) rows.Add(new(Str.Get("Images.Generate.Steps"), Owned(steps.ToString(CultureInfo.CurrentCulture), made.StepsOwn)));
        if (made.Guidance is { } guidance) rows.Add(new(Str.Get("Images.Generate.Guidance"), Owned(guidance.ToString("0.##", CultureInfo.CurrentCulture), made.GuidanceOwn)));
        if (made.Lora is { Length: > 0 } lora)
            rows.Add(new(Str.Get("Images.Generate.Lora"), made.LoraStrength is { } strength
                ? Str.Format("Images.Made.LoraAtFormat", lora, strength.ToString("0.##", CultureInfo.CurrentCulture))
                : lora));
        if (made.Batch is not null && made.Count > 1)
            rows.Add(new(Str.Get("Images.Made.Batch"), Str.Format("Images.Made.BatchFormat", made.Index + 1, made.Count)));
        if (made.Made != default)
            rows.Add(new(Str.Get("Images.Made.When"), made.Made.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
        return rows;
    }

    /// <summary>How a picture was made, in a sentence for the assistant: the kind, the model, the prompt cut short and the seed.</summary>
    internal static string BriefOf(MadeWith made)
    {
        var prompt = made.Prompt.ReplaceLineEndings(" ");
        if (prompt.Length > 120) prompt = prompt[..119] + "…";
        var seed = made.Seed is { } given ? string.Create(CultureInfo.InvariantCulture, $", seed {given}") : string.Empty;
        return $"{made.Kind.ToString().ToLowerInvariant()} by {made.Model.Name} from \"{prompt}\"{seed}";
    }

    private static string Owned(string value, bool own) => own ? Str.Format("Images.Made.ModelsOwnFormat", value) : value;
}
