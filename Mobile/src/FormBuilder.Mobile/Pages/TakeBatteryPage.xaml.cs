using System.ComponentModel;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Batteries;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Offline;

namespace FormBuilder.Mobile.Pages;

// The forms of a battery, one after the other in one web view.
public partial class TakeBatteryPage : SurveyPage, IQueryAttributable
{
	public const string Route = "take-battery";

	private readonly BatteryViewModel _model;
	private bool _opened;

	public TakeBatteryPage(BatteryViewModel model, Connections connections, ISettings settings, BuildInfo build, INavigator navigator, Outbox outbox)
		: base(connections, settings, build, navigator, outbox)
	{
		InitializeComponent();
		BindingContext = _model = model;
		_model.PropertyChanged += OnModelChanged;
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (_opened || query["link"] is not ShareLink link) return;
		_opened = true;
		_ = _model.OpenAsync(link);
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		_model.ReturnCommand.Execute(null);
	}

	private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName != nameof(BatteryViewModel.Slot) || _model.Slot is not { } slot || IsClosed) return;
		if (HasForm) ShowNext(slot);
		else SurveyHolder.Content = ShowForm(slot, slot: true, submitted: () => _model.LoadCommand.Execute(null));
	}
}
