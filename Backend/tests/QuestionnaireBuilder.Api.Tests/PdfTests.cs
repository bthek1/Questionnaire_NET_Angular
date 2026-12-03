using System.Text;
using System.Text.Json.Nodes;
using QuestionnaireBuilder.Api.Data;
using QuestionnaireBuilder.Api.Pdf;

namespace QuestionnaireBuilder.Api.Tests;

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
    public void Numeric_answer_matches_string_choice_value_like_python_str() =>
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
    public void Scalars_use_python_str()
    {
        var qs = Resolve("""[{"type": "boolean", "name": "b"}, {"type": "text", "name": "n"}, {"type": "text", "name": "f"}]""",
            """{"b": true, "n": 5, "f": 2.5}""");
        Assert.Equal(["True", "5", "2.5"], qs.Select(q => q.DisplayValue));
    }

    [Theory]
    [InlineData("null", "")]
    [InlineData("[null]", "None")]
    [InlineData("false", "False")]
    [InlineData("""{"a": 1, "b": [true, null, "it's"]}""", """{'a': 1, 'b': [True, None, "it's"]}""")]
    [InlineData("""[1, ["x"]]""", "1, ['x']")]
    public void Odd_answers_use_python_str(string answer, string expected) =>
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
    [InlineData("null", true)]
    [InlineData("\"\"", true)]
    [InlineData("""{"pages": []}""", false)]
    public void Empty_survey_matches_python_truthiness(string json, bool empty) =>
        Assert.Equal(empty, ResponsePdf.IsEmptySurvey(JsonNode.Parse(json)));

    [Theory]
    [InlineData(2026, 9, 4, 13, 5, "Sept. 4, 2026, 1:05 p.m.")]
    [InlineData(2026, 1, 15, 0, 0, "Jan. 15, 2026, 12:00 a.m.")]
    [InlineData(2026, 5, 1, 12, 30, "May 1, 2026, 12:30 p.m.")]
    public void Submitted_date_uses_django_format(int y, int mo, int d, int h, int mi, string expected) =>
        Assert.Equal(expected, ResponsePdf.FormatSubmitted(new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Utc)));

    [Fact]
    public void File_name_is_sanitised_and_truncated()
    {
        var today = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal("Test-Questionnaire-2026-12-02.pdf", ResponsePdf.FileName("Test Questionnaire", today));
        Assert.Equal("EDE-Q--v6-0-2026-12-02.pdf", ResponsePdf.FileName("EDE-Q (v6.0", today));
        Assert.Equal(new string('a', 60) + "-2026-12-02.pdf", ResponsePdf.FileName(new string('a', 80), today));
    }
}

public class PdfEndpointTests(PostgresFixture fx) : ApiTest(fx)
{
    private static string PdfUrl(Guid id) => $"/api/questionnaires/{id}/pdf/";

    [Fact]
    public async Task Returns_pdf_with_attachment_file_name()
    {
        var type = await Seed(NewType());
        var q = await Seed(new Questionnaire { QuestionnaireTypeId = type.Id, AnswersJson = """{"q1": "Answer text"}""", SubmittedAt = Clock.UtcNow() });
        var r = await Client.GetAsync(PdfUrl(q.Id));
        Assert.Equal(200, (int)r.StatusCode);
        Assert.Equal("application/pdf", r.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", r.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal($"Test-Questionnaire-{DateTime.UtcNow:yyyy-MM-dd}.pdf", r.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var bytes = await r.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 100);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
    }

    [Fact]
    public async Task Unknown_instance_returns_404() =>
        Assert.Equal(404, (int)(await Client.GetAsync(PdfUrl(Guid.NewGuid()))).StatusCode);

    [Fact]
    public async Task Empty_questionnaire_json_returns_400()
    {
        var type = await Seed(NewType("Empty", "{}"));
        var q = await Seed(new Questionnaire { QuestionnaireTypeId = type.Id });
        var r = await Client.GetAsync(PdfUrl(q.Id));
        Assert.Equal(400, (int)r.StatusCode);
        Assert.Contains("questionnaire_json is empty", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unsubmitted_and_empty_answers_still_render() =>
        Assert.Equal(200, (int)(await Client.GetAsync(PdfUrl((await Seed(new Questionnaire { QuestionnaireTypeId = (await Seed(NewType())).Id })).Id))).StatusCode);

    [Fact]
    public async Task Survey_without_questions_renders()
    {
        var q = await Seed(new Questionnaire { QuestionnaireTypeId = (await Seed(NewType("No questions", """{"pages": []}"""))).Id });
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
        var q = await Seed(new Questionnaire { QuestionnaireTypeId = type.Id, AnswersJson = answers.ToJsonString(), SubmittedAt = Clock.UtcNow() });
        var r2 = await Client.GetAsync(PdfUrl(q.Id));
        Assert.True(r2.IsSuccessStatusCode, await r2.Content.ReadAsStringAsync());
        var text = Encoding.Latin1.GetString(await r2.Content.ReadAsByteArrayAsync());
        Assert.True(System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Page\b").Count > 3);
    }
}
