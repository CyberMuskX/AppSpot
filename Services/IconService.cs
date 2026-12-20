using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AppSpot.Models;
using Drawing = System.Drawing;

namespace AppSpot.Services;

public static class IconService
{
    private static readonly ConcurrentDictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ImageSource FallbackIcon = CreateFallbackIcon();

    [Flags]
    private enum SIIGBF
    {
        SIIGBF_RESIZETOFIT = 0x00,
        SIIGBF_BIGGERSIZEOK = 0x01,
        SIIGBF_MEMORYONLY = 0x02,
        SIIGBF_ICONONLY = 0x04,
        SIIGBF_THUMBNAILONLY = 0x08,
        SIIGBF_INCACHEONLY = 0x10
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage([In] SIZE size, [In] SIIGBF flags, [Out] out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        string pszPath,
        IntPtr pbc,
        [In] ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? ppv);

    public static ImageSource GetFallbackIcon() => FallbackIcon;

    public static void PopulateIconAsync(AppEntry entry)
    {
        if (entry.Icon is not null)
            return;

        var key = !string.IsNullOrWhiteSpace(entry.IconSourcePath)
            ? entry.IconSourcePath
            : entry.LaunchTarget;

        if (Cache.TryGetValue(key, out var cached))
        {
            entry.Icon = cached;
            return;
        }

        _ = Task.Run(() =>
        {
            var icon = ExtractIcon(entry) ?? FallbackIcon;
            Cache[key] = icon;

            var app = System.Windows.Application.Current;
            if (app is not null)
            {
                app.Dispatcher.BeginInvoke(() => entry.Icon = icon);
            }
            else
            {
                entry.Icon = icon;
            }
        });
    }

    private static ImageSource? ExtractIcon(AppEntry entry)
    {
        string targetPath = !string.IsNullOrWhiteSpace(entry.IconSourcePath)
            ? entry.IconSourcePath
            : (entry.LaunchKind == LaunchKind.AppsFolderAumid
                ? $"shell:AppsFolder\\{entry.LaunchTarget}"
                : entry.LaunchTarget);

        if (string.IsNullOrWhiteSpace(targetPath))
            return null;

        // 1. Shell Item Image Factory (handles .exe, .lnk, and shell:AppsFolder\<AUMID>)
        var shellBmp = TryExtractWithShellFactory(targetPath, 48);
        if (shellBmp is not null)
            return shellBmp;

        // 2. Fallback for file paths via System.Drawing.Icon
        if (!targetPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && File.Exists(targetPath))
        {
            try
            {
                using var sysIcon = Drawing.Icon.ExtractAssociatedIcon(targetPath);
                if (sysIcon is not null)
                {
                    var source = Imaging.CreateBitmapSourceFromHIcon(
                        sysIcon.Handle,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromWidthAndHeight(48, 48));
                    source.Freeze();
                    return source;
                }
            }
            catch
            {
                // Ignore icon extraction failures.
            }
        }

        return null;
    }

    private static BitmapSource? TryExtractWithShellFactory(string parsingPath, int sizePx)
    {
        BitmapSource? result = null;
        try
        {
            var guid = typeof(IShellItemImageFactory).GUID;
            int hr = SHCreateItemFromParsingName(parsingPath, IntPtr.Zero, ref guid, out var factory);
            if (hr != 0 || factory is null)
                return null;

            try
            {
                var sz = new SIZE { cx = sizePx, cy = sizePx };
                IntPtr hBitmap = IntPtr.Zero;
                hr = factory.GetImage(sz, SIIGBF.SIIGBF_BIGGERSIZEOK | SIIGBF.SIIGBF_ICONONLY, out hBitmap);
                if (hr != 0 || hBitmap == IntPtr.Zero)
                {
                    // Retry without ICONONLY (needed for some UWP tile logos)
                    hr = factory.GetImage(sz, SIIGBF.SIIGBF_BIGGERSIZEOK, out hBitmap);
                }

                if (hr == 0 && hBitmap != IntPtr.Zero)
                {
                    try
                    {
                        var bmp = Imaging.CreateBitmapSourceFromHBitmap(
                            hBitmap,
                            IntPtr.Zero,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromWidthAndHeight(sizePx, sizePx));
                        bmp.Freeze();
                        result = bmp;
                    }
                    finally
                    {
                        NativeInterop.DeleteObject(hBitmap);
                    }
                }
            }
            finally
            {
                if (Marshal.IsComObject(factory))
                    Marshal.FinalReleaseComObject(factory);
            }
        }
        catch
        {
            result = null;
        }

        return result;
    }

    private static ImageSource CreateFallbackIcon()
    {
        var group = new DrawingGroup();
        var bg = new GeometryDrawing(
            new SolidColorBrush(Color.FromRgb(0, 120, 212)),
            null,
            new RectangleGeometry(new Rect(2, 2, 44, 44), 10, 10));
        var glyph = new GeometryDrawing(
            Brushes.White,
            null,
            Geometry.Parse("M14,14 H22 V22 H14 Z M26,14 H34 V22 H26 Z M14,26 H22 V34 H14 Z M26,26 H34 V34 H26 Z"));

        group.Children.Add(bg);
        group.Children.Add(glyph);
        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }
}
