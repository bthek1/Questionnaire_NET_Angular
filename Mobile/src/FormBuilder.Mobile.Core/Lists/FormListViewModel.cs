using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Api.Form.Models;
using FormBuilder.Mobile.Core.Bridge;

namespace FormBuilder.Mobile.Core.Lists;

public sealed record FormRow(string Name, string TypeTitle, FormStatus Status, Guid? TenantId, Guid? ShareToken)
{
    public string StatusLabel => Status.Label();

    // The public list blanks the share token of a submitted form, and only the share link opens one.
    public bool CanOpen => Status != FormStatus.Submitted && TenantId is not null && ShareToken is { } t && t != Guid.Empty;

    internal static FormRow From(FormDto dto) => new(
        dto.Name ?? "",
        dto.FormType?.Title ?? "",
        FormStatuses.Of(dto.StartedAt, dto.SubmittedAt),
        dto.TenantId,
        dto.ShareToken);
}

// The public forms of every organisation, as /forms shows them to a visitor.
public sealed partial class FormListViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator) : ListViewModel
{
    public static IReadOnlyList<Choice> Statuses { get; } =
        [Any, .. Enum.GetValues<FormStatus>().Select(s => new Choice(s.Label(), s.Query()))];

    // FORM_SORTS in the web app.
    public static IReadOnlyList<Choice> Sorts { get; } =
        [NewestFirst, OldestFirst, new("Last submitted", "-submittedAt"), ByName, ByType];

    public ObservableCollection<FormRow> Items { get; } = [];

    public override IReadOnlyList<Choice> StatusChoices => Statuses;
    public override IReadOnlyList<Choice> SortChoices => Sorts;
    public override string SearchLabel => "Search forms";
    public override string EmptyText => "No forms yet.";
    protected override string LoadError => "Could not load the forms.";
    protected override int Count => Items.Count;

    protected override void ClearRows() => Items.Clear();

    protected override async Task<int?> LoadRowsAsync(int page, CancellationToken cancel)
    {
        var result = await connections.Saved(settings, build).Form.Api.Public.Forms.GetAsync(c =>
        {
            c.QueryParameters.Page = page;
            c.QueryParameters.PageSize = PageSize;
            if (Search.Trim() is { Length: > 0 } search) c.QueryParameters.Search = search;
            if (Status.Value != "") c.QueryParameters.Status = Status.Value;
            if (Sort.Value != "") c.QueryParameters.Sort = Sort.Value;
        }, cancel);
        if (cancel.IsCancellationRequested) return null;
        foreach (var dto in result?.Items ?? []) Items.Add(FormRow.From(dto));
        return result?.Total;
    }

    [RelayCommand]
    private async Task OpenAsync(FormRow row)
    {
        if (!row.CanOpen) return;
        NeedsReload = true;
        await navigator.OpenFormAsync(new ShareLink(row.TenantId!.Value, row.ShareToken!.Value), row.Name);
    }
}
