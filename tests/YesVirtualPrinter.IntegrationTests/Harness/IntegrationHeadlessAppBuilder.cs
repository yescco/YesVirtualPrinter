using Avalonia;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using YesVirtualPrinter.IntegrationTests.Harness;
using YesVirtualPrinter.UI.Themes;

[assembly: AvaloniaTestApplication(typeof(IntegrationHeadlessAppBuilder))]

namespace YesVirtualPrinter.IntegrationTests.Harness;

/// <summary>
/// Configures the headless Avalonia application used by <c>IntegrationTests</c>.
/// </summary>
public static class IntegrationHeadlessAppBuilder
{
    /// <summary>
    /// Builds the headless <see cref="AppBuilder"/> for full workbench integration tests.
    /// </summary>
    /// <returns>The configured <see cref="AppBuilder"/>.</returns>
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<HeadlessIntegrationApplication>()
            .UseSkia()
            .UseEmbeddedFonts()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = false,
            });
    }

    private sealed class HeadlessIntegrationApplication : Application
    {
        public override void Initialize()
        {
            RequestedThemeVariant = ThemeVariant.Dark;
            Styles.Add(new FluentTheme());
            Styles.Add(new WorkbenchTheme());
        }
    }
}
