using Autofac;
using Autofac.Core;
using Autofac.Extensions.DependencyInjection;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using System.Text.Json.Nodes;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;

namespace FormBuilder.Tests;

public class RequestTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("x", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void Not_blank_allows_null_and_rejects_blank(string? value, bool valid) =>
        Assert.Equal(valid, new NotBlankAttribute().IsValid(value));

    [Fact]
    public void Not_blank_message_names_the_field() =>
        Assert.Equal("The Title field may not be blank.", new NotBlankAttribute().FormatErrorMessage("Title"));

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("  text  ", "text")]
    public void Blank_to_null_trims_and_clears(string? value, string? expected) =>
        Assert.Equal(expected, RequestText.BlankToNull(value));

    [Theory]
    [InlineData("[]", "[]")]
    [InlineData("0", "0")]
    [InlineData("false", "false")]
    [InlineData("""{"a": [1, null]}""", """{"a": [1, null]}""")]
    [InlineData("null", "fallback")]
    public void Json_keeps_any_value_except_null(string json, string expected) =>
        Assert.Equal(expected, RequestText.Json(ApiJson.Parse(json), "fallback"));

    [Fact]
    public void Json_without_a_value_uses_the_fallback() =>
        Assert.Equal("{}", RequestText.Json(null, "{}"));
}

public class ApiJsonTests
{
    private static readonly JsonSerializerOptions Options = Configured();

    private static JsonSerializerOptions Configured()
    {
        var o = new JsonSerializerOptions();
        ApiJson.Configure(o);
        return o;
    }

    [Theory]
    [InlineData(1230, "\"2026-01-02T03:04:05.000123Z\"")]
    [InlineData(0, "\"2026-01-02T03:04:05Z\"")]
    public void Utc_datetime_is_iso_8601_with_z(long ticks, string expected)
    {
        var value = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(ticks);
        var json = JsonSerializer.Serialize(value, Options);
        Assert.Equal(expected, json);
        Assert.Equal(value, JsonSerializer.Deserialize<DateTime>(json, Options));
    }

    [Fact]
    public void Camel_case_and_text_round_trips()
    {
        const string text = "<\u00e9 \u2713 'x' & \u65e5\u672c>";
        var json = JsonSerializer.Serialize(new { SomeField = text }, Options);
        Assert.StartsWith("{\"someField\":", json);
        Assert.Equal(text, JsonNode.Parse(json)!["someField"]!.GetValue<string>());
    }

    [Fact]
    public void Parse_result_outlives_the_document()
    {
        var e = ApiJson.Parse("""{"a": [1, 2]}""");
        Assert.Equal(2, e.GetProperty("a")[1].GetInt32());
    }

    [Fact]
    public void Utc_now_micros_is_utc_and_microsecond_aligned()
    {
        var now = new FixedTime(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(10)).AddTicks(1239))
            .GetUtcNowMicros();
        Assert.Equal(DateTimeKind.Utc, now.Kind);
        Assert.Equal(new DateTime(2026, 1, 1, 17, 4, 5, DateTimeKind.Utc).AddTicks(1230), now);
    }
}

public class BatteryDtoTests
{
    private static Form Slot(string title, int order, bool submitted) => new()
    {
        BatteryOrder = order,
        FormType = new FormType { Title = title },
        SubmittedAt = submitted ? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) : null,
    };

    private static Battery With(params Form[] slots)
    {
        var b = new Battery { Name = "B", BatteryType = new BatteryType { Title = "BT" } };
        foreach (var s in slots) b.Forms.Add(s);
        return b;
    }

    [Fact]
    public void Empty_battery_is_not_complete() =>
        Assert.False(BatteryDto.From(With()).IsComplete);

    [Fact]
    public void Slots_sorted_by_order_and_complete_when_all_submitted()
    {
        var dto = BatteryDto.From(With(Slot("Second", 1, true), Slot("First", 0, true)));
        Assert.Equal(["First", "Second"], dto.Forms.Select(s => s.FormTypeName));
        Assert.Equal(new int?[] { 0, 1 }, dto.Forms.Select(s => s.Order));
        Assert.True(dto.IsComplete);
        Assert.Equal("BT", dto.BatteryTypeName);
    }

    [Fact]
    public void One_pending_slot_makes_battery_incomplete() =>
        Assert.False(BatteryDto.From(With(Slot("A", 0, true), Slot("B", 1, false))).IsComplete);
}

// The C# fold must agree with Frontend/forms/src/app/lib/form-events.ts on the shared fixtures.
public class FormEventFoldTests
{
    public static TheoryData<string> Cases() => [.. Fixtures().Select(c => (string)c!["name"]!)];

    private static JsonArray Fixtures()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "testdata", "form-events.json"))) dir = dir.Parent!;
        return JsonNode.Parse(File.ReadAllText(Path.Combine(dir.FullName, "testdata", "form-events.json")))!.AsArray();
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Fold_matches_the_shared_fixture(string name)
    {
        var c = Fixtures().Single(x => (string)x!["name"]! == name)!;
        var events = c["events"]!.AsArray().Select(e => new CommandLogEntry
        {
            Seq = (int)e!["seq"]!,
            Command = RespondentCommands.ByEventType[(string)e["type"]!],
            PayloadJson = e["payload"]!.ToJsonString(),
        });
        var steps = FormEventFold.Fold(events);
        var expected = c["steps"]!.AsArray();
        Assert.Equal(expected.Count, steps.Count);
        for (var i = 0; i < steps.Count; i++)
        {
            Assert.True(JsonNode.DeepEquals(expected[i]!["data"], steps[i].Data), $"step {i}: {steps[i].Data.ToJsonString()}");
            Assert.Equal((int)expected[i]!["pageNo"]!, steps[i].PageNo);
        }
    }

    [Fact]
    public void First_difference_ignores_key_order_and_names_the_first_key()
    {
        var a = JsonNode.Parse("""{"b": {"x": 1, "y": [1, 2]}, "a": "same"}""")!.AsObject();
        var b = JsonNode.Parse("""{"a": "same", "b": {"y": [1, 2], "x": 1}}""")!.AsObject();
        Assert.Null(FormEventFold.FirstDifference(a, b));
        Assert.Equal("b", FormEventFold.FirstDifference(a, JsonNode.Parse("""{"a": "same", "b": 1, "c": 2}""")!.AsObject()));
        Assert.Equal("c", FormEventFold.FirstDifference(a, JsonNode.Parse("""{"a": "same", "b": {"x": 1, "y": [1, 2]}, "c": 2}""")!.AsObject()));
    }

    [Theory]
    [InlineData("null", true)]
    [InlineData("\"\"", true)]
    [InlineData("[]", true)]
    [InlineData("{}", true)]
    [InlineData("0", false)]
    [InlineData("false", false)]
    [InlineData("\" \"", false)]
    public void Empty_values_match_surveyjs(string json, bool empty) =>
        Assert.Equal(empty, FormEventFold.IsEmpty(JsonNode.Parse(json)));
}

public class CommandTests
{
    private sealed record Probe(string Value) : ICommand<string>;

    private sealed class ProbeHandler(List<string> trace) : ICommandHandler<Probe, string>
    {
        public Task<CommandResult<string>> Handle(Probe command, CancellationToken ct)
        {
            trace.Add("handler");
            return Task.FromResult<CommandResult<string>>(command.Value);
        }
    }

    private sealed class Around(List<string> trace, string name) : ICommandBehavior<Probe, string>
    {
        public async Task<CommandResult<string>> Handle(Probe command, Func<Task<CommandResult<string>>> next, CancellationToken ct)
        {
            trace.Add($"{name} before");
            var result = await next();
            trace.Add($"{name} after");
            return result;
        }
    }

    [Fact]
    public async Task Behaviours_run_around_the_handler_the_first_registered_outermost()
    {
        var trace = new List<string>();
        var services = new ServiceCollection()
            .AddSingleton(trace)
            .AddScoped<ICommandHandler<Probe, string>, ProbeHandler>()
            .AddScoped<ICommandBehavior<Probe, string>>(_ => new Around(trace, "outer"))
            .AddScoped<ICommandBehavior<Probe, string>>(_ => new Around(trace, "inner"))
            .BuildServiceProvider();

        var result = await new CommandDispatcher(services).Send(new Probe("ok"));

        Assert.Equal(new CommandResult<string>.Done("ok"), result);
        Assert.Equal(["outer before", "inner before", "handler", "inner after", "outer after"], trace);
    }

    [Fact]
    public async Task A_command_without_a_handler_throws()
    {
        var dispatcher = new CommandDispatcher(new ServiceCollection().BuildServiceProvider());
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.Send(new Probe("x")));
        Assert.Equal("Probe has no handler. Add a class that implements ICommandHandler<Probe, String>.", e.Message);
    }

    // CommandModule as the API registers it, next to the given services.
    private static IContainer Commands(Action<IServiceCollection>? services = null)
    {
        var collection = new ServiceCollection().AddLogging().AddMetrics();
        services?.Invoke(collection);
        var builder = new ContainerBuilder();
        builder.Populate(collection);
        builder.RegisterModule<CommandModule>();
        return builder.Build();
    }

    // CommandModule scans for the handlers. With two for one command, the last one found would
    // win without a word.
    [Fact]
    public void Every_command_of_FormApi_has_exactly_one_handler()
    {
        using var container = Commands();
        var commands = typeof(CommandDispatcher).Assembly.GetTypes()
            .SelectMany(t => t.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>))
                .Select(i => (Command: t, Result: i.GetGenericArguments()[0])))
            .ToList();

        Assert.NotEmpty(commands);
        Assert.All(commands, c => Assert.Single(container.ComponentRegistry.RegistrationsFor(
            new TypedService(typeof(ICommandHandler<,>).MakeGenericType(c.Command, c.Result)))));
    }

    // The measured duration includes the audit.
    [Fact]
    public void Logging_runs_outside_the_audit()
    {
        using var container = Commands();
        using var scope = container.BeginLifetimeScope();
        Assert.Collection(scope.Resolve<IEnumerable<ICommandBehavior<Probe, string>>>(),
            b => Assert.IsType<CommandLogging<Probe, string>>(b),
            b => Assert.IsType<CommandAudit<Probe, string>>(b));
    }

    [Fact]
    public async Task Logging_records_the_duration_by_command_and_outcome()
    {
        using var container = Commands(s => s.AddScoped<ICommandHandler<Probe, string>>(_ => new ProbeHandler([])));
        var recorded = new List<(double Ms, Dictionary<string, object?> Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == CommandMetrics.MeterName) l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((_, ms, tags, _) =>
        {
            lock (recorded) recorded.Add((ms, tags.ToArray().ToDictionary(t => t.Key, t => t.Value)));
        });
        listener.Start();

        using var scope = container.BeginLifetimeScope();
        await scope.Resolve<CommandDispatcher>().Send(new Probe("ok"));

        // Other tests run API commands in parallel through the same meter name.
        var (ms, tags) = Assert.Single(recorded, r => (string?)r.Tags["command"] == "Probe");
        Assert.True(ms >= 0);
        Assert.Equal("done", tags["outcome"]);
    }

    public static TheoryData<CommandResult<string>, int, string> Problems => new()
    {
        { new CommandResult<string>.NotFound("Battery type"), 404, "Battery type not found." },
        { new CommandResult<string>.Conflict("This form was already submitted."), 409, "This form was already submitted." },
        { new CommandResult<string>.BadRequest("A form stores at most 2000 events."), 400, "A form stores at most 2000 events." },
    };

    [Theory]
    [MemberData(nameof(Problems))]
    public void A_failed_command_maps_to_the_same_problem_as_before(CommandResult<string> result, int status, string detail)
    {
        var problem = Assert.IsType<ProblemHttpResult>(result.ToHttp(TypedResults.Ok).Result);
        Assert.Equal((status, detail), (problem.StatusCode, problem.ProblemDetails.Detail));
        Assert.IsType<ProblemHttpResult>(result.ToHttpOrProblem(TypedResults.Ok).Result);
        Assert.Throws<UnreachableException>(() => result.ToHttpOrInvalid(TypedResults.Ok));
        Assert.Throws<UnreachableException>(() => result.OrThrow(TypedResults.Ok));
    }

    [Fact]
    public void An_invalid_command_maps_to_a_validation_problem()
    {
        CommandResult<string> result = new CommandResult<string>.Invalid("formTypeIds", ["Form type \"x\" does not exist."]);

        var problem = Assert.IsType<ValidationProblem>(result.ToHttpOrInvalid(TypedResults.Ok).Result);
        Assert.Equal(["Form type \"x\" does not exist."], problem.ProblemDetails.Errors["formTypeIds"]);
        Assert.IsType<ValidationProblem>(result.ToHttp(TypedResults.Ok).Result);
        Assert.Throws<UnreachableException>(() => result.ToHttpOrProblem(TypedResults.Ok));
    }

    [Fact]
    public void A_done_command_maps_to_its_success_result()
    {
        CommandResult<string> result = "value";
        Assert.Equal("value", Assert.IsType<Ok<string>>(result.ToHttp(TypedResults.Ok).Result).Value);
        Assert.Equal("value", result.OrThrow(TypedResults.Ok).Value);
        Assert.Equal("done", result.Outcome);
    }
}
