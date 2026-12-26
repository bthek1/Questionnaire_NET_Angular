namespace FormBuilder.Mobile.Controls;

public partial class ListControls : ContentView
{
	private (bool Wide, bool Scopes)? _arranged;

	public ListControls()
	{
		InitializeComponent();
#if IOS
		// Android reads a picker's title as its name, iOS only its value: "All", without saying of what.
		foreach (var picker in new[] { Scope, Status, Sort }) SemanticProperties.SetDescription(picker, picker.Title);
#endif
		Scope.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(IsVisible)) Arrange(); };
	}

	protected override void OnSizeAllocated(double width, double height)
	{
		base.OnSizeAllocated(width, height);
		Arrange();
	}

	// One row when there is room, because in landscape every row of controls costs a row of the list.
	// On a phone the search is above, and with large text everything is below each other.
	private void Arrange()
	{
		if (Width <= 0) return;
		var large = TextSize.IsLarge;
		var next = (Wide: Width >= (large ? 900 : 560), Scopes: Scope.IsVisible);
		if (next == _arranged) return;
		_arranged = next;

		View[] shown = next.Scopes ? [Scope, Search, Status, Sort] : [Search, Status, Sort];
		Fields.ColumnDefinitions.Clear();
		if (next.Wide)
		{
			foreach (var view in shown)
			{
				Place(view, 0, Fields.ColumnDefinitions.Count, 1);
				Fields.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(view == Search ? 2 : 1, GridUnitType.Star)));
			}
			return;
		}
		Fields.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		Fields.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		Place(Scope, 0, 0, 2);
		Place(Search, 1, 0, 2);
		Place(Status, 2, 0, large ? 2 : 1);
		Place(Sort, large ? 3 : 2, large ? 0 : 1, large ? 2 : 1);
	}

	private static void Place(View view, int row, int column, int span)
	{
		Grid.SetRow(view, row);
		Grid.SetColumn(view, column);
		Grid.SetColumnSpan(view, span);
	}
}
