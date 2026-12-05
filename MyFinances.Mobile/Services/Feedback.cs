namespace MyFinances.Mobile.Services;

/// <summary>
/// Small signs that something happened: a short message at the bottom
/// of the screen ("Saved"), a light buzz, and "Undo" for a delete. The
/// message is Android's own Snackbar, so it looks and behaves as people
/// expect and never covers a button for long.
/// </summary>
public static class Feedback
{
	/// <summary>"Saved", "Saved on your phone…": a message that goes by itself.</summary>
	public static void Done(string message)
	{
		Buzz();
		Show(message, null, null, TimeSpan.FromSeconds(3));
	}

	/// <summary>
	/// A change that can be taken back for a few seconds. <paramref name="commit"/>
	/// runs when the message goes without Undo being tapped; <paramref name="undo"/>
	/// runs instead when it is. Exactly one of them runs.
	/// </summary>
	public static void WithUndo(string message, Func<Task> commit, Func<Task> undo, int seconds = 5)
	{
		Buzz();

		var settled = 0;

		async Task Once(Func<Task> action)
		{
			if (Interlocked.Exchange(ref settled, 1) == 0)
				await action();
		}

		Show(message, "Undo", () => MainThread.BeginInvokeOnMainThread(async () => await Once(undo)), TimeSpan.FromSeconds(seconds));

		// Whatever happens to the message (dismissed, the screen changed), the change is made.
		_ = Task.Delay(TimeSpan.FromSeconds(seconds + 0.5)).ContinueWith(_ =>
			MainThread.BeginInvokeOnMainThread(async () => await Once(commit)));
	}

	/// <summary>A message with one action, such as "Cover it", that stays a little longer.</summary>
	public static void WithAction(string message, string action, Func<Task> act, int seconds = 8)
	{
		Buzz();
		Show(message, action, () => MainThread.BeginInvokeOnMainThread(async () => await act()), TimeSpan.FromSeconds(seconds));
	}

	/// <summary>A light tap felt in the hand, on saves and deletes.</summary>
	public static void Buzz()
	{
		try
		{
			HapticFeedback.Default.Perform(HapticFeedbackType.Click);
		}
		catch (Exception)
		{
			// Not every phone can.
		}
	}

	private static void Show(string message, string? action, Action? onAction, TimeSpan length) =>
		MainThread.BeginInvokeOnMainThread(() =>
		{
#if ANDROID
			var activity = Platform.CurrentActivity;
			var root = activity?.FindViewById(Android.Resource.Id.Content);

			if (root == null)
				return;

			var bar = Google.Android.Material.Snackbar.Snackbar.Make(root, message, (int)length.TotalMilliseconds);

			if (action != null && onAction != null)
				bar.SetAction(action, _ => onAction());

			// Above the tab bar, in the app's colours.
			bar.SetBackgroundTint(Android.Graphics.Color.ParseColor("#1E293B"));
			bar.SetActionTextColor(Android.Graphics.Color.ParseColor("#C2B480"));
			bar.Show();
#endif
		});
}
