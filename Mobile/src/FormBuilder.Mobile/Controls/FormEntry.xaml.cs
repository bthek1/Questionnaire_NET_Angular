using FormBuilder.Mobile.Core.Accounts;

namespace FormBuilder.Mobile.Controls;

// A labelled text field with its message, or its hint while there is none.
public partial class FormEntry : ContentView
{
	public static readonly BindableProperty LabelProperty = BindableProperty.Create(nameof(Label), typeof(string), typeof(FormEntry), "");
	public static readonly BindableProperty HintProperty = BindableProperty.Create(nameof(Hint), typeof(string), typeof(FormEntry), "");
	public static readonly BindableProperty ValueProperty = BindableProperty.Create(nameof(Value), typeof(FormField), typeof(FormEntry));
	public static readonly BindableProperty IsPasswordProperty = BindableProperty.Create(nameof(IsPassword), typeof(bool), typeof(FormEntry), false);
	public static readonly BindableProperty KeyboardProperty = BindableProperty.Create(nameof(Keyboard), typeof(Keyboard), typeof(FormEntry), Keyboard.Plain);

	public FormEntry() => InitializeComponent();

	public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
	public string Hint { get => (string)GetValue(HintProperty); set => SetValue(HintProperty, value); }
	public FormField? Value { get => (FormField?)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
	public bool IsPassword { get => (bool)GetValue(IsPasswordProperty); set => SetValue(IsPasswordProperty, value); }
	public Keyboard Keyboard { get => (Keyboard)GetValue(KeyboardProperty); set => SetValue(KeyboardProperty, value); }
}
