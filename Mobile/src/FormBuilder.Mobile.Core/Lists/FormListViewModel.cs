using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Api.Form.Models;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Offline;

namespace FormBuilder.Mobile.Core.Lists;

public sealed record FormRow(string Name, string TypeTitle, FormStatus Status, Guid? TenantId, Guid? ShareToken, bool IsPrivate = false, string Unsent = "")
{
    public string StatusLabel => Status.Label();

    // The public list blanks the share token of a submitted form, and only the share link opens one.
    public bool CanOpen => Status != FormStatus.Submitted && TenantId is not null && ShareToken is { } t && t != Guid.Empty;

    internal static FormRow From(FormDto dto) => new(
        string.IsNullOrEmpty(dto.Name) ? "\u2014" : dto.Name,
        dto.FormType?.Title ?? "",
        FormStatuses.Of(dto.StartedAt, dto.SubmittedAt),
        dto.TenantId,
        dto.ShareToken,
        dto.FormType?.IsPublic == false);
}

// The forms of the own organisation, or the public forms of every organisation, as /forms shows
// them to an owner and to a visitor; or with a Tenant those
// of one, as /o/<tenant>/forms does.
public sealed partial class FormListViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator, OfflineStore? store = null)
    : ListViewModel(connections, settings, build)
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
    protected override string Kind => "forms";
    public override string OtherLabel => "See the public batteries";
    protected override Task OpenOtherAsync(Guid tenant) => navigator.OpenBatteryListAsync(tenant);
    protected override string LoadError => "Could not load the forms.";
    protected override int Count => Items.Count;

    protected override void ClearRows() => Items.Clear();

    protected override async Task<int?> LoadRowsAsync(int page, CancellationToken cancel)
    {
        var (search, status, sort) = (Sent(Search), Sent(Status.Value), Sent(Sort.Value));
        // Three endpoints with the same parameters, but Kiota gives each its own type.
        var result = Tenant is { } tenant
            ? await Api.Tenants[tenant].Forms.GetAsync(c =>
            {
                c.QueryParameters.Page = page;
                c.QueryParameters.PageSize = PageSize;
                c.QueryParameters.Search = search;
                c.QueryParameters.Status = status;
                c.QueryParameters.Sort = sort;
            }, cancel)
            : IsOwn ? await Api.Forms.GetAsync(c =>
            {
                c.QueryParameters.Page = page;
                c.QueryParameters.PageSize = PageSize;
                c.QueryParameters.Search = search;
                c.QueryParameters.Status = status;
                c.QueryParameters.Sort = sort;
            }, cancel)
            : await Api.Public.Forms.GetAsync(c =>
            {
                c.QueryParameters.Page = page;
                c.QueryParameters.PageSize = PageSize;
                c.QueryParameters.Search = search;
                c.QueryParameters.Status = status;
                c.QueryParameters.Sort = sort;
            }, cancel);
        if (cancel.IsCancellationRequested) return null;
        foreach (var dto in result?.Items ?? []) Items.Add(FormRow.From(dto));
        return result?.Total;
    }

    private DateTimeOffset? _savedAt;

    protected override async Task<bool> HasSavedAsync()
    {
        _savedAt = store is null ? null : (await store.LastSyncAsync(Server))?.At;
        return _savedAt is not null;
    }

    protected override async Task<int?> LoadSavedRowsAsync(int page)
    {
        var tenant = Tenant ?? (IsOwn ? Session.User?.TenantId : null);
        var saved = await store!.SavedFormsAsync(Server, new(tenant, Search, Status.Value, Sort.Value), page, PageSize);
        foreach (var form in saved.Forms)
            Items.Add(new(form.Name is "" ? "\u2014" : form.Name, form.TypeTitle, form.IsStarted ? FormStatus.InProgress : FormStatus.Pending, form.Link.Tenant, form.Link.Token));
        var missing = Status.Value == FormStatus.Submitted.Query() ? " Submitted forms need a connection." : IsOwn ? " Private forms need a connection." : "";
        SavedNotice = $"Offline. These forms were saved on this phone on {_savedAt!.Value.ToLocalTime():d MMM, HH:mm}.{missing}";
        return saved.Total;
    }

    // Rows whose answers the server does not have yet.
    protected override async Task<bool> MarkWaitingAsync()
    {
        if (store is null) return false;
        var unsent = (await store.UnsentFormsAsync(Server)).ToDictionary(f => f.Link.Token, f => f.Problem is null ? "Waiting to send" : "Needs attention");
        var wasSent = false;
        for (var i = 0; i < Items.Count; i++)
        {
            var row = Items[i];
            var text = unsent.GetValueOrDefault(row.ShareToken ?? Guid.Empty, "");
            if (row.Unsent == text) continue;
            Items[i] = row with { Unsent = text };
            wasSent |= text == "";
        }
        return wasSent;
    }

    [RelayCommand]
    private async Task OpenAsync(FormRow row)
    {
        if (!row.CanOpen) return;
        NeedsReload = true;
        await navigator.OpenFormAsync(new ShareLink(row.TenantId!.Value, row.ShareToken!.Value), row.Name);
    }
}
