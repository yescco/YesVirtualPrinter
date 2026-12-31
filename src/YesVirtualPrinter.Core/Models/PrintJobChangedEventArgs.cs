namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Event arguments raised when a <see cref="PrintJob"/> transitions state or completes rendering.
/// </summary>
public sealed class PrintJobChangedEventArgs : EventArgs
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PrintJobChangedEventArgs"/> class.
    /// </summary>
    /// <param name="job">The updated print job snapshot.</param>
    public PrintJobChangedEventArgs(PrintJob job)
    {
        Job = job;
    }

    /// <summary>
    /// Gets the updated print job snapshot.
    /// </summary>
    public PrintJob Job { get; }
}
