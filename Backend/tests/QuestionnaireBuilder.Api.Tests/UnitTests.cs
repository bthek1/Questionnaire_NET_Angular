using System.Text.Json;
using System.Text.Json.Nodes;
using QuestionnaireBuilder.Api.Api;
using QuestionnaireBuilder.Api.Data;
using QuestionnaireBuilder.Api.Json;

namespace QuestionnaireBuilder.Api.Tests;

public class FieldsTests
{
    private static Fields For(string json, bool partial = false) =>
        new(JsonNode.Parse(json)!.AsObject(), partial);

    private static string OnlyError(Fields f, string key) => Assert.Single(f.Errors[key]);

    [Theory]
    [InlineData("""{"t": 42}""", "42")]
    [InlineData("""{"t": 1.5}""", "1.5")]
    [InlineData("""{"t": "  padded  "}""", "padded")]
    public void Char_coerces_numbers_and_trims_like_drf(string json, string expected)
    {
        var f = For(json);
        var t = f.Char("t");
        Assert.True(f.IsValid);
        Assert.Equal(new Opt<string?>(true, expected), t);
    }

    [Theory]
    [InlineData("""{"t": true}""")]
    [InlineData("""{"t": {"a": 1}}""")]
    public void Char_rejects_bool_and_objects(string json)
    {
        var f = For(json);
        Assert.False(f.Char("t").IsSet);
        Assert.Equal("Not a valid string.", OnlyError(f, "t"));
    }

    [Fact]
    public void Char_allow_null_returns_set_null()
    {
        var f = For("""{"t": null}""");
        Assert.Equal(new Opt<string?>(true, null), f.Char("t", allowNull: true));
        Assert.True(f.IsValid);
    }

    [Fact]
    public void Char_allow_blank_keeps_empty_string()
    {
        var f = For("""{"t": "   "}""");
        Assert.Equal(new Opt<string?>(true, ""), f.Char("t", allowBlank: true));
        Assert.True(f.IsValid);
    }

    [Fact]
    public void Char_max_length_counts_after_trimming()
    {
        var f = For($$"""{"ok": " {{new string('a', 5)}} ", "long": "{{new string('a', 6)}}"}""");
        Assert.True(f.Char("ok", maxLength: 5).IsSet);
        Assert.False(f.Char("long", maxLength: 5).IsSet);
        Assert.Equal("Ensure this field has no more than 5 characters.", OnlyError(f, "long"));
    }

    [Fact]
    public void Missing_optional_field_is_not_set_and_not_an_error()
    {
        var f = For("{}");
        Assert.False(f.Char("t").IsSet);
        Assert.False(f.Json("j").IsSet);
        Assert.False(f.Uuid("u").IsSet);
        Assert.True(f.IsValid);
    }

    [Fact]
    public void Partial_skips_required_check_but_still_validates_present_fields()
    {
        var f = For("""{"b": ""}""", partial: true);
        Assert.False(f.Char("a", required: true).IsSet);
        Assert.False(f.Char("b", required: true).IsSet);
        Assert.False(f.Errors.ContainsKey("a"));
        Assert.Equal("This field may not be blank.", OnlyError(f, "b"));
    }

    [Fact]
    public void Null_body_behaves_like_empty_object()
    {
        var f = new Fields(null);
        f.Char("t", required: true);
        Assert.Equal("This field is required.", OnlyError(f, "t"));
    }

    [Theory]
    [InlineData("""{"j": []}""", "[]")]
    [InlineData("""{"j": "text"}""", "\"text\"")]
    [InlineData("""{"j": 0}""", "0")]
    [InlineData("""{"j": false}""", "false")]
    [InlineData("""{"j": {"a": [1, null]}}""", """{"a":[1,null]}""")]
    public void Json_accepts_any_non_null_value(string json, string expected)
    {
        var f = For(json);
        Assert.Equal(new Opt<string>(true, expected), f.Json("j"));
        Assert.True(f.IsValid);
    }

    [Fact]
    public void Json_required_reports_missing()
    {
        var f = For("{}");
        f.Json("j", required: true);
        Assert.Equal("This field is required.", OnlyError(f, "j"));
    }

    [Theory]
    [InlineData("""{"u": 5}""")]
    [InlineData("""{"u": ["6b0f5e8e-3c1a-4a52-9d55-1c2f1e7b9a10"]}""")]
    [InlineData("""{"u": ""}""")]
    public void Uuid_rejects_non_string_and_bad_strings(string json)
    {
        var f = For(json);
        Assert.False(f.Uuid("u").IsSet);
        Assert.Equal("Must be a valid UUID.", OnlyError(f, "u"));
    }

    [Fact]
    public void Errors_accumulate_per_key_in_order()
    {
        var f = For("{}");
        f.Add("k", "one");
        f.Add("k", "two");
        Assert.Equal(["one", "two"], f.Errors["k"]);
    }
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
    private static Questionnaire Slot(string title, int order, bool submitted) => new()
    {
        BatteryOrder = order,
        QuestionnaireType = new QuestionnaireType { Title = title },
        SubmittedAt = submitted ? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) : null,
    };

    private static Battery With(params Questionnaire[] slots)
    {
        var b = new Battery { Name = "B", BatteryType = new BatteryType { Title = "BT" } };
        foreach (var s in slots) b.Questionnaires.Add(s);
        return b;
    }

    [Fact]
    public void Empty_battery_is_not_complete() =>
        Assert.False(BatteryDto.From(With()).IsComplete);

    [Fact]
    public void Slots_sorted_by_order_and_complete_when_all_submitted()
    {
        var dto = BatteryDto.From(With(Slot("Second", 1, true), Slot("First", 0, true)));
        Assert.Equal(["First", "Second"], dto.Questionnaires.Select(s => s.QuestionnaireTypeName));
        Assert.Equal(new int?[] { 0, 1 }, dto.Questionnaires.Select(s => s.Order));
        Assert.True(dto.IsComplete);
        Assert.Equal("BT", dto.BatteryTypeName);
    }

    [Fact]
    public void One_pending_slot_makes_battery_incomplete() =>
        Assert.False(BatteryDto.From(With(Slot("A", 0, true), Slot("B", 1, false))).IsComplete);
}
