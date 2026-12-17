using FormBuilder.FormApi.Messaging;

namespace FormBuilder.FormApi.Live;

// Settings (configuration keys):
//   RABBITMQ_URL   for example amqp://user:password@host:5672. Unset: one API instance, its
//                  signals stay in its memory, and a submit writes no message for the email to the owner.
public static class LiveSetup
{
    public static void AddLiveSignals(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton<FormStreams>();
        // The RabbitMQ page asks every 5 s, and each answer takes 9 requests: too many to log.
        services.AddHttpClient<BrokerInfo>(http => http.Timeout = TimeSpan.FromSeconds(5)).RemoveAllLoggers();
        var url = config["RABBITMQ_URL"];
        services.AddSingleton(new Outbox(enabled: !string.IsNullOrEmpty(url)));
        if (string.IsNullOrEmpty(url))
        {
            services.AddSingleton<IFormSignals>(sp => sp.GetRequiredService<FormStreams>());
            return;
        }
        services.AddRabbitMqService<RabbitMqFormSignals>(url);
        services.AddSingleton<IFormSignals>(sp => sp.GetRequiredService<RabbitMqFormSignals>());
        services.AddRabbitMqService<OutboxDispatcher>(url);
    }
}
