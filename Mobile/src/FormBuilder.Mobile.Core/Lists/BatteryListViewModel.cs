using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Api.Form.Models;
using FormBuilder.Mobile.Core.Bridge;

namespace FormBuilder.Mobile.Core.Lists;

public sealed record BatteryRow(string Name, string TypeTitle, FormStatus Status, int Submitted, int Total, ShareLink? Link = null, bool IsPrivate = false)
{
    // Only the own organisation's rows have a share token.
    public bool CanOpen => Status != FormStatus.Submitted && Link is not null;
    public string StatusLabel => Status.BatteryLabel();
    public string Details => $"{TypeTitle}, {Submitted} of {Total} submitted";

    internal static BatteryRow From(BatteryDto dto)
    {
        var slots = dto.Forms ?? [];
        return new(
            string.IsNullOrEmpty(dto.Name) ? "\u2014" : dto.Name,
            dto.BatteryTypeName ?? "",
            FormStatuses.OfBattery(dto.IsComplete == true, slots.Select(s => FormStatuses.Of(s.StartedAt, s.SubmittedAt))),
            slots.Count(s => s.SubmittedAt is not null),
            slots.Count,
            dto is { TenantId: { } tenant, ShareToken: { } token } && token != Guid.Empty ? new ShareLink(tenant, token) : null,
            dto.IsPublic == false);
    }
}

// The batteries of the own organisation, or the public batteries of every organisation, as
// /batteries shows them to an owner and to a visitor; or with a Tenant those of one, as
// /o/<tenant>/batteries does. The API blanks the share tokens of the public lists, so a row there
// does not open: only the battery's link does.
public sealed partial class BatteryListViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator)
    : ListViewModel(connections, settings, build)
{
    public static IReadOnlyList<Choice> Statuses { get; } =
        [Any, .. Enum.GetValues<FormStatus>().Select(s => new Choice(s.BatteryLabel(), s.Query()))];

    // BATTERY_SORTS in the web app.
    public static IReadOnlyList<Choice> Sorts { get; } = [NewestFirst, OldestFirst, ByName, ByType];

    public ObservableCollection<BatteryRow> Items { get; } = [];

    public override IReadOnlyList<Choice> StatusChoices => Statuses;
    public override IReadOnlyList<Choice> SortChoices => Sorts;
    public override string SearchLabel => "Search batteries";
    public override string EmptyText => "No batteries yet.";
    protected override string Kind => "batteries";
    public override string OtherLabel => "See the public forms";
    protected override Task OpenOtherAsync(Guid tenant) => navigator.OpenFormListAsync(tenant);
    protected override string LoadError => "Could not load the batteries.";
    protected override int Count => Items.Count;

    protected override void ClearRows() => Items.Clear();

    protected override async Task<int?> LoadRowsAsync(int page, CancellationToken cancel)
    {
        var (search, status, sort) = (Sent(Search), Sent(Status.Value), Sent(Sort.Value));
        // Three endpoints with the same parameters, but Kiota gives each its own type.
        var result = Tenant is { } tenant
            ? await Api.Tenants[tenant].Batteries.GetAsync(c =>
            {
                c.QueryParameters.Page = page;
                c.QueryParameters.PageSize = PageSize;
                c.QueryParameters.Search = search;
                c.QueryParameters.Status = status;
                c.QueryParameters.Sort = sort;
            }, cancel)
            : IsOwn ? await Api.Batteries.GetAsync(c =>
            {
                c.QueryParameters.Page = page;
                c.QueryParameters.PageSize = PageSize;
                c.QueryParameters.Search = search;
                c.QueryParameters.Status = status;
                c.QueryParameters.Sort = sort;
            }, cancel)
            : await Api.Public.Batteries.GetAsync(c =>
            {
                c.QueryParameters.Page = page;
                c.QueryParameters.PageSize = PageSize;
                c.QueryParameters.Search = search;
                c.QueryParameters.Status = status;
                c.QueryParameters.Sort = sort;
            }, cancel);
        if (cancel.IsCancellationRequested) return null;
        foreach (var dto in result?.Items ?? []) Items.Add(BatteryRow.From(dto));
        return result?.Total;
    }

    [RelayCommand]
    private async Task OpenAsync(BatteryRow row)
    {
        if (!row.CanOpen) return;
        NeedsReload = true;
        await navigator.OpenBatteryAsync(row.Link!);
    }
}
