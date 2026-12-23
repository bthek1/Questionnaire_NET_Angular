using FormBuilder.Mobile.Core.Lists;

namespace FormBuilder.Mobile.Pages;

public partial class FormsPage : ContentPage
{
	private readonly FormListViewModel _model;
	private bool _loaded;

	public FormsPage(FormListViewModel model)
	{
		InitializeComponent();
		BindingContext = _model = model;
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		if (_loaded) return;
		_loaded = true;
		_model.LoadCommand.Execute(null);
	}
}
