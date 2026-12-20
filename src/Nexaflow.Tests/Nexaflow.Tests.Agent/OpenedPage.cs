using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Microsoft.Extensions.Logging.Abstractions;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Providers.Common;
using Nexaflow.Shell.Services;
using Nexaflow.Shell.Themes;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Page = Nexaflow.Features.Common.Page;
using System.ComponentModel;
using Avalonia.Controls.Primitives;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Data;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// A page as the app opens it: made through the feature manager from its registration, drawn by the view the catalog marks as drawing
/// it, shown in a window, which is when a page reads what it shows — then asked of through the agent loop the app runs. Everything
/// happens on the suite's UI thread (<see cref="UiTurns.OnUi"/>), where a page's state changes and a tool's work is done.
/// </summary>
internal sealed class OpenedPage : IDisposable
{
    private readonly PageViews _views;
    private readonly Window    _window;

    private OpenedPage(WorkspaceRuntime runtime, Page page, PageViews views, Window window, Control view)
    {
        Runtime = runtime;
        Page    = page;
        View    = view;
        _views  = views;
        _window = window;
    }

    public WorkspaceRuntime Runtime { get; }
    public Page             Page    { get; }
    public Control          View    { get; }

    /// <summary>The page's view-model, the page the agent is handed.</summary>
    public IPageViewModel ViewModel => Page.ViewModel!;

    /// <summary>What the page tells the model of itself, as it stands.</summary>
    public string Context => ViewModel.GetContext();

    /// <summary>The tools the page itself offers the model: its own and the search a searchable page gets by being one.</summary>
    public IReadOnlyList<IClientTool> Tools => AIService.PageToolsOf(ViewModel);

    /// <summary>Opens the page of <paramref name="sample"/> and waits until it has read what it shows.</summary>
    /// <param name="runtime">The workspace runtime to open it in, for a test that has set one up — a window on it, a model in
    /// another of its rows; a fresh one when none is given.</param>
    public static async Task<OpenedPage> OpenAsync(PageSample sample, WorkspaceRuntime? runtime = null)
    {
        runtime ??= TestRuntimes.Unstarted();
        var features = runtime.FeatureManager;
        var page     = features.CreateTab(sample.PageKind, runtime, new Dictionary<string, string>(sample.Params))
                       ?? throw new AssertFailedException($"The feature manager has no page '{sample.PageKind}' for a runtime.");
        if (sample.OnDoubles is { } doubled) page.ViewModelFactory = () => doubled(runtime);

        var registry = new ViewRegistry(features.Catalog.ViewTypeFor);
        var views = new PageViews(registry,
                                  (shown, error) => throw new AssertFailedException($"The page '{shown.PageKind}' could not be shown: {error}"),
                                  NullLogger<PageViews>.Instance);
        var view = views.ViewOf(page);

        // The assistant waits for a page that is not ready by listening for it to say something changed: a page that becomes ready
        // without saying so is waited on for ever.
        var model        = page.ViewModel!;
        var readyAtFirst = model.IsContextReady;
        var announced    = false;
        if (model is INotifyPropertyChanged observable) observable.PropertyChanged += (_, _) => announced |= model.IsContextReady;

        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1200, Height = 800, Content = view };
        ViewRegistry.SetRegistry(window, registry);   // as the app's window does: a preview or a folder viewlet in the page is drawn
        window.Show();
        var opened = new OpenedPage(runtime, page, views, window, view);
        opened.Settle();

        // The read is real file IO, off the UI thread: waited for by the clock, with the dispatcher turned between looks, until the page
        // says it has read what it tells the model of itself — as the assistant waits for it before it sends a request. The first read of
        // a kind can be slow: a media engine loads its plugins on the first file it is given.
        for (var waited = 0; waited < 600 && !opened.ViewModel.IsContextReady; waited++)
        {
            await Task.Delay(50);
            opened.Settle();
        }
        Assert.IsTrue(opened.ViewModel.IsContextReady, $"The page '{sample.PageKind}' did not say it had read what it shows thirty seconds after it was shown.");
        Assert.IsTrue(readyAtFirst || announced, $"The page '{sample.PageKind}' became ready without saying so: the assistant would wait on it for ever.");
        return opened;
    }

    /// <summary>The models the workspace has besides the one asked, by the row each is in: what the tools those rows offer
    /// work with.</summary>
    public Dictionary<AiAbility, IAiProvider> Rows { get; } = [];

    /// <summary>The viewlet the file pane shows over its folder whose view-model is a <typeparamref name="T"/>.</summary>
    public T Viewlet<T>() where T : class => (T)(object)Viewlet(typeof(T).Name);

    /// <summary>The viewlet the file pane shows over its folder whose view-model is named <paramref name="viewModel"/>, as the
    /// assistant meets it.</summary>
    public IViewletAiSurface Viewlet(string viewModel) =>
        ((FileSystemViewModel)ViewModel).Viewlets.Active.Select(host => host.AiSurface)
                                        .Single(surface => surface?.GetType().Name == viewModel)!;

    /// <summary>Lets the page lay out and run what it posted to the dispatcher.</summary>
    public void Settle()
    {
        _window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        _window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Lets the page lay out until <paramref name="done"/> holds — what a gesture sets going on the view comes due over turns
    /// of the dispatcher.</summary>
    public async Task SettleUntilAsync(Func<bool> done, string because, int turns = 100)
    {
        for (var turn = 0; turn < turns && !done(); turn++)
        {
            await Task.Delay(25);
            Settle();
        }
        Assert.IsTrue(done(), because);
    }

    /// <summary>
    /// Presses the button of its view that carries <paramref name="automationId"/> as a user does, through its automation peer — which
    /// is how a click reaches the control whether it is bound to a command or handled by the view — and lets the page settle.
    /// </summary>
    public void Press(string automationId) => Press(Named<Button>(automationId), automationId);

    /// <summary>Presses the button <paramref name="automationId"/> names on the row showing <paramref name="row"/>: where a list has
    /// one for each of what it lists, the one a user reaches is the one drawn on that row.</summary>
    public void PressOnRow(string automationId, Func<object?, bool> row) =>
        Press(View.GetVisualDescendants().OfType<Button>().Single(button =>
                  AutomationProperties.GetAutomationId(button) == automationId && button.IsEffectivelyVisible && row(button.DataContext)),
              automationId);

    /// <summary>Flips the toggle of its view that carries <paramref name="automationId"/> as a user does, through its automation
    /// peer, and lets the page settle.</summary>
    public void Toggle(string automationId)
    {
        var button = Named<ToggleButton>(automationId);
        Assert.IsTrue(button.IsEffectivelyEnabled, $"{automationId} is not enabled: a user cannot press it");
        var toggle = ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IToggleProvider>();
        Assert.IsNotNull(toggle, $"{automationId} cannot be toggled");
        toggle.Toggle();
        Settle();
    }

    /// <summary>Chooses the radio button of its view that carries <paramref name="automationId"/>, as a click on it does, and lets the page settle.</summary>
    public void Choose(string automationId)
    {
        var choice = Named<RadioButton>(automationId);
        Assert.IsTrue(choice.IsEffectivelyEnabled, $"{automationId} is not enabled: a user cannot choose it");
        choice.IsChecked = true;
        Settle();
    }

    /// <summary>Moves the slider of its view that carries <paramref name="automationId"/> to <paramref name="value"/>, as a drag of its thumb
    /// does, and lets the page settle.</summary>
    public void Slide(string automationId, double value)
    {
        var slider = Named<Slider>(automationId);
        Assert.IsTrue(slider.IsEffectivelyEnabled, $"{automationId} is not enabled: a user cannot move it");
        // As a drag of its thumb does: begun, moved, and let go.
        slider.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragStartedEvent });
        slider.Value = value;
        slider.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragCompletedEvent });
        Settle();
    }

    /// <summary>Types <paramref name="text"/> into the box of its view that carries <paramref name="automationId"/>, in place of what it held,
    /// leaves the box, and lets the page settle.</summary>
    public void TypeInto(string automationId, string text)
    {
        var box = Named<TextBox>(automationId);
        Assert.IsTrue(box.IsEffectivelyEnabled, $"{automationId} is not enabled: a user cannot type in it");
        box.Text = text;
        // And leaves it, as a person moves on: a box that takes what is typed when it loses focus takes it then.
        BindingOperations.GetBindingExpressionBase(box, TextBox.TextProperty)?.UpdateSource();
        Settle();
    }

    /// <summary>Picks <paramref name="item"/> from the list of its view that carries <paramref name="automationId"/>, as a click on it does,
    /// and lets the page settle.</summary>
    public void Pick(string automationId, object item)
    {
        var list = Named<SelectingItemsControl>(automationId);
        Assert.IsTrue(list.IsEffectivelyEnabled, $"{automationId} is not enabled: a user cannot pick from it");
        list.SelectedItem = item;
        Settle();
    }

    /// <summary>Flips the toggle <paramref name="automationId"/> names on the row showing <paramref name="row"/>, as a user does, through its
    /// automation peer, and lets the page settle.</summary>
    public void ToggleOnRow(string automationId, Func<object?, bool> row)
    {
        var button = View.GetVisualDescendants().OfType<ToggleButton>().Single(toggle =>
            AutomationProperties.GetAutomationId(toggle) == automationId && toggle.IsEffectivelyVisible && row(toggle.DataContext));
        Assert.IsTrue(button.IsEffectivelyEnabled, $"{automationId} is not enabled: a user cannot press it");
        var toggle = ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IToggleProvider>();
        Assert.IsNotNull(toggle, $"{automationId} cannot be toggled");
        toggle.Toggle();
        Settle();
    }

    private void Press(Button button, string automationId)
    {
        Assert.IsTrue(button.IsEffectivelyEnabled, $"{automationId} is not enabled: a user cannot press it");
        var invoke = ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>();
        Assert.IsNotNull(invoke, $"{automationId} cannot be invoked");
        invoke.Invoke();
        Settle();
    }

    /// <summary>The control of its view that carries <paramref name="automationId"/>: what a user reaches by that name.</summary>
    public T Named<T>(string automationId) where T : Control
    {
        // What a folded group holds is drawn only once it is opened, as a person opens the groups to reach what is inside.
        while (true)
        {
            if (Reached().OfType<T>().FirstOrDefault(control => AutomationProperties.GetAutomationId(control) == automationId) is { } found)
                return found;
            var folded = Reached().OfType<Expander>().Where(group => !group.IsExpanded && group.IsEffectivelyVisible).ToList();
            if (folded.Count == 0) throw new AssertFailedException($"Nothing a user reaches on the page '{Page.PageKind}' carries {automationId}.");
            foreach (var group in folded) group.IsExpanded = true;
            Settle();
        }
    }

    /// <summary>Everything drawn of the page: its view, and what each popup of it and each button's flyout holds while open — drawn
    /// apart from the view, but as much in reach.</summary>
    private IEnumerable<Visual> Reached()
    {
        var drawn = View.GetVisualDescendants().ToList();
        var popups = drawn.OfType<Popup>().Where(popup => popup.IsOpen && popup.Child is not null).Select(popup => (Visual)popup.Child!);
        var flyouts = drawn.OfType<Button>().Select(button => button.Flyout).OfType<Flyout>().Where(flyout => flyout.IsOpen).Select(flyout => flyout.Content).OfType<Visual>();
        var attached = drawn.OfType<Control>().Select(control => FlyoutBase.GetAttachedFlyout(control)).OfType<Flyout>().Where(flyout => flyout.IsOpen).Select(flyout => flyout.Content).OfType<Visual>();
        return drawn.Concat(popups.Concat(flyouts).Concat(attached).SelectMany(open => open.GetSelfAndVisualDescendants()));
    }

    /// <summary>
    /// Asks the agent loop — the app's own, on this page — to do <paramref name="instruction"/>, answered by <paramref name="model"/>,
    /// and says what was sent to it and what came of it.
    /// </summary>
    public async Task<PageAgentRun> AskAsync(string instruction, ScriptedLlmProvider model, bool seesPictures = false, RecordingApprover? approver = null,
                                             bool hearsSound = false)
    {
        model.SupportsImages = seesPictures;
        model.SupportsAudio  = hearsSound;
        // The person asked says yes unless a test says otherwise — to a tool that asks, and to a high-risk page's contents leaving
        // the machine, which the loop asks before it sends anything.
        approver ??= new RecordingApprover { ContextReleaseResult = true };
        var service  = AgentServices.Configured(Runtime.AiService, model, [.. Rows.Select(row => (row.Key, row.Value))]);
        var response = await service.RunAgentAsync(ViewModel, instruction, includeContext: true, approver);
        Settle();
        return new PageAgentRun(response, model, approver);
    }

    public void Dispose()
    {
        _window.Close();
        _views.Release(Page);
    }
}

/// <summary>One request to the agent, and what the scripted model was sent while it was worked on.</summary>
internal sealed record PageAgentRun(AiResponse? Response, ScriptedLlmProvider Model, RecordingApprover Approver)
{
    /// <summary>How many times the model was asked to continue the conversation: a step for each answer it gave.</summary>
    public int Steps => Model.Conversations.Count;

    /// <summary>The instructions the model was given at <paramref name="step"/>: who it is, the tools it may call, and what the user is looking at.</summary>
    public string Instructions(int step = 0) => Model.SystemPrompts[step];

    /// <summary>What the model was told its call at <paramref name="step"/> answered: the message the request after it ends with.</summary>
    public string AnswerToStep(int step) => Model.Conversations[step + 1].Last(message => message.Role == LlmRole.User).Text;
}
