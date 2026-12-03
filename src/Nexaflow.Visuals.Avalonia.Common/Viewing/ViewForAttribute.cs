namespace Nexaflow.Visuals.Avalonia.Common.Viewing;

/// <summary>
/// Marks a view as the one that draws <see cref="ModelType"/>. The model is whatever a contract hands out to be shown (a
/// page's view-model, a preview, a viewlet), and it knows nothing of the view: which toolkit draws it, and how, is decided
/// here, on the view's side, so the same model is drawn by the WPF view marked for it there and by the Avalonia view marked
/// for it here.
/// <para>
/// The view takes the model in its one constructor that takes a model, of whatever accessibility. A model whose own type no
/// view names is drawn by the view of the nearest type it derives from.
/// </para>
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ViewForAttribute(Type modelType) : Attribute
{
    public Type ModelType { get; } = modelType;
}
