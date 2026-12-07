using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Features.Images.Editing.Screen;
using Nexaflow.Features.Images.Services;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>What a press on the edit canvas does in the markup panel.</summary>
public enum MarkupTool
{
    Select,
    Arrow,
    Box,
    Text,
    Pen,
    Highlighter,
}
