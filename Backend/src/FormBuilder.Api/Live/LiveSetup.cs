namespace FormBuilder.Api.Live;

// Settings (configuration keys):
//   RABBITMQ_URL   for example amqp://user:password@host:5672. Unset: one API instance, and
//                  signals stay in its memory.
public static class LiveSetup
{
    public static void AddLiveSignals(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton<FormStreams>();
        if (config["RABBITMQ_URL"] is not { Length: > 0 } url)
        {
            services.AddSingleton<IFormSignals>(sp => sp.GetRequiredService<FormStreams>());
            return;
        }
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<RabbitMqFormSignals>(sp, url));
        services.AddSingleton<IFormSignals>(sp => sp.GetRequiredService<RabbitMqFormSignals>());
        services.AddHostedService(sp => sp.GetRequiredService<RabbitMqFormSignals>());
    }
}
