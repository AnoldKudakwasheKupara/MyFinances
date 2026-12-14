using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Everything that isn't a tab: who is signed in, the rest of the
/// website's sections, settings and sign-out.
/// </summary>
public sealed class MorePage : ContentPage
{
	private readonly Session _session;
	private readonly SyncService _sync;

	private readonly Label _initial = new() { FontFamily = "MontserratBold", FontSize = 20, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
	private readonly Label _name = new() { FontFamily = "MontserratBold", FontSize = 17, LineBreakMode = LineBreakMode.TailTruncation };
	private readonly Label _email = new() { FontSize = 13, LineBreakMode = LineBreakMode.TailTruncation };

	public MorePage(Session session, SyncService sync)
	{
		_session = session;
		_sync = sync;

		Title = "More";
		_name.Style = Parts.Style("RowTitle");
		_email.Style = Parts.Style("Muted");

		var person = new Border
		{
			Style = Parts.Style("Card"),
			Content = new Grid
			{
				ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
				ColumnSpacing = 14,
				Children =
				{
					new Border
					{
						WidthRequest = 52,
						HeightRequest = 52,
						StrokeThickness = 0,
						StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 26 },
						BackgroundColor = Color.FromArgb("#10675D"),
						Content = _initial
					},
					new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { _name, _email } }.Column(1)
				}
			}
		};

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 18,
				Children =
				{
					person,
					Group("Your money",
						Row(Icons.ListCheck, "Monthly plan", "Left to spend, saving and this cycle's lines", MonthPlanRoutes.Month),
						Row(Icons.ClipboardCheck, "Monthly review", "Plan against what happened, and what to change next cycle", ReviewRoutes.Month),
						Row(Icons.Binoculars, "Watch list", "What needs attention, from your own numbers", ReviewRoutes.Watch),
						Row(Icons.Bank, "Accounts", "Banks, cash and mobile money", AppShell.Routes.Accounts),
						Row(Icons.PiggyBank, "Savings", "Saving rate, goals in order and what you have saved", AppShell.Routes.Goals),
						Row(Icons.Handshake, "People", "Who owes whom: lend, borrow, repayments and reminders", PeopleRoutes.People),
						Row(Icons.Debts, "Debts & loans", "What you owe and what's owed to you", AppShell.Routes.Debts),
						Row(Icons.Bills, "Bills & recurring", "Rent, utilities, subscriptions", AppShell.Routes.Bills),
						Row(Icons.Repeat, "Regular entries", "Salary, rent, support: confirm each with one tap", RecurringRoutes.List),
						Row(Icons.FileImport, "Import", "Paste a statement or upload a file, then review", ImportRoutes.Imports),
						Row(Icons.Vault, "Assets & liabilities", "Your net worth, what each asset cost and gained, and the trend", AppShell.Routes.Holdings),
						Row(ProjectsRoutes.Hammer, "Projects", "Budgets for building, an event or a small business", ProjectsRoutes.Projects),
						Row(Icons.CalendarCheck, "Year-end review", "Your financial year in totals, with a PDF", ReviewRoutes.Year),
						Row(Icons.Lightbulb, "Insights", "How your spending has moved, and costs that come each year", SharingRoutes.Insights),
						Row(Icons.Flag, "Starting position", "Where your money stood when you began", AppShell.Routes.Start)),
					Group("Organise",
						Row(Icons.Users, "Payers and payees", "Who your money comes from and goes to", PayerRoutes.Payers),
						Row(Icons.HouseUser, "Household", "Who spent it: you and the people you record for", HouseholdRoutes.Household),
						Row(Icons.Eye, "Shared household", "A plan someone shares with you, read-only", SharingRoutes.Shared),
						Row(Icons.Tags, "Categories", "Income and expense categories, groups and habits", AppShell.Routes.Categories),
						Row(Icons.Exchange, "Exchange rates", "Rates between your currencies", AppShell.Routes.ExchangeRates),
						Row(Icons.Bell, "Reminders", "Bills due, budgets over, debts late, people to ask", AppShell.Routes.Reminders)),
					Group("App",
						Row(Icons.Settings, "Settings", "Profile, preferences, security", AppShell.Routes.Settings),
						SignOutRow())
				}
			}
		};

		_session.MeChanged += () => MainThread.BeginInvokeOnMainThread(ShowPerson);
		ShowPerson();
	}

	private void ShowPerson()
	{
		var me = _session.Me;

		_name.Text = string.IsNullOrWhiteSpace(me?.FullName) ? "Signed in" : me.FullName;
		_email.Text = me?.Email ?? string.Empty;
		_initial.Text = string.IsNullOrWhiteSpace(me?.FullName) ? "?" : me.FullName.Trim()[0].ToString().ToUpperInvariant();
	}

	private static VerticalStackLayout Group(string title, params View[] rows)
	{
		var list = new VerticalStackLayout();

		for (var i = 0; i < rows.Length; i++)
		{
			if (i > 0)
				list.Children.Add(new BoxView { HeightRequest = 1, Margin = new Thickness(62, 0, 0, 0) }.Let(b =>
					b.SetAppThemeColor(BoxView.ColorProperty, Color.FromArgb("#EFEBE4"), Color.FromArgb("#262C30"))));

			list.Children.Add(rows[i]);
		}

		return new VerticalStackLayout
		{
			Spacing = 8,
			Children =
			{
				new Label { Text = title.ToUpperInvariant(), Style = Parts.Style("Eyebrow"), FontSize = 11, Margin = new Thickness(4, 0) },
				new Border { Style = Parts.Style("Card"), Padding = new Thickness(14, 4), Content = list }
			}
		};
	}

	private static Grid Row(string icon, string title, string detail, string route) =>
		Line(icon, title, detail, null, () => Shell.Current.GoToAsync(route));

	private Grid SignOutRow() => Line(Icons.SignOut, "Sign out", null, Palette.Expense, SignOutAsync);

	private static Grid Line(string icon, string title, string? detail, Color? ink, Func<Task> open)
	{
		var text = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
		var titleLabel = new Label { Text = title, Style = Parts.Style("RowTitle") };

		if (ink != null)
			titleLabel.TextColor = ink;

		text.Children.Add(titleLabel);

		if (detail != null)
			text.Children.Add(new Label { Text = detail, Style = Parts.Style("Muted"), FontSize = 12 });

		var row = new Grid
		{
			MinimumHeightRequest = 56,
			Padding = new Thickness(0, 10),
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 14,
			Children =
			{
				Parts.IconTile(icon, ink, 36),
				text.Column(1),
				new Label { Text = Icons.ChevronRight, FontFamily = "FA", FontSize = 12, TextColor = Palette.Muted, VerticalOptions = LayoutOptions.Center }.Column(2)
			}
		};

		SemanticProperties.SetDescription(row, detail == null ? title : $"{title}. {detail}");

		return row.OnTap(open);
	}

	private async Task SignOutAsync()
	{
		var waiting = await _sync.Outbox.CountAsync();

		var message = waiting == 0
			? "You'll need your password to sign in again."
			: waiting == 1
				? "One change hasn't reached the website yet and will be lost. Wait for a connection first to keep it."
				: $"{waiting} changes haven't reached the website yet and will be lost. Wait for a connection first to keep them.";

		if (await DisplayAlertAsync("Sign out?", message, "Sign out", "Cancel"))
			await ((App)Application.Current!).SignOutAsync();
	}
}
