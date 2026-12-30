using System.Text;
using System.Text.Json.Nodes;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Pdf;

namespace FormBuilder.Tests;

public class QuestionResolverTests
{
    private static JsonNode Survey(string elements) => JsonNode.Parse($$"""{"pages": [{"elements": {{elements}}}]}""")!;
    private static List<ResolvedQuestion> Resolve(string elements, string answers) =>
        QuestionResolver.Resolve(Survey(elements), JsonNode.Parse(answers));

    [Fact]
    public void Basic_text()
    {
        var q = Assert.Single(Resolve("""[{"type": "text", "name": "q1", "title": "Name"}]""", """{"q1": "Alice"}"""));
        Assert.Equal(("q1", "Name", "text", "Alice"), (q.Name, q.Title, q.Type, q.DisplayValue));
    }

    [Fact]
    public void Missing_answer_gives_empty_string() =>
        Assert.Equal("", Resolve("""[{"type": "text", "name": "q1", "title": "Q1"}]""", "{}")[0].DisplayValue);

    [Fact]
    public void Files_print_their_names_and_a_signature_no_content()
    {
        var qs = Resolve("""[{"type": "file", "name": "f"}, {"type": "signaturepad", "name": "s"}]""",
            """{"f": [{"name": "a.jpg", "type": "image/jpeg", "content": "data:image/jpeg;base64,AA"}, {"name": "b.pdf", "content": "data:x"}], "s": "data:image/png;base64,AA"}""");
        Assert.Equal(["a.jpg, b.pdf", "(picture)"], qs.Select(q => q.DisplayValue));
    }

    [Fact]
    public void Title_falls_back_to_name_and_handles_localised_titles()
    {
        var qs = Resolve("""[{"type": "text", "name": "plain"}, {"type": "text", "name": "loc", "title": {"default": "Hello", "fr": "Bonjour"}}]""", "{}");
        Assert.Equal(["plain", "Hello"], qs.Select(q => q.Title));
    }

    [Fact]
    public void Radio_resolves_label() =>
        Assert.Equal("Good", Resolve(
            """[{"type": "radiogroup", "name": "mood", "title": "Mood", "choices": [{"value": "1", "text": "Good"}, {"value": "2", "text": "Bad"}]}]""",
            """{"mood": "1"}""")[0].DisplayValue);

    [Fact]
    public void Numeric_answer_matches_a_choice_value_by_text() =>
        Assert.Equal("Bad", Resolve(
            """[{"type": "rating", "name": "r", "choices": [{"value": 1, "text": "Good"}, {"value": 2, "text": "Bad"}]}]""",
            """{"r": 2}""")[0].DisplayValue);

    [Fact]
    public void Checkbox_multi_select_comma_separated() =>
        Assert.Equal("Fatigue, Nausea", Resolve(
            """[{"type": "checkbox", "name": "s", "choices": [{"value": "a", "text": "Fatigue"}, {"value": "b", "text": "Pain"}, {"value": "c", "text": "Nausea"}]}]""",
            """{"s": ["a", "c"]}""")[0].DisplayValue);

    [Fact]
    public void Plain_string_choices_and_unknown_values_pass_through() =>
        Assert.Equal("red, purple", Resolve(
            """[{"type": "checkbox", "name": "c", "choices": ["red", "green"]}]""", """{"c": ["red", "purple"]}""")[0].DisplayValue);

    [Fact]
    public void List_answer_without_choices_comma_separated() =>
        Assert.Equal("x, y", Resolve("""[{"type": "text", "name": "tags"}]""", """{"tags": ["x", "y"]}""")[0].DisplayValue);

    [Fact]
    public void Scalars_read_naturally()
    {
        var qs = Resolve("""[{"type": "boolean", "name": "b"}, {"type": "text", "name": "n"}, {"type": "text", "name": "f"}]""",
            """{"b": true, "n": 5, "f": 2.5}""");
        Assert.Equal(["Yes", "5", "2.5"], qs.Select(q => q.DisplayValue));
    }

    [Theory]
    [InlineData("null", "")]
    [InlineData("[null]", "")]
    [InlineData("false", "No")]
    [InlineData("""{"a": 1, "b": [true, null, "it's"]}""", "a: 1; b: Yes, it's")]
    [InlineData("""[1, ["x", "y"]]""", "1, x, y")]
    public void Odd_answers_read_naturally(string answer, string expected) =>
        Assert.Equal(expected, Resolve("""[{"type": "text", "name": "x"}]""", $$"""{"x": {{answer}}}""")[0].DisplayValue);

    [Fact]
    public void Matrix_resolves_rows_columns_and_selection()
    {
        var q = Resolve("""
            [{"type": "matrix", "name": "m", "title": "Grid",
              "columns": [{"value": 1, "text": "Never"}, {"value": 2, "text": "Often"}],
              "rows": [{"value": "r1", "text": "Sleep"}, "r2", "r3"]}]
            """, """{"m": {"r1": 2, "r2": 9}}""").Single();
        Assert.True(q.IsMatrix);
        Assert.Equal(["Never", "Often"], q.Columns);
        Assert.Equal([new MatrixRow("Sleep", "Often"), new MatrixRow("r2", "9"), new MatrixRow("r3", null)], q.Rows);
    }

    [Fact]
    public void Boolean_choice_values_match_and_unlabelled_ones_read_naturally()
    {
        var qs = Resolve("""
            [{"type": "radiogroup", "name": "a", "choices": [{"value": true, "text": "Agree"}, {"value": false, "text": "Disagree"}]},
             {"type": "radiogroup", "name": "b", "choices": [{"value": "x", "text": "X"}]}]
            """, """{"a": false, "b": true}""");
        Assert.Equal(["Disagree", "Yes"], qs.Select(q => q.DisplayValue));
    }

    [Fact]
    public void Duplicate_choice_values_keep_first_position_and_last_label()
    {
        var q = Resolve("""[{"type": "matrix", "name": "m", "columns": ["a", {"value": "b", "text": "B"}, {"value": "a", "text": "A2"}], "rows": []}]""", "{}").Single();
        Assert.Equal(["A2", "B"], q.Columns);
    }

    [Fact]
    public void Empty_pages_and_odd_shapes_return_empty_list()
    {
        Assert.Empty(QuestionResolver.Resolve(JsonNode.Parse("""{"pages": []}"""), JsonNode.Parse("{}")));
        Assert.Empty(QuestionResolver.Resolve(JsonNode.Parse("[1, 2]"), JsonNode.Parse("{}")));
        Assert.Empty(QuestionResolver.Resolve(JsonNode.Parse("""{"pages": [{"elements": "x"}, null]}"""), null));
    }

    [Theory]
    [InlineData("{}", true)]
    [InlineData("[]", true)]
    [InlineData("[1]", true)]
    [InlineData("null", true)]
    [InlineData("\"text\"", true)]
    [InlineData("""{"pages": []}""", false)]
    public void Empty_survey_is_anything_but_a_non_empty_object(string json, bool empty) =>
        Assert.Equal(empty, ResponsePdf.IsEmptySurvey(JsonNode.Parse(json)));

    [Theory]
    [InlineData(2026, 9, 4, 13, 5, "4 Sep 2026, 13:05 UTC")]
    [InlineData(2026, 1, 15, 0, 0, "15 Jan 2026, 00:00 UTC")]
    public void Submitted_date_is_day_month_year_24_hour_utc(int y, int mo, int d, int h, int mi, string expected) =>
        Assert.Equal(expected, ResponsePdf.FormatSubmitted(new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Utc)));

    [Fact]
    public void Unsubmitted_date_is_empty() => Assert.Equal("", ResponsePdf.FormatSubmitted(null));

    [Fact]
    public void File_name_is_sanitised_and_truncated()
    {
        var today = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal("Test-Form-2026-12-02.pdf", ResponsePdf.FileName("Test Form", today));
        Assert.Equal("EDE-Q--v6-0-2026-12-02.pdf", ResponsePdf.FileName("EDE-Q (v6.0", today));
        Assert.Equal(new string('a', 60) + "-2026-12-02.pdf", ResponsePdf.FileName(new string('a', 80), today));
    }
}

public class PdfEndpointTests(PostgresFixture fx) : ApiTest(fx)
{
    private static string PdfUrl(Guid id) => $"/api/forms/{id}/pdf";

    [Fact]
    public async Task Returns_pdf_with_attachment_file_name()
    {
        var type = await Seed(NewType());
        var q = await Seed(new Form { FormTypeId = type.Id, AnswersJson = """{"q1": "Answer text"}""", SubmittedAt = TimeProvider.System.GetUtcNowMicros() });
        var r = await Client.GetAsync(PdfUrl(q.Id));
        Assert.Equal(200, (int)r.StatusCode);
        Assert.Equal("application/pdf", r.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", r.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal($"Test-Form-{DateTime.UtcNow:yyyy-MM-dd}.pdf", r.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var bytes = await r.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 100);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
    }

    [Fact]
    public async Task Unknown_instance_returns_404() =>
        Assert.Equal(404, (int)(await Client.GetAsync(PdfUrl(Guid.NewGuid()))).StatusCode);

    [Fact]
    public async Task Empty_form_json_returns_400()
    {
        var type = await Seed(NewType("Empty", "{}"));
        var q = await Seed(new Form { FormTypeId = type.Id });
        var r = await Client.GetAsync(PdfUrl(q.Id));
        await AssertProblem(r, 400, "The form type has no questions, so there is no PDF to generate.");
    }

    [Fact]
    public async Task Unsubmitted_and_empty_answers_still_render() =>
        Assert.Equal(200, (int)(await Client.GetAsync(PdfUrl((await Seed(new Form { FormTypeId = (await Seed(NewType())).Id })).Id))).StatusCode);

    [Fact]
    public async Task Survey_without_questions_renders()
    {
        var q = await Seed(new Form { FormTypeId = (await Seed(NewType("No questions", """{"pages": []}"""))).Id });
        var r = await Client.GetAsync(PdfUrl(q.Id));
        Assert.Equal(200, (int)r.StatusCode);
        Assert.Equal("application/pdf", r.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Long_multi_page_response_with_matrices_and_odd_glyphs_renders()
    {
        var elements = new JsonArray();
        var answers = new JsonObject();
        for (var i = 0; i < 40; i++)
        {
            elements.Add(new JsonObject { ["type"] = "comment", ["name"] = $"c{i}", ["title"] = $"Question {i} \u65e5\u672c \U0001F600" });
            answers[$"c{i}"] = string.Join(' ', Enumerable.Repeat("long answer text", 30));
        }
        var rows = new JsonArray();
        for (var r = 0; r < 60; r++) rows.Add($"row {r}");
        elements.Add(new JsonObject
        {
            ["type"] = "matrix", ["name"] = "m", ["title"] = "Big matrix",
            ["columns"] = new JsonArray("0", "1", "2", "3", "4", "5", "6"), ["rows"] = rows,
        });
        answers["m"] = new JsonObject { ["row 3"] = "2" };
        var survey = new JsonObject { ["pages"] = new JsonArray(new JsonObject { ["elements"] = elements }) };

        var type = await Seed(NewType("Long", survey.ToJsonString()));
        var q = await Seed(new Form { FormTypeId = type.Id, AnswersJson = answers.ToJsonString(), SubmittedAt = TimeProvider.System.GetUtcNowMicros() });
        var r2 = await Client.GetAsync(PdfUrl(q.Id));
        Assert.True(r2.IsSuccessStatusCode, await r2.Content.ReadAsStringAsync());
        var text = Encoding.Latin1.GetString(await r2.Content.ReadAsByteArrayAsync());
        Assert.True(System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Page\b").Count > 3);
    }
}
