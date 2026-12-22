using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Niantu.Debug;

/// <summary>
/// TCP transport for the debug protocol: newline-delimited JSON-RPC 2.0 on
/// localhost. All clients share one <see cref="DebugProtocol"/> (and therefore
/// its session registry), so several tools can attach to the same session
/// from different connections.
/// </summary>
public sealed class DebugTcpServer : IDisposable
{
    private readonly DebugProtocol _protocol;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cancellation = new();
    private bool _disposed;

    /// <param name="port">TCP port on 127.0.0.1; 0 picks a free port (see <see cref="Port"/>).</param>
    public DebugTcpServer(DebugProtocol protocol, int port)
    {
        _protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
        if (port < 0 || port > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "port must be 0..65535");
        _listener = new TcpListener(IPAddress.Loopback, port);
    }

    /// <summary>The bound port (resolved after <see cref="Start"/>).</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _listener.Start();
        _ = Task.Run(AcceptLoop);
    }

    private async Task AcceptLoop()
    {
        while (!_cancellation.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cancellation.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (
                exception is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => Serve(client));
        }
    }

    private void Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, new UTF8Encoding(false));
                using var writer = new StreamWriter(stream, new UTF8Encoding(false))
                {
                    AutoFlush = true,
                    NewLine = "\n"
                };

                while (!_cancellation.IsCancellationRequested)
                {
                    var line = reader.ReadLine();
                    if (line is null) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    string? response;
                    try
                    {
                        response = _protocol.HandleLine(line);
                    }
                    catch (Exception exception)
                    {
                        response = DebugProtocol.RuntimeErrorLine(exception);
                    }

                    if (response is not null) writer.WriteLine(response);
                }
            }
            catch (IOException)
            {
                // The client went away mid-request; drop the connection quietly.
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cancellation.Cancel();
        _listener.Stop();
        _cancellation.Dispose();
    }
}
