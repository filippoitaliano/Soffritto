using Microsoft.Data.SqlClient;

namespace Soffritto.Core.Docker;

/// <summary>
/// Whether a slot's service actually responds, beyond its container running: Docker's port proxy
/// accepts the connection even when the process inside is not listening yet.
/// </summary>
public static class DockerReadinessProbe
{
    // A redirect is already an answer: following it (e.g. to an https port the slot does not publish) would fail the probe.
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(2) };

    /// <summary>The server accepts a login on the slot's database (which exists only once the restore is done).</summary>
    public static async Task<bool> DatabaseAsync(DockerSlot slot, CancellationToken ct)
    {
        try
        {
            if (slot.Database.Provider == DatabaseProvider.PostgreSql)
            {
                var pg = new Npgsql.NpgsqlConnectionStringBuilder(slot.HostConnectionString) { Timeout = 2, Pooling = false, ApplicationName = "Soffritto" };
                await using var pgConnection = new Npgsql.NpgsqlConnection(pg.ConnectionString);
                await pgConnection.OpenAsync(ct).ConfigureAwait(false);
                return true;
            }

            var builder = new SqlConnectionStringBuilder(slot.HostConnectionString)
            {
                ConnectTimeout = 2,
                Pooling = false,
                ApplicationName = "Soffritto",
            };
            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Any HTTP response on the host port (even a Kestrel 404) means the service is listening.</summary>
    public static async Task<bool> HttpAsync(int hostPort, CancellationToken ct)
    {
        try
        {
            using var response = await Http
                .GetAsync($"http://127.0.0.1:{hostPort}/", HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>
    /// The host port accepts a connection that stays open: Docker's proxy accepts it in any case,
    /// then closes it at once when nothing listens inside the container.
    /// </summary>
    public static async Task<bool> TcpAsync(int hostPort, CancellationToken ct)
    {
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            using var connect = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connect.CancelAfter(TimeSpan.FromSeconds(2));
            await client.ConnectAsync("127.0.0.1", hostPort, connect.Token).ConfigureAwait(false);

            using var read = CancellationTokenSource.CreateLinkedTokenSource(ct);
            read.CancelAfter(TimeSpan.FromMilliseconds(500));
            try
            {
                // 0 bytes: closed by the proxy; data: something answers.
                return await client.GetStream().ReadAsync(new byte[1], read.Token).ConfigureAwait(false) > 0;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Still open and silent: a server waiting for the client to speak first.
                return true;
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>The probe that fits the service's kind.</summary>
    public static Task<bool> ServiceAsync(DockerSlot slot, SlotService service, CancellationToken ct) => service.Kind switch
    {
        SlotServiceKind.Database => DatabaseAsync(slot, ct),
        SlotServiceKind.Http => HttpAsync(service.Port, ct),
        _ => TcpAsync(service.Port, ct),
    };
}
