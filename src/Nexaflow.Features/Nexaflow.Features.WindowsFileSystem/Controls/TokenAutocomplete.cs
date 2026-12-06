using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Features.WindowsFileSystem.Model;

namespace Nexaflow.Features.WindowsFileSystem.Controls;

/// <summary>
/// A launch field that offers to complete what is being typed: <c>#</c> opens the file tokens, <c>%</c> the environment
/// variables, narrowing as more is typed. Up and Down move through them, Tab or Enter takes one, Escape puts them away.
/// Switch it on with <c>controls:TokenAutocomplete.IsEnabled="True"</c>; what matches is <see cref="TokenCompletions"/>'.
/// </summary>
public static class TokenAutocomplete
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<TextBox, bool>("IsEnabled", typeof(TokenAutocomplete));

    public static bool GetIsEnabled(TextBox box) => box.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(TextBox box, bool value) => box.SetValue(IsEnabledProperty, value);

    private static readonly AttachedProperty<Completion?> CompletionProperty =
        AvaloniaProperty.RegisterAttached<TextBox, Completion?>("Completion", typeof(TokenAutocomplete));

    static TokenAutocomplete()
    {
        IsEnabledProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            box.GetValue(CompletionProperty)?.Detach();
            box.SetValue(CompletionProperty, e.NewValue is true ? new Completion(box) : null);
        });
    }

    /// <summary>One field's offer: what started it, where, and the list it shows.</summary>
    private sealed class Completion
    {
        private readonly TextBox _box;
        private readonly ListBox _list = new() { MinWidth = 180, MaxHeight = 220, Classes = { "plain" } };
        private readonly Flyout _flyout;
        private char _trigger;
        private int _anchor;   // the caret just after the trigger
        private bool _open;

        public Completion(TextBox box)
        {
            _box = box;
            _flyout = new Flyout
            {
                Content   = _list,
                Placement = PlacementMode.BottomEdgeAlignedLeft,
                ShowMode  = FlyoutShowMode.Transient,
            };
            _flyout.Closed += (_, _) => _open = false;
            _list.Tapped += (_, _) => Commit();

            _box.TextChanged += OnTextChanged;
            _box.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            _box.LostFocus += OnLostFocus;
        }

        public void Detach()
        {
            Close();
            _box.TextChanged -= OnTextChanged;
            _box.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
            _box.LostFocus -= OnLostFocus;
        }

        private void OnLostFocus(object? sender, RoutedEventArgs e)
        {
            // The list taking the pointer is not the field being left.
            if (!_list.IsPointerOver) Close();
        }

        private void OnTextChanged(object? sender, TextChangedEventArgs e)
        {
            var text  = _box.Text ?? string.Empty;
            var caret = Math.Min(_box.CaretIndex, text.Length);

            // A fresh trigger: the character just before the caret starts a completion.
            if (!_open && caret > 0 && TokenCompletions.IsTrigger(text[caret - 1]))
            {
                Open(text[caret - 1], caret);
                return;
            }

            if (!_open) return;

            // The caret went back past where the completion started (Home, say), or a character ended it.
            if (caret < _anchor) { Close(); return; }
            var prefix = text[_anchor..caret];
            if (prefix.Length > 0 && !TokenCompletions.Continues(prefix[^1], _trigger)) { Close(); return; }

            Offer(prefix);
        }

        private void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (!_open) return;

            switch (e.Key)
            {
                case Key.Down:
                    if (_list.ItemCount > 0) _list.SelectedIndex = Math.Min(_list.SelectedIndex + 1, _list.ItemCount - 1);
                    e.Handled = true;
                    break;
                case Key.Up:
                    if (_list.ItemCount > 0) _list.SelectedIndex = Math.Max(_list.SelectedIndex - 1, 0);
                    e.Handled = true;
                    break;
                case Key.Tab:
                case Key.Enter:
                    Commit();
                    e.Handled = true;
                    break;
                case Key.Escape:
                    Close();
                    e.Handled = true;
                    break;
            }
        }

        private void Open(char trigger, int anchor)
        {
            _trigger = trigger;
            _anchor  = anchor;
            if (!Offer(string.Empty)) return;
            _open = true;
            _flyout.ShowAt(_box);
        }

        /// <summary>Shows what <paramref name="prefix"/> may complete to; false, and put away, when nothing does.</summary>
        private bool Offer(string prefix)
        {
            var matches = TokenCompletions.Matching(_trigger, prefix);
            _list.ItemsSource = matches;
            if (matches.Count == 0) { Close(); return false; }
            _list.SelectedIndex = 0;
            return true;
        }

        private void Close()
        {
            if (_open) _flyout.Hide();
            _open = false;
        }

        /// <summary>Puts the chosen completion in place of what was typed after the trigger.</summary>
        private void Commit()
        {
            if (!_open || _list.SelectedItem is not string chosen) { Close(); return; }

            var text  = _box.Text ?? string.Empty;
            var caret = Math.Min(_box.CaretIndex, text.Length);
            if (caret < _anchor) { Close(); return; }

            Close();
            _box.Text = text.Remove(_anchor, caret - _anchor).Insert(_anchor, chosen);
            _box.CaretIndex = _anchor + chosen.Length;
            _box.Focus();
        }
    }
}
