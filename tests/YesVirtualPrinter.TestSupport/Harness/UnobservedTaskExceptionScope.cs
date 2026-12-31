using System.Collections.Concurrent;

namespace YesVirtualPrinter.TestSupport.Harness;

/// <summary>
/// Captures <see cref="TaskScheduler.UnobservedTaskException"/> notifications across a test scope
/// and surfaces any unobserved exceptions upon flush.
/// </summary>
public sealed class UnobservedTaskExceptionScope : IDisposable
{
    private readonly ConcurrentQueue<Exception> _exceptions = new();
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="UnobservedTaskExceptionScope"/> class
    /// and subscribes to <see cref="TaskScheduler.UnobservedTaskException"/>.
    /// </summary>
    public UnobservedTaskExceptionScope()
    {
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    /// <summary>
    /// Forces finalization of pending unreferenced tasks, detaches the handler,
    /// and throws an <see cref="AggregateException"/> if any unobserved task exceptions were captured.
    /// </summary>
    /// <exception cref="AggregateException">Thrown when one or more unobserved task exceptions occurred.</exception>
    public void FlushAndAssertClean()
    {
        if (!_disposed)
        {
            // Trigger finalizers while the handler is still subscribed so unreferenced faulted tasks are observed.
#pragma warning disable S1215 // Explicit GC is required by the unobserved-task-exception guard to flush pending task finalizers.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
#pragma warning restore S1215

            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
            _disposed = true;
        }

        List<Exception> captured = [];
        while (_exceptions.TryDequeue(out Exception? exception))
        {
            captured.Add(exception);
        }

        if (captured.Count > 0)
        {
            throw new AggregateException(
                "One or more unobserved task exceptions occurred during test execution.",
                captured);
        }
    }

    /// <summary>
    /// Detaches from <see cref="TaskScheduler.UnobservedTaskException"/> if not already flushed.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        _disposed = true;
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _exceptions.Enqueue(e.Exception);
        e.SetObserved();
    }
}
