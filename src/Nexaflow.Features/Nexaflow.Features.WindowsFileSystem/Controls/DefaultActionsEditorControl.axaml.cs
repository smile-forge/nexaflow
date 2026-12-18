using System.ComponentModel;
using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.FilePane.Controls;

namespace Nexaflow.Features.WindowsFileSystem.Controls;

/// <summary>Options → Default Actions, drawn over a <see cref="DefaultActionsEditorViewModel"/>. What it does itself is put
/// the caret in the extension field as the add / edit panel opens.</summary>
[ViewFor(typeof(DefaultActionsConfig))]
public partial class DefaultActionsEditorControl : UserControl, ICustomConfigApply, IConfigChangeTracker, IShellAware
{
    private readonly DefaultActionsEditorViewModel? _model;

    public DefaultActionsEditorControl() => InitializeComponent();

    /// <summary>The Options page editing <paramref name="config"/>.</summary>
    public DefaultActionsEditorControl(DefaultActionsConfig config) : this()
    {
        _model = new DefaultActionsEditorViewModel(config);
        _model.PropertyChanged += OnModelChanged;
        DataContext = _model;
    }

    public bool HasChanges => _model?.HasChanges ?? false;

    public event EventHandler? HasChangesChanged;

    public void Apply() => _model?.Apply();

    /// <summary>The viewers offered are the file actions the runtime's features hold, found through its shell.</summary>
    public void AttachShell(IShellServices shell) => _model?.FindViewersWith(() => shell.DiscoverImplementations<IFileAction>());

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DefaultActionsEditorViewModel.HasChanges):
                HasChangesChanged?.Invoke(this, EventArgs.Empty);
                break;
            case nameof(DefaultActionsEditorViewModel.IsAdding) when _model?.IsAdding == true:
                // Once the panel is laid out: a field still hidden cannot take the focus.
                Deferred.AfterLayout(ExtensionBox, () =>
                {
                    ExtensionBox.Focus();
                    ExtensionBox.SelectAll();
                });
                break;
        }
    }
}
