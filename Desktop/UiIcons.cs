using AgentRally.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using AvaloniaPath = Avalonia.Controls.Shapes.Path;

namespace Desktop;

internal static class UiIcons
{
    // Clean 24x24 outline vector icon paths (1.75px round stroke, Fluent/Lucide style).
    public const string Folder = "M3 7a2 2 0 0 1 2-2h4.2a1.5 1.5 0 0 1 1.1.48L11.8 7H19a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7Z";
    public const string FolderAdd = "M3 7a2 2 0 0 1 2-2h4.2a1.5 1.5 0 0 1 1.1.48L11.8 7H19a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7Z M12 10.5v5 M9.5 13h5";
    public const string List = "M4 6.5h.01 M8.5 6.5H20 M4 12h.01 M8.5 12H20 M4 17.5h.01 M8.5 17.5H20";
    public const string Search = "M17 10.5A6.5 6.5 0 1 0 4 10.5A6.5 6.5 0 1 0 17 10.5Z M15.3 15.3L20 20";
    public const string Pin = "M14.5 3.5L20.5 9.5L19 11L17 10.5L13.5 14L14 16.5L12.5 18L6 11.5L7.5 10L10 10.5L13.5 7L13 5L14.5 3.5Z M9.25 14.75L4 20";
    public const string Chat = "M4 6.5A2.5 2.5 0 0 1 6.5 4h11A2.5 2.5 0 0 1 20 6.5v8a2.5 2.5 0 0 1-2.5 2.5H9.5L5 20.5V17A2.5 2.5 0 0 1 4 14.5V6.5Z M8.5 9.5h7 M8.5 12.75h4.5";
    public const string Copy = "M9 9h9a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H9a2 2 0 0 1-2-2v-8a2 2 0 0 1 2-2Z M15 9V6a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v8a2 2 0 0 0 2 2h1";
    public const string Sync = "M19 9A7.5 7.5 0 0 0 6.2 7.2L4.5 9 M4.5 4.8V9H8.7 M5 15A7.5 7.5 0 0 0 17.8 16.8L19.5 15 M19.5 19.2V15H15.3";
    public const string More = "M6 12h.01 M12 12h.01 M18 12h.01";
    public const string Plug = "M20 4L17 7 M4 20L7 17 M8.5 8.5L15.5 15.5 M9.5 9.5L12.2 6.8A3.2 3.2 0 0 1 16.7 6.8L17.2 7.3A3.2 3.2 0 0 1 17.2 11.8L14.5 14.5 M14.5 14.5L11.8 17.2A3.2 3.2 0 0 1 7.3 17.2L6.8 16.7A3.2 3.2 0 0 1 6.8 12.2L9.5 9.5";
    public const string Settings = "M10.33 5.3 L10.67 3.1 L13.33 3.1 L13.67 5.3 L16.96 7.21 L19.04 6.4 L20.37 8.7 L18.63 10.1 L18.63 13.9 L20.37 15.3 L19.04 17.6 L16.96 16.79 L13.67 18.7 L13.33 20.9 L10.67 20.9 L10.33 18.7 L7.04 16.79 L4.96 17.6 L3.63 15.3 L5.37 13.9 L5.37 10.1 L3.63 8.7 L4.96 6.4 L7.04 7.21 Z M15 12 A3 3 0 1 0 9 12 A3 3 0 1 0 15 12 Z";
    public const string ArrowLeft = "M19 12H5 M11 6L5 12L11 18";
    public const string Palette = "M12 3a9 9 0 0 0 0 18h1.5a2.2 2.2 0 0 0 2.2-2.2c0-.6-.2-1.1-.6-1.5a1.2 1.2 0 0 1 .9-2h2A3 3 0 0 0 21 12.3C21 7.2 17 3 12 3Z M8 11h.01 M10.5 7.5h.01 M14.5 7.5h.01 M17 11h.01";
    public const string Apps = "M5.5 4h3A1.5 1.5 0 0 1 10 5.5v3A1.5 1.5 0 0 1 8.5 10h-3A1.5 1.5 0 0 1 4 8.5v-3A1.5 1.5 0 0 1 5.5 4Z M15.5 4h3A1.5 1.5 0 0 1 20 5.5v3A1.5 1.5 0 0 1 18.5 10h-3A1.5 1.5 0 0 1 14 8.5v-3A1.5 1.5 0 0 1 15.5 4Z M5.5 14h3A1.5 1.5 0 0 1 10 15.5v3A1.5 1.5 0 0 1 8.5 20h-3A1.5 1.5 0 0 1 4 18.5v-3A1.5 1.5 0 0 1 5.5 14Z M15.5 14h3A1.5 1.5 0 0 1 20 15.5v3A1.5 1.5 0 0 1 18.5 20h-3A1.5 1.5 0 0 1 14 18.5v-3A1.5 1.5 0 0 1 15.5 14Z";
    public const string Shield = "M12 3l7 3v5.5c0 4.5-3 8.2-7 9.5-4-1.3-7-5-7-9.5V6l7-3Z";
    public const string Info = "M21 12A9 9 0 1 0 3 12A9 9 0 1 0 21 12Z M12 11.2v4.8 M12 8h.01";

    public static StreamGeometry FolderGeo { get; } = StreamGeometry.Parse(Folder);
    public static StreamGeometry FolderAddGeo { get; } = StreamGeometry.Parse(FolderAdd);
    public static StreamGeometry ListGeo { get; } = StreamGeometry.Parse(List);
    public static StreamGeometry SearchGeo { get; } = StreamGeometry.Parse(Search);
    public static StreamGeometry PinGeo { get; } = StreamGeometry.Parse(Pin);
    public static StreamGeometry ChatGeo { get; } = StreamGeometry.Parse(Chat);
    public static StreamGeometry CopyGeo { get; } = StreamGeometry.Parse(Copy);
    public static StreamGeometry SyncGeo { get; } = StreamGeometry.Parse(Sync);
    public static StreamGeometry MoreGeo { get; } = StreamGeometry.Parse(More);
    public static StreamGeometry SettingsGeo { get; } = StreamGeometry.Parse(Settings);
    public static StreamGeometry ArrowLeftGeo { get; } = StreamGeometry.Parse(ArrowLeft);

    static readonly StreamGeometry DefaultGeo = StreamGeometry.Parse(ThemeTokens.DefaultAgentIconData);
    static readonly Dictionary<string, Bitmap?> AgentIcons = new(StringComparer.OrdinalIgnoreCase);

    public static StreamGeometry ForRow(RowIcon icon) => icon switch
    {
        RowIcon.Pin => PinGeo,
        RowIcon.Chat => ChatGeo,
        _ => FolderGeo
    };

    public static Control Glyph(string pathData, double size, IBrush stroke)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new AvaloniaPath
        {
            Data = StreamGeometry.Parse(pathData),
            Stroke = stroke,
            StrokeThickness = 1.75,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round
        });
        return new Viewbox
        {
            Child = canvas,
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    static readonly string AssetAssembly = typeof(UiIcons).Assembly.GetName().Name ?? "AgentRally";

    static Bitmap? AgentBitmap(string id)
    {
        if (AgentIcons.TryGetValue(id, out var cached)) return cached;
        if (string.IsNullOrEmpty(id) || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
            return null;

        var uri = new Uri($"avares://{AssetAssembly}/Assets/Agents/{id.ToLowerInvariant()}.png");
        if (!AssetLoader.Exists(uri)) return AgentIcons[id] = null;
        using var stream = AssetLoader.Open(uri);
        return AgentIcons[id] = new Bitmap(stream);
    }

    public static WindowIcon? AppWindowIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri($"avares://{AssetAssembly}/Assets/app.ico"));
            return new WindowIcon(stream);
        }
        catch { return null; }
    }

    public static Control AssistantIcon(string id, double size, Func<string, IBrush> paint, string monoBrush = "Ink")
    {
        if (AgentBitmap(id) is { } bmp)
        {
            var image = new Image
            {
                Source = bmp,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
            return image;
        }

        Geometry geometry;
        IBrush fill;
        if (AgentRegistry.TryGet(id, out var adapter) && adapter!.IconPathData.Length > 0)
        {
            geometry = StreamGeometry.Parse(adapter.IconPathData);
            fill = adapter.IconColor.Length > 0 ? Brush.Parse(adapter.IconColor) : paint(monoBrush);
        }
        else
        {
            geometry = DefaultGeo;
            fill = paint(monoBrush);
        }

        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new AvaloniaPath { Data = geometry, Fill = fill });
        return new Viewbox
        {
            Child = canvas,
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center
        };
    }
}
