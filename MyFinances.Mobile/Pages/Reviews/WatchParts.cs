using System.Globalization;
using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>Routes, outbox group and cache keys for the watch list, reviews and tips.</summary>
public static class ReviewRoutes
{
	public const string Watch = "watch";
	public const string WatchSettings = "watch-settings";
	public const string Month = "review-month";
	public const string Year = "review-year";

	/// <summary>Where mutes, rule changes, reviews and tip answers wait to be sent.</summary>
	public const string Group = "reviews";

	public const string WatchKey = "watch";
	public const string WatchSettingsKey = "watch-settings";

	public static string MonthKey(DateOnly? date) => date is { } d ? $"review-{d:yyyy-MM-dd}" : "review-latest";

	public static string YearKey(int? year) => year is { } y ? $"review-year-{y}" : "review-year";

	public static string MonthRoute(DateOnly? date) =>
		date is { } d ? $"{Month}?date={d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}" : Month;
}

/// <summary>
/// How the watch list and tips look on the phone: one card per item with
/// its reason, its figures and one action, as the website's "What needs
/// attention?" list. Facts, not judgement; colour always with a word.
/// </summary>
public static class WatchParts
{
	public static Color Ink(WatchLevel level) => level switch
	{
		WatchLevel.Urgent => Palette.Expense,
		WatchLevel.Warning => Palette.Warning,
		_ => Palette.Muted
	};

	public static string Word(WatchLevel level) => level switch
	{
		WatchLevel.Urgent => "Act now",
		WatchLevel.Warning => "Worth a look",
		_ => "For your information"
	};

	public static string Icon(WatchAction action) => action switch
	{
		WatchAction.Plan => Icons.ListCheck,
		WatchAction.Review => Icons.ClipboardCheck,
		WatchAction.Goal or WatchAction.Savings => Icons.PiggyBank,
		WatchAction.Bill => Icons.Bills,
		WatchAction.Debt => Icons.Debts,
		WatchAction.Person => Icons.Handshake,
		WatchAction.Habits => Icons.MugHot,
		WatchAction.Household => Icons.HouseUser,
		WatchAction.QuickAdd => Icons.Plus,
		WatchAction.Transactions => Icons.Transactions,
		WatchAction.Report => Icons.Reports,
		_ => Icons.Warning
	};

	/// <summary>The phone screen for an item's one action, from its action and its website link.</summary>
	public static string RouteFor(WatchItemResponse item)
	{
		var id = item.ActionId;
		var link = item.Link ?? string.Empty;

		return item.Action switch
		{
			WatchAction.Plan => MonthPlanRoutes.Month,
			WatchAction.Review => ReviewRoutes.MonthRoute(DateIn(link)),
			WatchAction.Goal when id != null => $"{AppShell.Routes.Goal}?id={id}",
			WatchAction.Goal or WatchAction.Savings => AppShell.Routes.Goals,
			WatchAction.Bill when id != null => $"{AppShell.Routes.Bill}?id={id}",
			WatchAction.Bill => AppShell.Routes.Bills,
			WatchAction.Debt when id != null => $"{AppShell.Routes.Debt}?id={id}",
			WatchAction.Debt => AppShell.Routes.Debts,
			WatchAction.Person when id != null => $"{PeopleRoutes.Person}?id={id}",
			WatchAction.Person => PeopleRoutes.People,
			WatchAction.Household => HouseholdRoutes.Household,
			WatchAction.QuickAdd => AppShell.Routes.QuickAdd,
			WatchAction.Transactions => "//" + AppShell.Tabs.Transactions,
			WatchAction.Habits or WatchAction.Report when ReportIn(link) is { } key => $"{ReportsPage.Route}?key={Uri.EscapeDataString(key)}",
			_ => "//" + AppShell.Tabs.Reports
		};
	}

	private static DateOnly? DateIn(string link)
	{
		var at = link.IndexOf("date=", StringComparison.OrdinalIgnoreCase);

		return at >= 0 && DateOnly.TryParseExact(link[(at + 5)..].Split('&')[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
			? d
			: null;
	}

	private static string? ReportIn(string link)
	{
		const string prefix = "/Reports/Show/";

		return link.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? link[prefix.Length..].Split('?', '#')[0] : null;
	}

	/// <summary>One item: level word, title, reason, figures, its action and Mute.</summary>
	public static Border ItemCard(WatchItemResponse item, Func<Task> mute)
	{
		var ink = Ink(item.Level);
		var tile = Parts.IconTile(Icon(item.Action), ink, 36, 10);

		var stack = new VerticalStackLayout
		{
			Spacing = 4,
			Children =
			{
				new Label { Text = Word(item.Level).ToUpperInvariant(), Style = Parts.Style("Eyebrow"), FontSize = 10, TextColor = ink },
				new Label { Text = item.Title, Style = Parts.Style("RowTitle") },
				PlanParts.Detail(Amounts.Text(item.Reason))
			}
		};

		foreach (var f in item.Figures)
		{
			stack.Children.Add(new Grid
			{
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				Children =
				{
					PlanParts.Muted(f.Label),
					new Label { Text = f.Value, FontFamily = "MontserratSemiBold", FontSize = 13 }.Column(1)
				}
			});
		}

		var act = new Button { Text = item.ActionText, Style = Parts.Style("LightButton"), Padding = new Thickness(12, 4) };
		act.Clicked += async (_, _) => await Shell.Current.GoToAsync(RouteFor(item));

		var muteButton = Parts.SmallButton("Mute this rule", mute);
		SemanticProperties.SetDescription(muteButton, $"Stop showing: {item.Title}");

		stack.Children.Add(new HorizontalStackLayout { Spacing = 8, Margin = new Thickness(0, 4, 0, 0), Children = { act, muteButton } });

		return new Border
		{
			Style = Parts.Style("Card"),
			Content = new Grid
			{
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
				ColumnSpacing = 12,
				Children = { tile.Let(t => t.VerticalOptions = LayoutOptions.Start), stack.Column(1) }
			}
		};
	}

	/// <summary>The watch list as the dashboard shows it: the items, and a link to the rest.</summary>
	public static View ListCard(WatchListResponse watch, Func<WatchItemResponse, Task> mute)
	{
		var stack = new VerticalStackLayout { Spacing = 10 };

		stack.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			Children =
			{
				new Label { Text = "What needs attention?", Style = Parts.Style("PanelTitle"), VerticalOptions = LayoutOptions.Center },
				Parts.SmallButton(watch.More > 0 ? $"All ({watch.Items.Count + watch.More})" : "Settings",
					() => Shell.Current.GoToAsync(watch.More > 0 ? ReviewRoutes.Watch : ReviewRoutes.WatchSettings)).Column(1)
			}
		});

		if (watch.Items.Count == 0)
		{
			stack.Children.Add(new Border
			{
				Style = Parts.Style("Card"),
				Content = PlanParts.Detail(watch.Muted > 0
					? $"Nothing needs attention. {watch.Muted} {(watch.Muted == 1 ? "rule is" : "rules are")} muted."
					: "Nothing needs attention right now.")
			});
		}

		foreach (var item in watch.Items)
			stack.Children.Add(ItemCard(item, () => mute(item)));

		return stack;
	}

	/// <summary>One tip: its reason, one action, Not now, Don't show this kind, and the guidance line.</summary>
	public static Border TipCard(TipResponse tip, Func<Task> snooze, Func<Task> mute)
	{
		var act = new Button { Text = tip.ActionText, Padding = new Thickness(12, 4) };
		act.Clicked += async (_, _) => await Shell.Current.GoToAsync(TipRoute(tip));

		return new Border
		{
			Style = Parts.Style("Card"),
			Content = new VerticalStackLayout
			{
				Spacing = 6,
				Children =
				{
					new HorizontalStackLayout
					{
						Spacing = 8,
						Children =
						{
							new Label { Text = Icons.Lightbulb, FontFamily = "FA", FontSize = 14, TextColor = Palette.Warning, VerticalOptions = LayoutOptions.Center },
							new Label { Text = "TIP", Style = Parts.Style("Eyebrow"), FontSize = 10, VerticalOptions = LayoutOptions.Center }
						}
					},
					new Label { Text = tip.Title, Style = Parts.Style("RowTitle") },
					PlanParts.Detail(Amounts.Text(tip.Reason)),
					act,
					new HorizontalStackLayout
					{
						Spacing = 4,
						Children = { Parts.SmallButton("Not now", snooze), Parts.SmallButton("Don't show this kind", mute) }
					},
					PlanParts.Muted(Amounts.Text(tip.Guidance))
				}
			}
		};
	}

	private static string TipRoute(TipResponse tip) => tip.Action switch
	{
		TipAction.Payday when tip.Link.StartsWith("/Goals/Details/", StringComparison.OrdinalIgnoreCase)
			&& int.TryParse(tip.Link["/Goals/Details/".Length..], out var id) => $"{AppShell.Routes.Goal}?id={id}",
		TipAction.EmergencyFund => $"{PlanRoutes.GoalForm}?kind=Emergency",
		TipAction.Plan => MonthPlanRoutes.Month,
		_ when tip.Link.StartsWith("/Goals/Create", StringComparison.OrdinalIgnoreCase) => PlanRoutes.GoalForm,
		_ => AppShell.Routes.Goals
	};
}
