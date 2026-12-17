using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Pdf;

public static partial class ResponsePdf
{
    private const string Primary = "#002738";
    private const string PrimaryForeground = "#FFF4E5";
    private const string Background = "#F5F5F5";
    private const string Muted = "#E0E6E7";
    private const string MutedForeground = "#5B6268";
    private const string FooterColor = "#00354D";
    private const string Accent = "#20B2AA";
    private const string EvenRow = "#F9FBFB";
    public const string EmptyAnswer = "\u2014";

    // Copy of Frontend/public/favicon.svg; the API image is built from Backend/ only.
    private static readonly string LogoMark = LoadLogoMark();

    private static string LoadLogoMark()
    {
        using var stream = typeof(ResponsePdf).Assembly.GetManifestResourceStream("logo-mark.svg")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static void Configure()
    {
        // Free for organisations under USD 1M annual revenue; see the QuestPDF license.
        QuestPDF.Settings.License = LicenseType.Community;
        // Debug builds otherwise throw on any glyph the font lacks (emoji, CJK).
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
    }

    // A survey definition is a JSON object; anything else, or {}, has nothing to print.
    public static bool IsEmptySurvey(JsonNode? survey) => survey is not JsonObject { Count: > 0 };

    public static byte[] Generate(FormType type, Form response)
    {
        var survey = JsonNode.Parse(type.FormJson);
        if (IsEmptySurvey(survey)) throw new InvalidOperationException("The form type has no questions, so there is no PDF to generate.");
        var questions = QuestionResolver.Resolve(survey, JsonNode.Parse(response.AnswersJson));

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(0);
            page.PageColor(Background);
            page.DefaultTextStyle(x => x.FontSize(10).FontColor(Primary).LineHeight(1.5f));

            // Top spacing on pages after the first; page 1 starts with the header bar.
            page.Header().SkipOnce().Height(15, Unit.Millimetre);

            page.Content().Column(col =>
            {
                col.Item().ShowOnce().Background(Primary)
                    .PaddingHorizontal(15, Unit.Millimetre).PaddingTop(12, Unit.Millimetre).PaddingBottom(10, Unit.Millimetre)
                    .Row(row =>
                    {
                        row.ConstantItem(14, Unit.Millimetre).Height(14, Unit.Millimetre).Svg(LogoMark);
                        row.ConstantItem(5, Unit.Millimetre);
                        row.RelativeItem().Column(h =>
                        {
                            h.Item().PaddingBottom(2, Unit.Millimetre).Text(type.Title).FontSize(18).Bold().FontColor(PrimaryForeground);
                            h.Item().Text($"Submitted: {FormatSubmitted(response.SubmittedAt)}").FontSize(9).FontColor(PrimaryForeground);
                        });
                    });

                col.Item().PaddingHorizontal(15, Unit.Millimetre).PaddingBottom(15, Unit.Millimetre).Column(body =>
                {
                    body.Item().PaddingTop(6, Unit.Millimetre).PaddingBottom(3, Unit.Millimetre)
                        .Text("RESPONSES").FontSize(8).SemiBold().LetterSpacing(0.05f).FontColor(MutedForeground);

                    if (questions.Count == 0)
                    {
                        body.Item().Text("No questions found for this form.").Italic().FontColor(MutedForeground);
                    }
                    foreach (var q in questions)
                    {
                        // Accent strip as its own row: QuestPDF merges chained border
                        // calls, so a per-side colour on one container is not possible.
                        body.Item().PaddingBottom(4, Unit.Millimetre).PreventPageBreak().Column(card =>
                        {
                            card.Item().Height(3).Background(Accent);
                            card.Item().Background(Colors.White)
                                .BorderLeft(1).BorderRight(1).BorderBottom(1).BorderColor(Muted)
                                .PaddingVertical(5, Unit.Millimetre).PaddingHorizontal(6, Unit.Millimetre)
                                .Column(content => QuestionCard(content, q));
                        });
                    }
                });
            });

            page.Footer().Background(FooterColor).PaddingVertical(4, Unit.Millimetre).AlignCenter().Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(8).FontColor(PrimaryForeground));
                t.Span("Inform  \u00b7  Page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });
        })).GeneratePdf();
    }

    private static void QuestionCard(ColumnDescriptor card, ResolvedQuestion q)
    {
        card.Item().PaddingBottom(2, Unit.Millimetre).Text(q.Title).FontSize(9.5f).Bold().FontColor(Primary);
        if (q.IsMatrix)
        {
            card.Item().PaddingTop(2, Unit.Millimetre).Table(table => MatrixTable(table, q));
        }
        else if (q.DisplayValue.Length > 0)
        {
            card.Item().Text(q.DisplayValue).FontSize(9.5f).FontColor(MutedForeground);
        }
        else
        {
            card.Item().Text(EmptyAnswer).FontSize(9.5f).Italic().FontColor("#AAAAAA");
        }
    }

    private static void MatrixTable(TableDescriptor table, ResolvedQuestion q)
    {
        table.ColumnsDefinition(c =>
        {
            c.RelativeColumn(1.5f);
            foreach (var _ in q.Columns) c.RelativeColumn(1);
        });
        table.Header(h =>
        {
            h.Cell().BorderBottom(1).BorderColor(Muted);
            foreach (var col in q.Columns)
            {
                h.Cell().BorderBottom(1).BorderColor(Muted).Padding(1.5f, Unit.Millimetre).AlignCenter()
                    .Text(col).FontSize(8.5f).SemiBold().FontColor(MutedForeground);
            }
        });
        for (var i = 0; i < q.Rows.Count; i++)
        {
            var row = q.Rows[i];
            Color shade = i % 2 == 1 ? Color.FromHex(EvenRow) : Colors.White;
            table.Cell().Background(shade).BorderBottom(0.5f).BorderColor(Muted).Padding(1.5f, Unit.Millimetre)
                .AlignMiddle().Text(row.Label).FontSize(9);
            foreach (var col in q.Columns)
            {
                var selected = row.Selected == col;
                table.Cell().Background(shade).BorderBottom(0.5f).BorderColor(Muted).Padding(1.5f, Unit.Millimetre)
                    .AlignCenter().AlignMiddle()
                    .Width(5, Unit.Millimetre).Height(5, Unit.Millimetre)
                    .Border(1.5f).BorderColor(Accent).CornerRadius(2.5f, Unit.Millimetre)
                    .Background(selected ? Color.FromHex(Accent) : Colors.Transparent);
            }
        }
    }

    // e.g. "4 Sep 2026, 13:05 UTC". The PDF has no viewer time zone, so say UTC.
    public static string FormatSubmitted(DateTime? value) =>
        value?.ToUniversalTime().ToString("d MMM yyyy, HH:mm 'UTC'", CultureInfo.InvariantCulture) ?? "";

    // ASCII letters, digits, "-" and "_" only, so the name is safe in Content-Disposition
    // on every OS; the title part is capped at 60 characters.
    public static string FileName(string title, DateTime today)
    {
        var safe = UnsafeChars().Replace(title, "-");
        if (safe.Length > 60) safe = safe[..60];
        return $"{safe}-{today:yyyy-MM-dd}.pdf";
    }

    [GeneratedRegex("[^A-Za-z0-9_-]")]
    private static partial Regex UnsafeChars();
}
