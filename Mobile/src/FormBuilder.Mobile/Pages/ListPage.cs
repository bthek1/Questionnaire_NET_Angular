using FormBuilder.Mobile.Controls;
using FormBuilder.Mobile.Core.Lists;
using FormBuilder.Mobile.Core.Offline;
using FormBuilder.Mobile.Services;

namespace FormBuilder.Mobile.Pages;

// Loads its list when it first shows, and again after something was opened from it.
public abstract class ListPage : ContentPage, IQueryAttributable
{
	private bool _loaded;
	private CollectionView? _rows;
	private int _columns;
	private SyncService? _sync;

	protected void Use(ListViewModel model, CollectionView rows)
	{
		BindingContext = model;
		_rows = rows;
		SetColumns(1);
		// Rows arrive above the loading footer, and Android keeps the footer in place: without this
		// the list opens scrolled past its first row.
		model.FirstPageLoaded += () => Dispatcher.Dispatch(() =>
		{
			if (model.Total > 0) rows.ScrollTo(0, position: ScrollToPosition.Start, animate: false);
			Timeline.Mark("list");
		});
	}

	// Two columns on a tablet and on a phone in landscape.
	protected override void OnSizeAllocated(double width, double height)
	{
		base.OnSizeAllocated(width, height);
		if (width > 0) SetColumns(width >= 600 && !TextSize.IsLarge ? 2 : 1);
	}

	private void SetColumns(int columns)
	{
		if (_rows is null || columns == _columns) return;
		_columns = columns;
		_rows.ItemsLayout = new GridItemsLayout(columns, ItemsLayoutOrientation.Vertical) { HorizontalItemSpacing = 8, VerticalItemSpacing = 8 };
	}

	// Shell calls this before the page appears, so the first load is already the organisation's.
	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (BindingContext is ListViewModel model && query.TryGetValue("tenant", out var tenant)) model.Tenant = (Guid)tenant;
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		Timeline.Mark("list page");
		if (BindingContext is not ListViewModel model) return;
		_sync ??= IPlatformApplication.Current?.Services.GetService<SyncService>();
		_sync?.Refreshed += OnRefreshed;
		if (_loaded)
		{
			model.ReturnCommand.Execute(null);
			return;
		}
		_loaded = true;
		model.LoadCommand.Execute(null);
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();
		_sync?.Refreshed -= OnRefreshed;
	}

	private void OnRefreshed() => Dispatcher.Dispatch(() => _ = (BindingContext as ListViewModel)?.SyncedAsync());
}
