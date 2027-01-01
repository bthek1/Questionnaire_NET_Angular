using System.Windows.Input;
using FormBuilder.Mobile.Core.Lists;

namespace FormBuilder.Mobile.Controls;

// One form or battery in a list.
public partial class ListRow : ContentView
{
	public static readonly BindableProperty TitleProperty = BindableProperty.Create(nameof(Title), typeof(string), typeof(ListRow), "");
	public static readonly BindableProperty DetailProperty = BindableProperty.Create(nameof(Detail), typeof(string), typeof(ListRow), "");
	public static readonly BindableProperty IsPrivateProperty = BindableProperty.Create(nameof(IsPrivate), typeof(bool), typeof(ListRow), false);
	public static readonly BindableProperty UnsentProperty = BindableProperty.Create(nameof(Unsent), typeof(string), typeof(ListRow), "",
		propertyChanged: (row, _, _) => ((ListRow)row).OnPropertyChanged(nameof(HasUnsent)));
	public static readonly BindableProperty StatusProperty = BindableProperty.Create(nameof(Status), typeof(FormStatus), typeof(ListRow), FormStatus.Pending);
	public static readonly BindableProperty StatusTextProperty = BindableProperty.Create(nameof(StatusText), typeof(string), typeof(ListRow), "");
	public static readonly BindableProperty CommandProperty = BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(ListRow));
	public static readonly BindableProperty CommandParameterProperty = BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(ListRow));

	public ListRow()
	{
		InitializeComponent();
		if (!TextSize.IsLarge) return;
		Grid.SetRow(State, 1);
		Grid.SetColumn(State, 0);
	}

	public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
	public string Detail { get => (string)GetValue(DetailProperty); set => SetValue(DetailProperty, value); }
	public bool IsPrivate { get => (bool)GetValue(IsPrivateProperty); set => SetValue(IsPrivateProperty, value); }
	public string Unsent { get => (string)GetValue(UnsentProperty); set => SetValue(UnsentProperty, value); }
	public bool HasUnsent => Unsent.Length > 0;
	public FormStatus Status { get => (FormStatus)GetValue(StatusProperty); set => SetValue(StatusProperty, value); }
	public string StatusText { get => (string)GetValue(StatusTextProperty); set => SetValue(StatusTextProperty, value); }
	public ICommand? Command { get => (ICommand?)GetValue(CommandProperty); set => SetValue(CommandProperty, value); }
	public object? CommandParameter { get => GetValue(CommandParameterProperty); set => SetValue(CommandParameterProperty, value); }
}
