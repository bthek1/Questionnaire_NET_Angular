using FormBuilder.Mobile.Core.Offline;

namespace FormBuilder.Mobile.Pages;

public partial class SyncPage : ContentPage
{
	public const string Route = "sync";

	private readonly SyncViewModel _model;

	public SyncPage(SyncViewModel model)
	{
		InitializeComponent();
		BindingContext = _model = model;
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		_model.Sync.Refreshed += Load;
		Load();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();
		_model.Sync.Refreshed -= Load;
	}

	private void Load() => Dispatcher.Dispatch(() => _model.LoadCommand.Execute(null));
}
