using Autofac;
using FormBuilder.FormApi.Messaging;

namespace FormBuilder.FormApi.Live;

// Settings (configuration keys):
//   RABBITMQ_URL   for example amqp://user:password@host:5672. Unset: one API instance, its
//                  signals stay in its memory, and a submit writes no message for the email to the owner.
public static class LiveSetup
{
    public static void AddLiveSignals(this IServiceCollection services, IConfiguration config)
    {
        // The RabbitMQ page asks every 5 s, and each answer takes 9 requests: too many to log.
        services.AddHttpClient<BrokerInfo>(http => http.Timeout = TimeSpan.FromSeconds(5)).RemoveAllLoggers();
        var url = config["RABBITMQ_URL"];
        if (string.IsNullOrEmpty(url)) return;
        services.AddRabbitMqService<RabbitMqFormSignals>(url);
        services.AddRabbitMqService<OutboxDispatcher>(url);
    }
}

// AddLiveSignals chooses by RABBITMQ_URL. The module follows from the services it registered.
public sealed class LiveModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<FormStreams>().SingleInstance();
        builder.Register(c => new Outbox(enabled: c.IsRegistered<OutboxDispatcher>())).SingleInstance();
        builder.Register<IFormSignals>(c => c.ResolveOptional<RabbitMqFormSignals>() ?? (IFormSignals)c.Resolve<FormStreams>()).SingleInstance();
    }
}
