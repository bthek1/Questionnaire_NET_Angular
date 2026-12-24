using FormBuilder.Mobile.Core.Lists;

namespace FormBuilder.Mobile.Pages;

// Loads its list when it first shows, and again after something was opened from it.
public abstract class ListPage : ContentPage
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
