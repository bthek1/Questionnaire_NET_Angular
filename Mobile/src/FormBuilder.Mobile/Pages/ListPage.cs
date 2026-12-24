using FormBuilder.Mobile.Core.Lists;

namespace FormBuilder.Mobile.Pages;

// Loads its list when it first shows, and again after something was opened from it.
public abstract class ListPage : ContentPage, IQueryAttributable
{
	private bool _loaded;

	protected void Use(ListViewModel model, CollectionView rows)
	{
		BindingContext = model;
		// Rows arrive above the loading footer, and Android keeps the footer in place: without this
		// the list opens scrolled past its first row.
		model.FirstPageLoaded += () => Dispatcher.Dispatch(() =>
		{
			if (model.Total > 0) rows.ScrollTo(0, position: ScrollToPosition.Start, animate: false);
		});
	}

	// Shell calls this before the page appears, so the first load is already the organisation's.
	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (BindingContext is ListViewModel model && query.TryGetValue("tenant", out var tenant)) model.Tenant = (Guid)tenant;
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		if (BindingContext is not ListViewModel model) return;
		if (_loaded)
		{
			model.ReturnCommand.Execute(null);
			return;
		}
		_loaded = true;
		model.LoadCommand.Execute(null);
	}
}
