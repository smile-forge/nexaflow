using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.FilePane;
using Nexaflow.Localization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Nexaflow.Features.WindowsFileSystem.Services;

/// <summary>One selectable double-click target for an extension in the Default Actions tab.</summary>
public sealed record DefaultActionCandidate(
    DefaultActionKind Kind, string TargetId, string Label, string Group);

/// <summary>
/// Builds the list of actions currently registered for an extension — built-in viewers, user external
/// apps, and Windows shell verbs — for the Default Actions tab. Read-only; uses process singletons, so it
/// needs no shell except the set of viewer experience-ids, read from the file actions the caller discovers via
/// <c>IShellServices.DiscoverImplementations</c>, which loads each feature as it is asked.
/// </summary>
internal static class DefaultActionResolver
{
    

    /// <summary>
    /// Experience-ids backed by a built-in <see cref="IFileAction"/> among <paramref name="actionTypes"/> — the set a candidate
    /// viewer must be in — each read from the action's static <c>StaticExperienceId</c>; never the root every file takes (the
    /// commands on any file) nor a dynamic action whose id is null.
    /// </summary>
    public static IReadOnlyCollection<string> ViewerExperienceIds(IEnumerable<Type> actionTypes)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in actionTypes)
        {
            if (t.IsAbstract || t.IsInterface || !typeof(IFileAction).IsAssignableFrom(t)) continue;
            var id = t.GetProperty("StaticExperienceId",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null) as string;
            if (!string.IsNullOrEmpty(id) && id != FileMapManager.EveryFileExperience) set.Add(id);
        }
        return set;
    }

    public static IReadOnlyList<DefaultActionCandidate> CandidatesFor(
        string extension, IReadOnlyCollection<string> viewerExperienceIds)
    {
        var ext = NormalizeDotExt(extension);
        var list = new List<DefaultActionCandidate>();
        if (string.IsNullOrEmpty(ext)) return list;

        // ── Internal viewers: experiences that apply to the extension and are backed by a real viewer — and, for any
        // extension, text and bytes, which a type nothing claims opens as.
        var applicable = FileMapManager.Instance.GetExperiencesForFile(FileSubject.ByName("dummy" + ext))
            .Concat([DefaultFileOpener.TextExperience, DefaultFileOpener.BytesExperience]);
        foreach (var expId in applicable.Where(id => id != FileMapManager.EveryFileExperience && viewerExperienceIds.Contains(id))
                                        .Distinct(StringComparer.OrdinalIgnoreCase)
                                        .OrderBy(id => id, StringComparer.OrdinalIgnoreCase))
            list.Add(new DefaultActionCandidate(DefaultActionKind.InternalViewer, expId, Pretty(expId),
                                                Str.Get("WindowsFileSystem.DefaultActions.GroupInternal")));

        // ── External apps that match the extension.
        var entry = new FilePaneItem { Name = "dummy" + ext, Path = @"C:\dummy" + ext, IsFolder = false };
        foreach (var app in ExternalAppRegistry.Instance.MatchingApps([entry]))
            if (!string.IsNullOrEmpty(app.Id))
                list.Add(new DefaultActionCandidate(DefaultActionKind.ExternalApp, app.Id, app.DisplayName,
                                                    Str.Get("WindowsFileSystem.DefaultActions.GroupExternal")));

        // ── Windows shell verbs registered for the type.
        var info = ShellTypeResolver.Resolve(ext);
        if (info is not null)
            foreach (var v in info.Verbs)
                list.Add(new DefaultActionCandidate(DefaultActionKind.WindowsVerb, v.Verb,
                                                    Str.Format("WindowsFileSystem.DefaultActions.WindowsVerbFormat", v.FriendlyName),
                                                    Str.Get("WindowsFileSystem.DefaultActions.GroupWindows")));

        return list;
    }

    /// <summary>"pdf" / ".pdf" / "*.pdf" → ".pdf"; "" when nothing usable.</summary>
    private static string NormalizeDotExt(string ext)
    {
        var e = ext.Trim();
        if (e.StartsWith("*.")) e = e[1..];          // "*.pdf" → ".pdf"
        else if (!e.StartsWith('.')) e = "." + e;    // "pdf"   → ".pdf"
        return e is "." ? string.Empty : e.ToLowerInvariant();
    }

    /// <summary>"/text/code" → "Text › Code"; a readable label without needing action instances.</summary>
    private static string Pretty(string experienceId) =>
        string.Join(" › ", experienceId.Trim('/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..]));
}
