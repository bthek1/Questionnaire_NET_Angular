using FormBuilder.Mobile.Core.Lists;

namespace FormBuilder.Mobile.Pages;

public partial class FormsPage : ListPage
{
	// The list of one organisation; the tab holds the list of all of them.
	public const string Route = "organisation-forms";

	public FormsPage(FormListViewModel model)
	{
		InitializeComponent();
		Use(model, Rows);
	}
}
