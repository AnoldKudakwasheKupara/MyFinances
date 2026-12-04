using Microsoft.Maui.Controls.Shapes;
using MyFinances.Mobile.Core;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Pieces every main screen shares since the redesign: the round "+"
/// button, grey placeholders while a list loads, the ⓘ that holds a
/// screen's explanation, and the sync sign in the top bar.
/// </summary>
public static class Kit
{
	// ---------- The "+" button ----------

	/// <summary>
	/// Lays the round "+" button over a screen's content, bottom right,
	/// clear of the list's last row. Returns what to set as the page's Content.
	/// </summary>
	public static Grid WithFab(View content, Func<Task> add, string description = "Add")
	{
		var fab = Fab(add, description);

		return new Grid { Children = { content, fab } };
	}

	public static Border Fab(Func<Task> add, string description = "Add")
	{
		var fab = new Border
		{
			WidthRequest = 60,
			HeightRequest = 60,
			Margin = new Thickness(0, 0, 18, 18),
			HorizontalOptions = LayoutOptions.End,
			VerticalOptions = LayoutOptions.End,
			StrokeThickness = 0,
			StrokeShape = new RoundRectangle { CornerRadius = 30 },
			BackgroundColor = Color.FromArgb("#7E6E1E"),
			Shadow = new Shadow { Brush = Brush.Black, Opacity = 0.25f, Radius = 10, Offset = new Point(0, 4) },
			Content = new Label
			{
				Text = "+",
				FontFamily = "FA",
				FontSize = 22,
				TextColor = Colors.White,
				HorizontalOptions = LayoutOptions.Center,
				VerticalOptions = LayoutOptions.Center
			}
		};

		SemanticProperties.SetDescription(fab, description);
		AutomationProperties.SetIsInAccessibleTree(fab, true);

		return fab.OnTap(add);
	}

	/// <summary>The "+" that opens quick add, the way to record money in and out.</summary>
	public static Task OpenQuickAdd() => Shell.Current.GoToAsync(AppShell.Routes.QuickAdd);

	// ---------- Loading ----------

	/// <summary>
	/// Grey rows the shape of the list that is on its way, so a screen
	/// never sits blank behind a spinner.
	/// </summary>
	public static VerticalStackLayout Skeleton(int rows = 6, double rowHeight = 64)
	{
		var stack = new VerticalStackLayout { Spacing = 10 };

		for (var i = 0; i < rows; i++)
		{
			var circle = new BoxView { WidthRequest = 36, HeightRequest = 36, CornerRadius = 10 };
			var line1 = new BoxView { HeightRequest = 12, CornerRadius = 6, WidthRequest = 150 + (i * 37 % 80), HorizontalOptions = LayoutOptions.Start };
			var line2 = new BoxView { HeightRequest = 10, CornerRadius = 5, WidthRequest = 90 + (i * 53 % 60), HorizontalOptions = LayoutOptions.Start };
			var amount = new BoxView { HeightRequest = 12, CornerRadius = 6, WidthRequest = 64, VerticalOptions = LayoutOptions.Center };

			foreach (var box in new[] { circle, line1, line2, amount })
				box.SetAppThemeColor(BoxView.ColorProperty, Color.FromArgb("#ECE8E0"), Color.FromArgb("#262C30"));

			stack.Children.Add(new Grid
			{
				HeightRequest = rowHeight,
				Padding = new Thickness(16, 12),
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 12,
				Children =
				{
					circle,
					new VerticalStackLayout { Spacing = 8, VerticalOptions = LayoutOptions.Center, Children = { line1, line2 } }.Column(1),
					amount.Column(2)
				}
			});
		}

		// A gentle pulse, so it reads as "loading" rather than "empty".
		stack.Loaded += async (_, _) =>
		{
			while (stack.IsVisible && stack.Handler != null)
			{
				await stack.FadeToAsync(0.55, 700);
				await stack.FadeToAsync(1, 700);
			}
		};

		return stack;
	}

	// ---------- What a screen is for ----------

	/// <summary>
	/// The explanation the website prints under each heading, kept behind
	/// an ⓘ in the top bar so the screen starts with what matters.
	/// </summary>
	public static void AddInfo(ContentPage page, string text)
	{
		var info = new ToolbarItem
		{
			Text = "About this screen",
			Order = ToolbarItemOrder.Primary,
			IconImageSource = new FontImageSource { FontFamily = "FA", Glyph = "", Size = 18, Color = Palette.Muted }
		};

		info.Clicked += async (_, _) => await page.DisplayAlertAsync(page.Title, text, "OK");
		page.ToolbarItems.Add(info);
	}

	// ---------- Sync ----------

	/// <summary>
	/// Draws the page again when amounts are hidden or shown on this phone,
	/// while the page is on screen.
	/// </summary>
	public static void RedrawOnAmounts(ContentPage page, Func<Task> redraw)
	{
		void OnChanged() => MainThread.BeginInvokeOnMainThread(async () => await redraw());

		page.Appearing += (_, _) => Amounts.Changed += OnChanged;
		page.Disappearing += (_, _) => Amounts.Changed -= OnChanged;
	}

	/// <summary>
	/// A small sign in the top bar for what has and hasn't reached the
	/// website: a cloud when all is sent, a cloud with an arrow while
	/// changes wait, a warning when one was turned down, a crossed wifi
	/// when offline. Tapping it says which, and sends now.
	/// </summary>
	public static void AddSyncSign(ContentPage page, SyncService sync)
	{
		var item = new ToolbarItem { Text = "Sync", Order = ToolbarItemOrder.Primary };

		async Task RefreshAsync()
		{
			var (glyph, color, _) = await StateAsync(sync);
			item.IconImageSource = new FontImageSource { FontFamily = "FA", Glyph = glyph, Size = 17, Color = color };
		}

		item.Clicked += async (_, _) =>
		{
			var (_, _, words) = await StateAsync(sync);

			if (await page.DisplayAlertAsync("Sync", words, "Send now", "Close"))
			{
				await sync.SendAsync();
				Feedback.Done(sync.LastOutcome == SyncOutcome.Done ? "Everything is on the website." : "Not sent yet; it will try again.");
			}
		};

		sync.Changed += () => _ = RefreshAsync();
		Connectivity.Current.ConnectivityChanged += (_, _) => MainThread.BeginInvokeOnMainThread(() => _ = RefreshAsync());
		page.Appearing += (_, _) => _ = RefreshAsync();

		page.ToolbarItems.Insert(0, item);
		_ = RefreshAsync();
	}

	private static async Task<(string Glyph, Color Color, string Words)> StateAsync(SyncService sync)
	{
		var ops = await sync.Outbox.AllAsync();
		var failed = ops.Count(o => o.Failed);
		var waiting = ops.Count - failed;
		var offline = Connectivity.Current.NetworkAccess != NetworkAccess.Internet;

		if (failed > 0)
			return ("", Palette.Expense, failed == 1
				? "The website turned one change down. Open it from its screen to fix or discard it."
				: $"The website turned {failed} changes down. Open them from their screens to fix or discard them.");

		if (offline)
			return ("", Palette.Warning, waiting == 0
				? "You're offline. You can keep recording; changes are sent when the connection is back."
				: $"You're offline. {Waiting(waiting)} on your phone and go as soon as the connection is back.");

		if (waiting > 0)
			return ("", Palette.Warning, $"{Waiting(waiting)} on your phone, on their way to the website.");

		return ("", Palette.Muted, "Everything is on the website.");
	}

	private static string Waiting(int n) => n == 1 ? "One change is saved" : $"{n} changes are saved";
}

internal static class ViewExtensions
{
	/// <summary>Sets something on a view while building it: <c>new Button().Let(b => b.Text = "Go")</c>.</summary>
	public static T Let<T>(this T view, Action<T> change)
	{
		change(view);
		return view;
	}
}
