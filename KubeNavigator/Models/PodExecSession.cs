using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Tasks;
using k8s;
using k8s.Models;
using KubeNavigator.Models;

namespace KubeNavigator.Model;

public sealed partial class PodExecSession : IDisposable
{
    private readonly WebSocket _webSocket;
    private readonly StreamDemuxer _demux;
    private readonly Stream _resizeStream;

    public Stream Stream { get; }
    public Task<string?> Completion { get; }

    public PodExecSession(WebSocket webSocket)
    {
        _webSocket = webSocket;
        _demux = new StreamDemuxer(webSocket);

        Stream = _demux.GetStream(ChannelIndex.StdOut, ChannelIndex.StdIn);
        var statusStream = _demux.GetStream(ChannelIndex.Error, null);
        _resizeStream = _demux.GetStream(null, ChannelIndex.Resize);
        Completion = ReadStatusAsync(statusStream, webSocket.SubProtocol);

        _demux.Start();
    }

    public void Resize(TerminalSize size)
    {
        try
        {
            _resizeStream.Write(
                JsonSerializer.SerializeToUtf8Bytes(size, SerializerContext.Default.TerminalSize)
            );
        }
        catch (Exception e)
        {
            Debug.WriteLine("Terminal Resize failed: " + e.Message);
        }
    }

    private static async Task<string?> ReadStatusAsync(Stream stream, string? subProtocol)
    {
        using var reader = new StreamReader(stream);
        var payload = await reader.ReadToEndAsync().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(payload))
        {
            return "The connection closed without an exec status.";
        }

        if (subProtocol is null or "" or WebSocketProtocol.ChannelWebSocketProtocol)
        {
            return payload.Trim();
        }
        if (subProtocol != WebSocketProtocol.V4BinaryWebsocketProtocol)
        {
            return $"Unsupported exec protocol '{subProtocol}': {payload.Trim()}";
        }

        V1Status? status;
        try
        {
            status = KubernetesJson.Deserialize<V1Status>(payload);
        }
        catch (JsonException)
        {
            return $"The server returned an invalid exec status: {payload.Trim()}";
        }

        if (status?.Status == "Success")
        {
            return null;
        }
        if (status?.Status != "Failure")
        {
            return "The server returned an unknown exec status.";
        }

        if (status.Reason == "NonZeroExitCode")
        {
            var value = status.Details?.Causes?.FirstOrDefault(c => c.Reason == "ExitCode")?.Message;
            if (!byte.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var exitCode) || exitCode == 0)
            {
                return "The server returned an invalid exec exit code.";
            }
            return $"Command terminated with exit code {exitCode}.";
        }
        return !string.IsNullOrWhiteSpace(status.Message)
            ? status.Message
            : !string.IsNullOrWhiteSpace(status.Reason)
                ? status.Reason
                : "The remote command failed without an error message.";
    }

    public void Dispose()
    {
        _demux.Dispose();
        _webSocket.Dispose();
    }
}
