namespace FormBuilder.Mobile.Controls;

// An error text. A screen reader says it when it appears: the user's finger is still on the button.
public sealed class ErrorLabel : Label
{
	public ErrorLabel() => this.SetAppThemeColor(TextColorProperty, Color.FromArgb("#DC2626"), Color.FromArgb("#F87171"));

#if ANDROID
	protected override void OnHandlerChanged()
	{
		base.OnHandlerChanged();
		if (Handler?.PlatformView is Android.Views.View view) view.AccessibilityLiveRegion = Android.Views.AccessibilityLiveRegion.Polite;
	}
#endif
}
