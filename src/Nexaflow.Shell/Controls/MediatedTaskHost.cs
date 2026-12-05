using Avalonia;
using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// One user-mediated background task in the shell chrome — the activity area holds one per registration: the registration's model
/// drawn with the view marked as drawing it, a fresh view per host since a window shows its own, and its description as the tooltip.
/// </summary>
public sealed class MediatedTaskHost : ContentControl
{
    public static readonly StyledProperty<MediatedTaskRegistration?> RegistrationProperty =
        AvaloniaProperty.Register<MediatedTaskHost, MediatedTaskRegistration?>(nameof(Registration));

    public MediatedTaskRegistration? Registration
    {
        get => GetValue(RegistrationProperty);
        set => SetValue(RegistrationProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(ContentControl);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != RegistrationProperty) return;

        var registration = Registration;
        Content = registration is null ? null : new ModelHost { Model = registration.Model };
        ToolTip.SetTip(this, string.IsNullOrWhiteSpace(registration?.Description) ? null : registration.Description);
    }
}
