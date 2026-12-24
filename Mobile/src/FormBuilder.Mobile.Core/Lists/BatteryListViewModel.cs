using System.Collections.ObjectModel;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Api.Form.Models;

namespace FormBuilder.Mobile.Core.Lists;

public sealed record BatteryRow(string Name, string TypeTitle, FormStatus Status, int Submitted, int Total)
{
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
            slots.Count);
    }
}

// The public batteries of every organisation, as /batteries shows them to a visitor, or with a
// Tenant those of one, as /o/<tenant>/batteries does. The API
// blanks their share tokens, so a row does not open: only the battery's link does.
public sealed class BatteryListViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator) : ListViewModel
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
        var api = connections.Saved(settings, build).Form.Api;
        var (search, status, sort) = (Sent(Search), Sent(Status.Value), Sent(Sort.Value));
        // Two endpoints with the same parameters, but Kiota gives each its own type.
        var result = Tenant is { } tenant
            ? await api.Tenants[tenant].Batteries.GetAsync(c =>
            {
                c.QueryParameters.Page = page;
                c.QueryParameters.PageSize = PageSize;
                c.QueryParameters.Search = search;
                c.QueryParameters.Status = status;
                c.QueryParameters.Sort = sort;
            }, cancel)
            : await api.Public.Batteries.GetAsync(c =>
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
}
