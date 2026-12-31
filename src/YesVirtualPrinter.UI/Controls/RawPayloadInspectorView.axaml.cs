using Avalonia.Controls;

namespace YesVirtualPrinter.UI.Controls;

/// <summary>
/// Inspector control displaying raw print payload bytes in Hex or Text mode with replay and export actions.
/// </summary>
public partial class RawPayloadInspectorView : UserControl
{
    /// <summary>
    /// Initializes a new instance of the <see cref="RawPayloadInspectorView"/> class.
    /// </summary>
    public RawPayloadInspectorView()
    {
        InitializeComponent();
    }
}
