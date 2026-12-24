using FormBuilder.Mobile.Core.Lists;

namespace FormBuilder.Mobile.Controls;

public partial class StatusBadge : ContentView
{
	public static readonly BindableProperty StatusProperty = BindableProperty.Create(nameof(Status), typeof(FormStatus), typeof(StatusBadge), FormStatus.Pending);
	public static readonly BindableProperty TextProperty = BindableProperty.Create(nameof(Text), typeof(string), typeof(StatusBadge), "");

	public StatusBadge() => InitializeComponent();

	public FormStatus Status { get => (FormStatus)GetValue(StatusProperty); set => SetValue(StatusProperty, value); }
	public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
}
