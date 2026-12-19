using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.Editing.Selection;
using Nexaflow.Features.Images.Services;
using Nexaflow.Localization.Formatting;
using Nexaflow.Localization;
using SkiaSharp;
using Nexaflow.Interaction;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Features.Images.Editing.Screen;
using Avalonia;
using Avalonia.Platform;
using System.Runtime.InteropServices;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>What the layers' menu asks of how the active layer was made.</summary>
internal enum MadeWithAsk
{
    /// <summary>Made with: the record shown.</summary>
    Show,

    /// <summary>Recall: the form that made it set up as it was.</summary>
    Recall,

    /// <summary>More like this: the form set up as it was, for a batch of variations from new seeds.</summary>
    MoreLikeThis,
}
