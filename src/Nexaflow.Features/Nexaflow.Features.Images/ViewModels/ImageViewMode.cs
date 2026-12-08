using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Features.Images.Services;
using Nexaflow.Localization.Formatting;
using Nexaflow.Localization;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Features.Images.Editing.Screen;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>The viewer's sub-views, selected by the toolbar's segmented toggle.</summary>
public enum ImageViewMode
{
    Carousel,   // one image at a time
    Album,      // wrapping thumbnail grid
    Explore,    // thumbnail strip on the left, selected image on the right
    Collage,    // scattered, tilted thumbnails on a pan/zoom canvas
    Compare,    // the pictures picked, side by side, zoomed together
    Timeline,   // the set by the day each picture was taken
    Map,        // where the pictures were taken, on a map of the world
}
