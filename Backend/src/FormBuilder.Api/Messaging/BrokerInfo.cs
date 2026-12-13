using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using FormBuilder.Api.Api;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Messaging;

// Thrown when the management API cannot answer. The message is shown to the user.
public sealed class BrokerUnavailableException(string message, Exception inner) : Exception(message, inner);

// Reads the state of RabbitMQ from its management API for the RabbitMQ page. Read only.
//
// Settings (configuration keys, read per request):
//   Broker:Admins             emails, separated by commas, that may see the page. "*" means every
//                             signed-in user. Unset: nobody.
//   RABBITMQ_MANAGEMENT_URL   for example http://user:password@host:15672. Unset: the host and
//                             login of RABBITMQ_URL, on port 15672 (15671 for amqps).
public sealed class BrokerInfo(HttpClient http, IConfiguration config, TimeProvider time)
{
    public const string Admins = "Broker:Admins";
    public const string ManagementUrl = "RABBITMQ_MANAGEMENT_URL";

    public bool Configured => Address() is not null;

    // Anyone can register an address that is not theirs, so a listed email counts only once confirmed.
    public bool Allows(AppUser user)
    {
        var admins = (config[Admins] ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return admins.Contains("*") || (user.EmailConfirmed && admins.Contains(user.Email, StringComparer.OrdinalIgnoreCase));
    }

    public async Task<BrokerDto> Read(CancellationToken ct)
    {
        try
        {
            var overview = Get("overview", ct);
            var nodes = Get("nodes", ct);
            var connections = Get("connections", ct);
            var channels = Get("channels", ct);
            var queues = Get("queues", ct);
            var exchanges = Get("exchanges", ct);
            var bindings = Get("bindings", ct);
            var policies = Get("policies", ct);
            var consumers = Get("consumers", ct);
            await Task.WhenAll(overview, nodes, connections, channels, queues, exchanges, bindings, policies, consumers);
            return Map(overview.Result, Items(nodes.Result), Items(connections.Result), Items(channels.Result),
                Items(queues.Result), Items(exchanges.Result), Items(bindings.Result), Items(policies.Result), Items(consumers.Result));
        }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new BrokerUnavailableException("RabbitMQ refused the login. Its user needs the monitoring tag.", e);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            throw new BrokerUnavailableException("RabbitMQ does not answer.", e);
        }
    }

    private Uri? Address()
    {
        if (config[ManagementUrl] is { Length: > 0 } url) return new Uri(url);
        if (config["RABBITMQ_URL"] is not { Length: > 0 } amqp) return null;
        var broker = new Uri(amqp);
        var tls = broker.Scheme == "amqps";
        return new Uri($"{(tls ? "https" : "http")}://{(broker.UserInfo is { Length: > 0 } login ? login + "@" : "")}{broker.Host}:{(tls ? 15671 : 15672)}");
    }

    private async Task<JsonNode> Get(string resource, CancellationToken ct)
    {
        var address = Address()!;
        var login = address.UserInfo is { Length: > 0 } info ? Uri.UnescapeDataString(info) : "guest:guest";
        using var request = new HttpRequestMessage(HttpMethod.Get, new UriBuilder(address) { UserName = "", Password = "", Path = $"{address.AbsolutePath.TrimEnd('/')}/api/{resource}" }.Uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(login)));
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonNode>(ct))!;
    }

    // Statistics are missing on an object that is seconds old, and an empty map can come as [].
    // Hence the defaults below instead of a typed model.
    private BrokerDto Map(JsonNode overview, List<JsonNode> nodes, List<JsonNode> connections, List<JsonNode> channels,
        List<JsonNode> queues, List<JsonNode> exchanges, List<JsonNode> bindings, List<JsonNode> policies, List<JsonNode> consumers)
    {
        var consumed = consumers.ToLookup(c => Text(Child(c, "channel_details"), "name"), c => Text(Child(c, "queue"), "name"));
        var clients = connections.ToDictionary(c => Text(c, "name"), ClientName);
        return new BrokerDto(
            time.GetUtcNow().UtcDateTime,
            Text(overview, "cluster_name"),
            Text(overview, "rabbitmq_version"),
            [.. nodes.Select(n => new BrokerNodeDto(
                Text(n, "name"), Flag(n, "running"), Number(n, "uptime") / 1000,
                Number(n, "mem_used"), Number(n, "mem_limit"), Flag(n, "mem_alarm"),
                Number(n, "disk_free"), Number(n, "disk_free_limit"), Flag(n, "disk_free_alarm")))],
            [.. connections.Select(c => new BrokerConnectionDto(
                Text(c, "name"), ClientName(c), Text(c, "user"), Text(c, "state"), Text(c, "protocol"), Flag(c, "ssl"),
                Number(c, "channels"), Number(c, "timeout"),
                Number(c, "connected_at") is > 0 and var at ? DateTimeOffset.FromUnixTimeMilliseconds(at).UtcDateTime : null,
                Rate(c, "recv_oct_details"), Rate(c, "send_oct_details"))).OrderBy(c => c.Client).ThenBy(c => c.Name)],
            [.. channels.Select(c =>
            {
                var connection = Text(Child(c, "connection_details"), "name");
                return new BrokerChannelDto(
                    Text(c, "name"), clients.GetValueOrDefault(connection, connection), Number(c, "number"), Text(c, "state"),
                    Flag(c, "confirm"), Number(c, "prefetch_count"), [.. consumed[Text(c, "name")].Distinct().Order()], Number(c, "messages_unacknowledged"),
                    Number(Child(c, "message_stats"), "publish"),
                    Rate(Child(c, "message_stats"), "publish_details"), Rate(Child(c, "message_stats"), "deliver_get_details"));
            }).OrderBy(c => c.Client).ThenBy(c => c.Name)],
            [.. queues.Select(q => new BrokerQueueDto(
                Text(q, "name"), Text(q, "type"), Text(q, "state"), Flag(q, "durable"), Flag(q, "exclusive"), Flag(q, "auto_delete"),
                Number(q, "messages_ready"), Number(q, "messages_unacknowledged"), Number(q, "consumers"),
                Rate(Child(q, "message_stats"), "publish_details"), Rate(Child(q, "message_stats"), "deliver_get_details"),
                Pairs(Child(q, "arguments")))).OrderBy(q => q.Name)],
            // RabbitMQ creates the nameless exchange and amq.* itself.
            [.. exchanges.Where(e => Text(e, "name") is { Length: > 0 } name && !name.StartsWith("amq."))
                .Select(e => new BrokerExchangeDto(
                    Text(e, "name"), Text(e, "type"), Flag(e, "durable"),
                    [.. bindings.Where(b => Text(b, "source") == Text(e, "name") && Text(b, "vhost") == Text(e, "vhost"))
                        .Select(b => new BrokerBindingDto(Text(b, "routing_key"), Text(b, "destination")))
                        .OrderBy(b => b.Destination).ThenBy(b => b.RoutingKey)])).OrderBy(e => e.Name)],
            Settings(overview, nodes, policies));
    }

    private static List<BrokerSettingDto> Settings(JsonNode overview, List<JsonNode> nodes, List<JsonNode> policies)
    {
        var listeners = Items(Child(overview, "listeners"))
            .Select(l => $"{Text(l, "protocol")} {Text(l, "port")}{(Flag(l, "tls") ? " (TLS)" : "")}").Distinct();
        return
        [
            new("Default queue type", Text(overview, "default_queue_type")),
            new("Erlang version", Text(overview, "erlang_version")),
            new("Listeners", List(listeners)),
            new("Plugins", List(Strings(nodes, "enabled_plugins"))),
            new("Config files", List(Strings(nodes, "config_files"))),
            new("Policies", List(policies.Select(p =>
                $"{Text(p, "name")} ({Text(p, "pattern")}): {string.Join(", ", Pairs(Child(p, "definition")).Select(d => $"{d.Name}={d.Value}"))}"))),
        ];
    }

    private static string List(IEnumerable<string> values) => string.Join(", ", values) is { Length: > 0 } text ? text : "none";

    private static IEnumerable<string> Strings(List<JsonNode> nodes, string key) =>
        nodes.SelectMany(n => Items(Child(n, key))).Select(v => v.ToString()).Distinct();

    // The name that a client gives its connection; RabbitMqService sets it.
    private static string ClientName(JsonNode connection) =>
        Text(connection, "user_provided_name") is { Length: > 0 } name ? name : Text(connection, "name");

    private static JsonNode? Child(JsonNode? node, string key) => (node as JsonObject)?[key];

    private static List<JsonNode> Items(JsonNode? node) => node is JsonArray items ? [.. items.OfType<JsonNode>()] : [];

    private static string Text(JsonNode? node, string key) => Child(node, key)?.ToString() ?? "";

    private static bool Flag(JsonNode? node, string key) => Text(node, key) == "true";

    private static long Number(JsonNode? node, string key) =>
        long.TryParse(Text(node, key), CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static double Rate(JsonNode? node, string key) =>
        double.TryParse(Text(Child(node, key), "rate"), CultureInfo.InvariantCulture, out var rate) ? rate : 0;

    private static List<BrokerSettingDto> Pairs(JsonNode? node) =>
        node is JsonObject map ? [.. map.Select(p => new BrokerSettingDto(p.Key, p.Value?.ToString() ?? "")).OrderBy(p => p.Name)] : [];
}
