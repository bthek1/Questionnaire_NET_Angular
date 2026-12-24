using FormBuilder.Mobile.Core.Lists;

namespace FormBuilder.Mobile.Pages;

public partial class FormsPage : ListPage
{
	public FormsPage(FormListViewModel model)
	{
		InitializeComponent();
		Use(model, Rows);
	}
}
