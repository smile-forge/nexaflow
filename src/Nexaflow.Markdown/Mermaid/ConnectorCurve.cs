namespace Nexaflow.Markdown.Mermaid;

/// <summary>How a diagram's connectors run along the route its layout gives them.</summary>
public enum ConnectorCurve
{
    /// <summary>Straight from point to point — <c>curve: linear</c>.</summary>
    Straight,

    /// <summary>
    /// Straight runs, each corner turned by a short arc: what a diagram draws where it asks for no curve of its own. It keeps to the
    /// route the layout chose, never bows past a corner, and runs straight into what it meets — what a flowchart, a class or a state
    /// diagram reads best as.
    /// </summary>
    Rounded,

    /// <summary>A B-spline over the route, sweeping within its corners rather than through them — Mermaid's <c>curve: basis</c>, and what a mind map's branches read best as.</summary>
    Spline,

    /// <summary>
    /// Through every point of the route, bending as it goes and running straight out of the first and into the last, as a pen would —
    /// what <c>look: handDrawn</c> asks for.
    /// </summary>
    Hand,
}

/// <summary>What a diagram's front matter asks of its connectors' curve.</summary>
public static class ConnectorCurves
{
    /// <summary>
    /// The curve <paramref name="config"/> asks for under <c>config: <paramref name="diagram"/>:</c>'s <c>curve</c>, or — where it names
    /// none — what <c>look</c> asks for: <c>handDrawn</c> draws by hand, and anything else draws <paramref name="usual"/>, the curve the
    /// diagram reads best in.
    /// </summary>
    public static ConnectorCurve Read(MermaidConfig config, string diagram, ConnectorCurve usual = ConnectorCurve.Rounded)
    {
        var look = config.Value("look") ?? config.Shared.Value("look");
        var drawn = string.Equals(look, "handDrawn", StringComparison.OrdinalIgnoreCase) ? ConnectorCurve.Hand : usual;
        return Named(config.Diagram(diagram).Value("curve"), drawn);
    }

    /// <summary>
    /// The curve Mermaid's name <paramref name="curve"/> stands for: <c>linear</c> straight, <c>basis</c> a spline, <c>catmullRom</c>,
    /// <c>cardinal</c> and <c>natural</c> — which pass through every point — by hand, <c>rounded</c> rounded; <paramref name="otherwise"/>
    /// for no name, or one with no curve of its own here.
    /// </summary>
    public static ConnectorCurve Named(string? curve, ConnectorCurve otherwise) => curve?.Trim().ToLowerInvariant() switch
    {
        "linear" => ConnectorCurve.Straight,
        "basis" => ConnectorCurve.Spline,
        "catmullrom" or "cardinal" or "natural" => ConnectorCurve.Hand,
        "rounded" => ConnectorCurve.Rounded,
        _ => otherwise,
    };
}
