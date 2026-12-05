using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.WinUI;
using KubeNavigator.Model;
using KubeNavigator.Models;
using KubeNavigator.ViewModels.Resources;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx;

namespace KubeNavigator.ViewModels.Shelf;

public partial class PodShellViewModel : ObservableObject, IShelfItem
{
    private PodExecSession? _session;
    private readonly CancellationTokenSource _cts;
    private readonly ILogger<PodShellViewModel> _logger;
    private readonly AsyncManualResetEvent _initialized = new AsyncManualResetEvent(false);

    public PodShellViewModel(PodViewModel pod, ClusterViewModel cluster, ThemeManager themeManager)
    {
        Pod = pod;
        Cluster = cluster;
        ThemeManager = themeManager;
        _cts = new CancellationTokenSource();
        _logger = cluster.App.LoggingService.LoggerFactory.CreateLogger<PodShellViewModel>();
    }

    public event EventHandler<string>? TextReceived;
    public event EventHandler? Closed;

    public PodViewModel Pod { get; }
    public ClusterViewModel Cluster { get; }
    public ThemeManager ThemeManager { get; }

    KubernetesResourceViewModel IShelfItem.Resource => Pod;

    public string Title => $"Pod {Pod.Name}";

    public Task OnCloseAsync()
    {
        Log.ExecSessionClosing(_logger, Pod.Name, Pod.Namespace);
        _cts?.Cancel();
        _session?.Dispose();
        Closed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public async Task StartAsync()
    {
        Log.ExecSessionStarting(_logger, Pod.Name, Pod.Namespace);

        var session = await Cluster.Context.ExecAsync(Pod.Pod, _cts.Token);
        if (_cts.IsCancellationRequested)
        {
            session.Dispose();
            return;
        }
        _session = session;
        Log.ExecSessionOpened(_logger, Pod.Name, Pod.Namespace);
        _ = Task.Run(() => MonitorSessionAsync(session));
        _initialized.Set();
    }

    private async Task MonitorSessionAsync(PodExecSession session)
    {
        string? error;
        try
        {
            var output = ReadOutputAsync(session.Stream);
            await Task.WhenAll(session.Completion, output);
            error = await session.Completion;
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            return;
        }
        catch (ObjectDisposedException) when (_cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.ExecSessionReadFailed(_logger, Pod.Name, Pod.Namespace, ex);
            if (_cts.IsCancellationRequested)
            {
                return;
            }
            error = "Unable to read the exec session status or output: " + ex.Message;
        }

        if (_cts.IsCancellationRequested)
        {
            return;
        }

        await Cluster.App.DispatcherQueue.EnqueueAsync(async () =>
        {
            if (_cts.IsCancellationRequested)
            {
                return;
            }
            if (error is not null)
            {
                Log.ExecSessionClosedUnexpectedly(_logger, Pod.Name, Pod.Namespace, error);
                Cluster.App.WindowManager.ActiveWindow.ShowMessage(
                    "Exec session closed",
                    error,
                    NotificationSeverity.Error
                );
            }
            else
            {
                Log.ExecSessionCompleted(_logger, Pod.Name, Pod.Namespace);
            }

            await Cluster.App.WindowManager.ActiveWindow.ShelfHost.CloseShelfItemAsync(this);
        });
    }

    private async Task ReadOutputAsync(Stream stream)
    {
        using var reader = new StreamReader(stream);
        var buffer = new char[1024];
        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(), _cts.Token);
            if (count == 0)
            {
                break;
            }
            TextReceived?.Invoke(this, new string(buffer, 0, count));
        }
        Log.ExecSessionReadLoopExited(_logger, Pod.Name, Pod.Namespace);
    }

    public void Write(string text)
    {
        try
        {
            _session!.Stream.Write(Encoding.UTF8.GetBytes(text));
        }
        catch (Exception e)
        {
            Log.ExecSessionWriteFailed(_logger, Pod.Name, Pod.Namespace, e);
        }
    }

    public async Task ResizeAsync(TerminalSize size)
    {
        await _initialized.WaitAsync();
        _session?.Resize(size);
        Log.ExecSessionResized(_logger, Pod.Name, size.Width, size.Height);
    }

    private static partial class Log
    {
        [LoggerMessage(
            EventId = 8001,
            Level = LogLevel.Information,
            Message = "Starting exec session for pod {PodName} in namespace {Namespace}"
        )]
        public static partial void ExecSessionStarting(
            ILogger logger,
            string podName,
            string? @namespace
        );

        [LoggerMessage(
            EventId = 8002,
            Level = LogLevel.Information,
            Message = "Exec session opened for pod {PodName} in namespace {Namespace}"
        )]
        public static partial void ExecSessionOpened(
            ILogger logger,
            string podName,
            string? @namespace
        );

        [LoggerMessage(
            EventId = 8003,
            Level = LogLevel.Information,
            Message = "Closing exec session for pod {PodName} in namespace {Namespace}"
        )]
        public static partial void ExecSessionClosing(
            ILogger logger,
            string podName,
            string? @namespace
        );

        [LoggerMessage(
            EventId = 8004,
            Level = LogLevel.Warning,
            Message = "Exec session failed for pod {PodName} in namespace {Namespace}: {Error}"
        )]
        public static partial void ExecSessionClosedUnexpectedly(
            ILogger logger,
            string podName,
            string? @namespace,
            string? error
        );

        [LoggerMessage(
            EventId = 8005,
            Level = LogLevel.Debug,
            Message = "Exec session completed successfully for pod {PodName} in namespace {Namespace}"
        )]
        public static partial void ExecSessionCompleted(
            ILogger logger,
            string podName,
            string? @namespace
        );

        [LoggerMessage(
            EventId = 8006,
            Level = LogLevel.Error,
            Message = "Exec session read failed for pod {PodName} in namespace {Namespace}"
        )]
        public static partial void ExecSessionReadFailed(
            ILogger logger,
            string podName,
            string? @namespace,
            Exception exception
        );

        [LoggerMessage(
            EventId = 8007,
            Level = LogLevel.Debug,
            Message = "Exec session read loop exited for pod {PodName} in namespace {Namespace}"
        )]
        public static partial void ExecSessionReadLoopExited(
            ILogger logger,
            string podName,
            string? @namespace
        );

        [LoggerMessage(
            EventId = 8008,
            Level = LogLevel.Error,
            Message = "Exec session write failed for pod {PodName} in namespace {Namespace}"
        )]
        public static partial void ExecSessionWriteFailed(
            ILogger logger,
            string podName,
            string? @namespace,
            Exception exception
        );

        [LoggerMessage(
            EventId = 8009,
            Level = LogLevel.Debug,
            Message = "Exec session resized for pod {PodName} to {Width}x{Height}"
        )]
        public static partial void ExecSessionResized(
            ILogger logger,
            string podName,
            int width,
            int height
        );
    }
}
