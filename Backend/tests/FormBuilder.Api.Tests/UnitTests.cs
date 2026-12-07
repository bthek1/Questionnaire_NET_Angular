using System.Text.Json;
using System.Text.Json.Nodes;
using FormBuilder.Api.Api;
using FormBuilder.Api.Data;
using FormBuilder.Api.Json;

namespace FormBuilder.Api.Tests;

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

// The C# fold must agree with Frontend/src/app/lib/form-events.ts on the shared fixtures.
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
        var events = c["events"]!.AsArray().Select(e => new FormEvent
        {
            Seq = (int)e!["seq"]!,
            Type = (string)e["type"]!,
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
