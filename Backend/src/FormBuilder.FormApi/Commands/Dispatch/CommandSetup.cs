using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Commands.Batteries;
using FormBuilder.FormApi.Commands.BatteryTypes;
using FormBuilder.FormApi.Commands.FormEvents;
using FormBuilder.FormApi.Commands.Forms;
using FormBuilder.FormApi.Commands.FormTypes;

namespace FormBuilder.FormApi.Commands;

public static class CommandSetup
{
    // One line per handler, so nothing is found by scanning. CommandTests fails when a command
    // has no line here.
    public static IServiceCollection AddCommands(this IServiceCollection services)
    {
        services.AddScoped<CommandDispatcher>();
        services.AddSingleton<CommandMetrics>();
        services.AddScoped(typeof(ICommandBehavior<,>), typeof(CommandLogging<,>));
        services.AddScoped(typeof(ICommandBehavior<,>), typeof(CommandAudit<,>));
        services.AddScoped<AuditCollector>();
        services.AddScoped<AuditInterceptor>();

        services.AddScoped<ICommandHandler<CreateBatteryType, BatteryTypeDto>, CreateBatteryTypeHandler>();
        services.AddScoped<ICommandHandler<UpdateBatteryType, BatteryTypeDto>, UpdateBatteryTypeHandler>();
        services.AddScoped<ICommandHandler<DeleteBatteryType, Unit>, DeleteBatteryTypeHandler>();

        services.AddScoped<ICommandHandler<CreateFormType, FormTypeDto>, CreateFormTypeHandler>();
        services.AddScoped<ICommandHandler<UpdateFormType, FormTypeDto>, UpdateFormTypeHandler>();
        services.AddScoped<ICommandHandler<DeleteFormType, Unit>, DeleteFormTypeHandler>();

        services.AddScoped<ICommandHandler<CreateBattery, BatteryDto>, CreateBatteryHandler>();
        services.AddScoped<ICommandHandler<DeleteBattery, Unit>, DeleteBatteryHandler>();
        services.AddScoped<ICommandHandler<RenameBatteryByToken, BatteryDto>, RenameBatteryByTokenHandler>();

        services.AddScoped<ICommandHandler<CreateForm, FormDto>, CreateFormHandler>();
        services.AddScoped<ICommandHandler<UpdateForm, FormDto>, UpdateFormHandler>();
        services.AddScoped<ICommandHandler<DeleteForm, Unit>, DeleteFormHandler>();
        services.AddScoped<ICommandHandler<RenameFormByToken, FormDto>, RenameFormByTokenHandler>();
        services.AddScoped<ICommandHandler<SubmitForm, FormDto>, SubmitFormHandler>();
        services.AddScoped<ICommandHandler<AppendFormEvents, Unit>, AppendFormEventsHandler>();
        return services;
    }
}
