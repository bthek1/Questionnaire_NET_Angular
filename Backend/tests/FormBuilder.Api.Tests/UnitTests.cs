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

public class DrfDateTimeTests
{
    private static readonly JsonSerializerOptions Options = Configured();

    private static JsonSerializerOptions Configured()
    {
        var o = new JsonSerializerOptions();
        ApiJson.Configure(o);
        return o;
    }

    [Theory]
    [InlineData("2026-09-04T13:05:00.123456Z", "2026-09-04T13:05:00.123456Z")]
    [InlineData("2026-09-04T23:05:00+10:00", "2026-09-04T13:05:00Z")]
    [InlineData("2026-09-04T13:05:00", "2026-09-04T13:05:00Z")]
    public void Read_returns_utc(string input, string expected)
    {
        var value = JsonSerializer.Deserialize<DateTime>($"\"{input}\"", Options);
        Assert.Equal(DateTimeKind.Utc, value.Kind);
        Assert.Equal(expected, DrfDateTimeConverter.Format(value));
    }

    [Fact]
    public void Write_round_trips_through_read()
    {
        var original = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1230);
        var json = JsonSerializer.Serialize(original, Options);
        Assert.Equal("\"2026-01-02T03:04:05.000123Z\"", json);
        Assert.Equal(original, JsonSerializer.Deserialize<DateTime>(json, Options));
    }

    [Fact]
    public void Local_kind_is_converted_to_utc()
    {
        var utc = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("2026-06-01T12:00:00Z", DrfDateTimeConverter.Format(utc.ToLocalTime()));
    }

    [Fact]
    public void Sub_microsecond_ticks_do_not_produce_a_fraction()
    {
        var value = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc).AddTicks(9);
        Assert.Equal("2026-06-01T12:00:00Z", DrfDateTimeConverter.Format(value));
    }

    [Fact]
    public void Nullable_datetime_uses_the_converter() =>
        Assert.Equal("""{"at":null,"b":"2026-06-01T12:00:00Z"}""", JsonSerializer.Serialize(
            new { At = (DateTime?)null, B = (DateTime?)new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc) }, Options));
}

public class ApiJsonTests
{
    [Fact]
    public void Camel_case_and_non_ascii_is_not_escaped()
    {
        var o = new JsonSerializerOptions();
        ApiJson.Configure(o);
        const string text = "<\u00e9 \u2713 'x' & \u65e5\u672c>";
        Assert.Equal("{\"someField\":\"" + text + "\"}", JsonSerializer.Serialize(new { SomeField = text }, o));
    }

    [Fact]
    public void Parse_result_outlives_the_document()
    {
        var e = ApiJson.Parse("""{"a": [1, 2]}""");
        Assert.Equal(2, e.GetProperty("a")[1].GetInt32());
    }

    [Fact]
    public void Clock_is_utc_and_microsecond_aligned()
    {
        var now = Clock.UtcNow();
        Assert.Equal(DateTimeKind.Utc, now.Kind);
        Assert.Equal(0, now.Ticks % 10);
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
