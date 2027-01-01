using FormBuilder.Mobile.Core.Offline;

namespace FormBuilder.Mobile.Pages;

public partial class KeptAnswersPage : ContentPage, IQueryAttributable
{
	public const string Route = "kept-answers";

	private readonly KeptAnswersViewModel _model;

	public KeptAnswersPage(KeptAnswersViewModel model)
	{
		InitializeComponent();
		BindingContext = _model = model;
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("row", out var row) && row is UnsentRow unsent) _ = _model.ShowAsync(unsent);
	}

	private async void OnDelete(object? sender, EventArgs e)
	{
		if (!await DisplayAlertAsync("Delete these answers?", "They are on no other device. This cannot be undone.", "Delete", "Cancel")) return;
		await _model.DeleteAsync();
		await Shell.Current.GoToAsync("..");
	}
}
