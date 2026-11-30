using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>
/// Serveur SMTP minimal sur localhost (sans TLS ni authentification), pour tester SmtpEmailSender
/// de bout en bout sans réseau externe. Une réponse de RCPT configurable simule les refus.
/// </summary>
internal sealed class FakeSmtpServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;

    public FakeSmtpServer()
    {
        _listener.Start();
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Réponse à RCPT TO (« 550 … » = refus définitif, « 451 … » = refus temporaire).</summary>
    public string RcptReply { get; init; } = "250 OK";

    /// <summary>Si vrai, le serveur accepte la connexion mais n'envoie jamais son message d'accueil.</summary>
    public bool Silent { get; init; }

    public ConcurrentQueue<string> Recipients { get; } = new();
    public ConcurrentQueue<string> Data { get; } = new();

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                _ = Task.Run(() => ServeAsync(client));
            }
        }
        catch (Exception)
        {
            // Arrêt du serveur (annulation ou écouteur fermé).
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var owned = client;
        try
        {
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };

            if (Silent)
            {
                await Task.Delay(Timeout.Infinite, _cts.Token);
                return;
            }

            await writer.WriteLineAsync("220 fake.local ESMTP");
            while (await reader.ReadLineAsync(_cts.Token) is { } line)
            {
                var command = line.ToUpperInvariant();
                if (command.StartsWith("EHLO") || command.StartsWith("HELO"))
                    await writer.WriteLineAsync("250 fake.local");
                else if (command.StartsWith("MAIL FROM"))
                    await writer.WriteLineAsync("250 OK");
                else if (command.StartsWith("RCPT TO"))
                {
                    Recipients.Enqueue(line);
                    await writer.WriteLineAsync(RcptReply);
                }
                else if (command.StartsWith("DATA"))
                {
                    await writer.WriteLineAsync("354 Fin par <CRLF>.<CRLF>");
                    var data = new StringBuilder();
                    while (await reader.ReadLineAsync(_cts.Token) is { } dataLine && dataLine != ".")
                        data.AppendLine(dataLine);
                    Data.Enqueue(data.ToString());
                    await writer.WriteLineAsync("250 OK queued");
                }
                else if (command.StartsWith("QUIT"))
                {
                    await writer.WriteLineAsync("221 Bye");
                    break;
                }
                else if (command.StartsWith("RSET") || command.StartsWith("NOOP"))
                    await writer.WriteLineAsync("250 OK");
                else
                    await writer.WriteLineAsync("502 Commande non implémentée");
            }
        }
        catch (Exception)
        {
            // Le client a coupé la connexion (cas normal d'un refus ou d'un délai dépassé).
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        try { _acceptLoop.Wait(TimeSpan.FromSeconds(1)); } catch (Exception) { /* sans importance */ }
        _cts.Dispose();
    }
}
