using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Shell.Controls;

/// <summary>The assistant's persona: the name it goes by and its system prompt, edited here and written to the config on Apply.</summary>
[ViewFor(typeof(AiPersonaConfig))]
public partial class AiPersonaControl : UserControl, ICustomConfigApply, IConfigChangeTracker
{
    private AiPersonaConfig? _config;
    private string _originalName = string.Empty;
    private string _originalPrompt = string.Empty;
    private bool _loading;

    public AiPersonaControl() => InitializeComponent();

    /// <summary>The persona page, editing <paramref name="config"/>.</summary>
    public AiPersonaControl(AiPersonaConfig config) : this() => DataContext = config;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not AiPersonaConfig config) return;
        _config         = config;
        _loading        = true;
        NameBox.Text    = config.Name;
        PromptBox.Text  = config.SystemPrompt;
        _originalName   = config.Name;
        _originalPrompt = config.SystemPrompt;
        _loading        = false;
    }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_loading) HasChangesChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool HasChanges => _config is not null && (NameBox.Text != _originalName || PromptBox.Text != _originalPrompt);

    public event EventHandler? HasChangesChanged;

    public void Apply()
    {
        if (_config is null) return;
        _config.Name         = NameBox.Text ?? string.Empty;
        _config.SystemPrompt = PromptBox.Text ?? string.Empty;
        _originalName        = _config.Name;
        _originalPrompt      = _config.SystemPrompt;
        HasChangesChanged?.Invoke(this, EventArgs.Empty);
    }
}
