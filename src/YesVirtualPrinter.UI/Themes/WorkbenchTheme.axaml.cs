using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace YesVirtualPrinter.UI.Themes;

/// <summary>
/// Shared precision dark workbench theme defining color tokens, typography resources,
/// and compact control styles for Yes Virtual Printer.
/// </summary>
public sealed class WorkbenchTheme : Styles
{
    /// <summary>
    /// Initializes a new instance of the <see cref="WorkbenchTheme"/> class.
    /// </summary>
    public WorkbenchTheme()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
