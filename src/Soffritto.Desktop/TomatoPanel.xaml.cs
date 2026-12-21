using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Soffritto.Core.Configuration;
using Soffritto.Presentation;

namespace Soffritto.Desktop;

/// <summary>
/// The garden's tomato timer in a WebView2. The page is created on first open and then stays
/// alive: closing the panel hides it without unloading it, so the timer keeps running.
/// </summary>
/// <remarks>
/// It is the WebView2CompositionControl and not the classic WebView2: that one is a native window,
/// which ignores the panel's opacity, scale and clipping and would draw on top of everything.
/// </remarks>
public partial class TomatoPanel : UserControl
{
    private static readonly Uri Address = new("https://garden.filippoitaliano.com/tomato-timer/");

    // A profile next to the exe would end up in the publish folder: it goes in the user profile,
    // where the page also finds the durations chosen last time.
    private static readonly string ProfileFolder = Path.Combine(ConfigurationFiles.DataFolder, "WebView2");

    // The page at its first attempt in the small square, in its own pixels; below 0.25 Chromium does not zoom.
    private const double MiniPageHeight = 960;
    private const double MinimumZoom = 0.25;

    private WebView2CompositionControl? view;

    public TomatoPanel()
    {
        InitializeComponent();
        Shell.CloseRequested += () => CloseRequested?.Invoke();
        PageHost.SizeChanged += (_, _) =>
        {
            PageHost.Clip = new RectangleGeometry(new Rect(PageHost.RenderSize), 16, 16);
            FitPage();
        };
    }

    /// <summary>The panel's X: the host decides how to hide it.</summary>
    public event Action? CloseRequested;

    /// <summary>The panel's paper, which the window gives its frame to.</summary>
    public PanelPage Page => Shell.Page;

    /// <summary>Creates the page on first open; later opens find it as it was.</summary>
    public async void EnsurePage()
    {
        if (view is not null)
        {
            return;
        }

        var created = new WebView2CompositionControl
        {
            CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = ProfileFolder },
        };
        view = created;
        PageHost.Children.Add(created);

        try
        {
            await created.EnsureCoreWebView2Async();
        }
        catch (Exception exception)
        {
            PageHost.Children.Remove(created);
            view = null;
            Message.Text = $"The tomato timer won't open: {exception.Message}";
            return;
        }

        // Links that would open a new window go to the default browser.
        created.CoreWebView2.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            OpenExternally(e.Uri);
        };
        created.NavigationCompleted += (_, _) => FitPage();
        created.Source = Address;
    }

    // As a small square the panel shows the whole page: no scroll bars, and zoomed out until its height
    // fits. The height is asked to the page once laid out at the first zoom, because it depends on the width.
    private async void FitPage()
    {
        if (view is not { CoreWebView2: { } page } web || PageHost.ActualHeight <= 0)
        {
            return;
        }

        var mini = FloatingHost.GetIsMini(this);
        try
        {
            await page.CallDevToolsProtocolMethodAsync("Emulation.setScrollbarsHidden", mini ? """{"hidden":true}""" : """{"hidden":false}""");
            web.ZoomFactor = mini ? Math.Max(MinimumZoom, PageHost.ActualHeight / MiniPageHeight) : 1;
            if (!mini)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
            var answer = await page.ExecuteScriptAsync("document.documentElement.scrollHeight");
            if (FloatingHost.GetIsMini(this) && double.TryParse(answer, CultureInfo.InvariantCulture, out var height) && height > MiniPageHeight)
            {
                web.ZoomFactor = Math.Max(MinimumZoom, PageHost.ActualHeight / height);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or COMException)
        {
            // The page's process is gone or still starting: the next load fits it again.
        }
    }


    private void OpenInBrowser_Click(object sender, RoutedEventArgs e) => OpenExternally(Address.ToString());

    // Like DevToolsController.OpenInBrowser: rundll32 starts outside the exe's job, so the
    // browser does not close together with the app.
    private static void OpenExternally(string url) =>
        DetachedLauncher.Start($"rundll32.exe url.dll,FileProtocolHandler {url}", Path.GetTempPath(), newConsole: false);
}
