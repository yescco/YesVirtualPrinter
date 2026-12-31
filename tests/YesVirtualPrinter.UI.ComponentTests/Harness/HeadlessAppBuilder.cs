using Avalonia;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using YesVirtualPrinter.UI.ComponentTests.Harness;
using YesVirtualPrinter.UI.Themes;

[assembly: AvaloniaTestApplication(typeof(HeadlessAppBuilder))]

namespace YesVirtualPrinter.UI.ComponentTests.Harness;

/// <summary>
/// Configures the headless Avalonia application used by <c>UI.ComponentTests</c>.
/// </summary>
public static class HeadlessAppBuilder
{
    /// <summary>
    /// Builds the headless <see cref="AppBuilder"/> for component testing.
    /// </summary>
    /// <returns>The configured <see cref="AppBuilder"/>.</returns>
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<HeadlessTestApplication>()
            .UseSkia()
            .UseEmbeddedFonts()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = false,
            });
    }

    private sealed class HeadlessTestApplication : Application
    {
        public override void Initialize()
        {
            RequestedThemeVariant = ThemeVariant.Dark;
            Styles.Add(new FluentTheme());
            Styles.Add(new WorkbenchTheme());
        }
    }
}
