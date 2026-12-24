namespace FormBuilder.Mobile.Controls;

public static class TextSize
{
	// The text size the user chose for the phone. Android rebuilds the activity, and with it every
	// page, when this changes, so a layout can ask once.
	public static bool IsLarge =>
#if ANDROID
		Android.App.Application.Context.Resources?.Configuration?.FontScale >= 1.3f;
#else
		false;
#endif
}
