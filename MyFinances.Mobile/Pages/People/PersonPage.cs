using System.Globalization;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// One person, as the right side of the website's People page: where
/// they stand in each currency, Record repayment (all of it in one tap,
/// or part with a note), a reminder to ask for repayment, Lend and
/// Borrow, their loans with the terms, and the history of loans,
/// repayments and money given or received.
/// </summary>
public sealed class PersonPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _body = new() { Spacing = 16 };
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };
	private readonly RefreshView _refresher;

	private int _id;
	private PersonLedgerResponse? _person;

	public PersonPage(ApiClient api, DataStore data, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;

		Title = "Person";
		Kit.RedrawOnAmounts(this, LoadAsync);
		Kit.AddInfo(this, "Everything with this person: loans each way, repayments, and money given or received. " +
			"A repayment is spread over their open loans, oldest first.");

		_refresher = new RefreshView
		{
			Content = new ScrollView
			{
				Content = new VerticalStackLayout
				{
					Padding = new Thickness(16, 16, 16, 32),
					Spacing = 16,
					Children = { _notice, _waiting, _body }
				}
			}
		};
		_refresher.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FAF9F6"), Color.FromArgb("#111517"));
		_refresher.Refreshing += async (_, _) =>
		{
			_sync.Kick();
			await LoadAsync();
			_refresher.IsRefreshing = false;
		};

		Content = _refresher;

		_sync.Sent += () => MainThread.BeginInvokeOnMainThread(async () => await LoadAsync());
		_sync.Changed += () => MainThread.BeginInvokeOnMainThread(async () => await _changes.ShowWaitingAsync(_waiting, PeopleRoutes.Group));
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("id", out var id))
			_id = int.Parse(id.ToString()!, CultureInfo.InvariantCulture);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		if (_id == 0)
			return;

		var loaded = await _data.LoadAsync(PeopleRoutes.CacheKeyOf(_id), () => _api.GetAsync<PersonLedgerResponse>($"people/{_id}"));
		var value = loaded.Value;

		// Without a connection and no copy of this one, the list's row will do.
		if (value == null && (await _data.CachedAsync<PeopleResponse>(PeopleRoutes.CacheKey))?.People.FirstOrDefault(p => p.CounterpartyId == _id) is { } row)
			value = new PersonLedgerResponse(row, [], []);

		_notice.Show(loaded.Problem);

		if (value != null)
			Draw(value);

		await _changes.ShowWaitingAsync(_waiting, PeopleRoutes.Group);
	}

	private void Draw(PersonLedgerResponse person)
	{
		_person = person;
		var p = person.Person;
		Title = p.Name;
		_body.Children.Clear();

		// ----- Where they stand -----

		var head = new VerticalStackLayout { Spacing = 6 };
		var top = new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 12,
			Children =
			{
				PeopleWords.Avatar(p.Name),
				new VerticalStackLayout
				{
					Spacing = 2,
					VerticalOptions = LayoutOptions.Center,
					Children =
					{
						new Label { Text = p.Name, Style = Parts.Style("PanelTitle"), FontSize = 18 },
						new Label { Text = PeopleWords.Standing(p.Standing) + (p.NextDue is { } due ? $" · due {due:d MMM yyyy}" : ""), Style = Parts.Style("Muted") }
					}
				}.Column(1)
			}
		};

		if (PeopleWords.Badge(p) is { } badge)
		{
			badge.VerticalOptions = LayoutOptions.Center;
			top.Children.Add(badge.Column(2));
		}

		head.Children.Add(top);

		foreach (var a in p.Amounts)
		{
			var words = new List<string>();

			if (a.OwedToMe > 0)
				words.Add($"owes you {Amounts.Format(a.OwedToMe, a.Currency)}");

			if (a.IOwe > 0)
				words.Add($"you owe {Amounts.Format(a.IOwe, a.Currency)}");

			head.Children.Add(new Grid
			{
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				Children =
				{
					new Label { Text = string.Join(", ", words), Style = Parts.Style("Secondary"), VerticalOptions = LayoutOptions.Center },
					new Label { Text = PeopleWords.Signed(a.Net, a.Currency), Style = Parts.Style("Amount"), FontSize = 18, TextColor = a.Net > 0 ? Palette.Income : Palette.Head }.Column(1)
				}
			});
		}

		if (p.RemindOn is { } on)
			head.Children.Add(new Label { Text = p.ReminderDue ? $"Reminder due: ask {p.Name} about it." : $"Reminder set for {on:d MMM yyyy}.", Style = Parts.Style("Secondary"), TextColor = p.ReminderDue ? Palette.Warning : Palette.Muted });

		_body.Children.Add(new Border { Style = Parts.Style("Card"), Content = head });

		// ----- Actions -----

		var open = person.Debts.Where(d => d.Status == DebtStatus.Active && d.Outstanding > 0).ToList();
		var actions = new VerticalStackLayout { Spacing = 10 };

		if (open.Count > 0)
		{
			var repay = new Button { Text = "Record repayment" };
			repay.Clicked += async (_, _) => await RepayAsync();
			actions.Children.Add(repay);
		}

		var lend = new Button { Text = "Lend", Style = Parts.Style("LightButton") };
		lend.Clicked += async (_, _) => await PeoplePage.OpenQuickAddAsync(TransactionType.DebtOut, p.Name);
		var borrow = new Button { Text = "Borrow", Style = Parts.Style("LightButton") };
		borrow.Clicked += async (_, _) => await PeoplePage.OpenQuickAddAsync(TransactionType.DebtIn, p.Name);

		var row = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, Children = { lend, borrow.Column(1) } };

		if (open.Any(d => d.Direction == DebtDirection.OwedToMe) || p.RemindOn != null)
		{
			var remind = new Button { Text = "Remind", Style = Parts.Style("LightButton") };
			remind.Clicked += async (_, _) => await RemindAsync();
			row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
			row.Children.Add(remind.Column(2));
		}

		actions.Children.Add(row);
		_body.Children.Add(actions);

		// ----- Loans, with their terms -----

		if (person.Debts.Count > 0)
		{
			var list = new VerticalStackLayout();
			list.Children.Add(new Label { Text = "Loans", Style = Parts.Style("PanelTitle"), Padding = new Thickness(16, 14, 16, 6) });

			foreach (var d in person.Debts)
			{
				list.Children.Add(new BoxView { Style = Parts.Style("Rule") });

				var sub = d.Direction == DebtDirection.OwedToMe ? "Lent" : "Borrowed";
				sub += $" {d.StartDate:d MMM yyyy}";

				if (d.DueDate is { } dueOn)
					sub += $" · due {dueOn:d MMM yyyy}";

				list.Children.Add(new Grid
				{
					Padding = new Thickness(16, 12),
					ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
					ColumnSpacing = 12,
					Children =
					{
						new VerticalStackLayout
						{
							Spacing = 2,
							Children =
							{
								new Label { Text = d.Description, Style = Parts.Style("RowTitle") },
								new Label { Text = sub, Style = Parts.Style("Muted") }
							}
						},
						new VerticalStackLayout
						{
							Spacing = 4,
							Children =
							{
								new Label { Text = Amounts.Format(d.Outstanding, d.Currency), Style = Parts.Style("Amount"), HorizontalOptions = LayoutOptions.End },
								DebtWords.State(d, LayoutOptions.End)
							}
						}.Column(1)
					}
				}.OnTap(() => Shell.Current.GoToAsync($"{DebtRoutes.Debt}?id={d.Id}")));
			}

			_body.Children.Add(new Border { Style = Parts.Style("Card"), Padding = 0, Content = list });
		}

		// ----- History -----

		if (person.Timeline.Count > 0)
		{
			var history = new VerticalStackLayout { Spacing = 0 };
			history.Children.Add(new Label { Text = "History", Style = Parts.Style("PanelTitle"), Margin = new Thickness(0, 0, 0, 6) });

			foreach (var e in person.Timeline)
				history.Children.Add(Event(e));

			_body.Children.Add(new Border { Style = Parts.Style("Card"), Content = history });
		}
	}

	/// <summary>One line of the history, a dot on the left as the style guide's ledger.</summary>
	private View Event(PersonEventResponse e)
	{
		var plain = e.Kind is PersonEventKind.Gave or PersonEventKind.Received;
		var dot = e.StillOwedBefore ? Palette.Expense : plain ? Palette.Muted : Palette.Bright;

		var text = new VerticalStackLayout
		{
			Spacing = 2,
			Children =
			{
				new Label { Text = e.Title, Style = Parts.Style("RowTitle") },
				new Label { Text = $"{e.Date:d MMM yyyy} · {e.Detail}" + (e.Notes != null ? $" · {e.Notes}" : ""), Style = Parts.Style("Muted") }
			}
		};

		if (e.Kind == PersonEventKind.Gave && e.TransactionId is { } tid)
		{
			var loan = new Button { Text = "It was a loan", Style = Parts.Style("LinkButton"), FontSize = 13, HorizontalOptions = LayoutOptions.Start, Padding = 0, MinimumHeightRequest = 44 };
			loan.Clicked += async (_, _) => await AnswerAsync(tid, e.Title);
			text.Children.Add(loan);
		}

		return new Grid
		{
			Padding = new Thickness(0, 8),
			ColumnDefinitions = { new(new GridLength(18)), new(GridLength.Star) },
			Children =
			{
				new BoxView { WidthRequest = 10, HeightRequest = 10, CornerRadius = 5, Color = dot, VerticalOptions = LayoutOptions.Start, Margin = new Thickness(0, 5, 0, 0) },
				text.Column(1)
			}
		};
	}

	// ---------- Actions ----------

	/// <summary>
	/// One tap for all of it; "Part of it" asks the amount and a note.
	/// Then the account, or none when the money is already recorded.
	/// </summary>
	private async Task RepayAsync()
	{
		if (_person is not { } person)
			return;

		var name = person.Person.Name;
		var groups = person.Debts
			.Where(d => d.Status == DebtStatus.Active && d.Outstanding > 0)
			.GroupBy(d => (d.Direction, d.Currency))
			.Select(g => (g.Key.Direction, g.Key.Currency, Total: g.Sum(d => d.Outstanding)))
			.ToList();

		if (groups.Count == 0)
			return;

		string Label((DebtDirection Direction, Currency Currency, decimal Total) g) =>
			(g.Direction == DebtDirection.OwedToMe ? $"{name} paid you back" : $"You paid {name} back") + $" ({Amounts.Format(g.Total, g.Currency)} open)";

		var group = groups[0];

		if (groups.Count > 1)
		{
			var picked = await DisplayActionSheetAsync("Record repayment", "Cancel", null, groups.Select(Label).ToArray());
			var match = groups.FindIndex(g => Label(g) == picked);

			if (match < 0)
				return;

			group = groups[match];
		}

		var all = $"All of it: {Amounts.Format(group.Total, group.Currency)}";
		const string part = "Part of it…";
		var how = await DisplayActionSheetAsync(Label(group), "Cancel", null, all, part);

		decimal amount;
		string? note = null;

		if (how == all)
		{
			amount = group.Total;
		}
		else if (how == part)
		{
			var typed = await DisplayPromptAsync("How much?", $"Up to {Amounts.Format(group.Total, group.Currency)}", "Next", "Cancel",
				keyboard: Keyboard.Numeric, maxLength: 16);

			if (typed == null)
				return;

			if (!decimal.TryParse(typed.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out amount) || amount <= 0 || amount > group.Total)
			{
				await DisplayAlertAsync("Not recorded", $"Enter an amount above zero, up to {Amounts.Format(group.Total, group.Currency)}.", "OK");
				return;
			}

			note = await DisplayPromptAsync("A note? (optional)", "For example: first half, rest at month end", "Save", "Skip", maxLength: 500);
		}
		else
		{
			return;
		}

		var accountId = await PickAccountAsync(group.Currency, group.Direction == DebtDirection.OwedToMe ? "Paid into" : "Paid from");

		if (accountId == -1)
			return;

		await SendAsync(HttpMethod.Post, $"people/{_id}/repay", new PersonRepayRequest
		{
			Direction = group.Direction,
			Currency = group.Currency,
			Amount = amount,
			AccountId = accountId,
			Date = DateOnly.FromDateTime(DateTime.Today),
			Notes = string.IsNullOrWhiteSpace(note) ? null : note.Trim()
		}, $"Repayment {Amounts.Format(amount, group.Currency)} · {name}", "Repayment recorded");
	}

	/// <summary>The account it moved through: null for none, -1 when cancelled.</summary>
	private async Task<int?> PickAccountAsync(Currency currency, string title)
	{
		const string none = "None: it's already in my records";
		var accounts = ((await _data.CachedAsync<List<AccountResponse>>("accounts")) ?? [])
			.Where(a => !a.IsArchived && a.Currency == currency)
			.ToList();

		var picked = await DisplayActionSheetAsync(title, "Cancel", null, accounts.Select(a => a.Name).Append(none).ToArray());

		if (picked == none)
			return null;

		return accounts.FirstOrDefault(a => a.Name == picked)?.Id ?? -1;
	}

	private async Task RemindAsync()
	{
		if (_person is not { } person)
			return;

		var today = DateOnly.FromDateTime(DateTime.Today);
		var choices = new List<(string Label, DateOnly? On)>
		{
			("Tomorrow", today.AddDays(1)),
			("In a week", today.AddDays(7))
		};

		if (person.Person.NextDue is { } due && due > today)
			choices.Add(($"On the due date ({due:d MMM})", due));

		if (person.Person.RemindOn != null)
			choices.Add(("Clear the reminder", null));

		var picked = await DisplayActionSheetAsync($"Remind me to ask {person.Person.Name}", "Cancel", null, choices.Select(c => c.Label).ToArray());
		var choice = choices.FirstOrDefault(c => c.Label == picked);

		if (choice.Label == null)
			return;

		await SendAsync(HttpMethod.Put, $"people/{_id}/reminder", new PersonReminderRequest { On = choice.On },
			choice.On == null ? $"Clear reminder · {person.Person.Name}" : $"Reminder {choice.On:d MMM} · {person.Person.Name}",
			choice.On == null ? "Reminder cleared" : $"You will be reminded on {choice.On:d MMM}");
	}

	private async Task AnswerAsync(int transactionId, string title)
	{
		if (!await DisplayAlertAsync("Make it a loan?", $"{title} becomes a loan to {_person?.Person.Name}: it stops counting as spending and is owed to you.", "Make it a loan", "Cancel"))
			return;

		await SendAsync(HttpMethod.Post, "people/gift-or-loan", new GiftOrLoanRequest { TransactionId = transactionId, Answer = GiftOrLoanAnswer.Loan },
			$"Loan · {title}", "It is now a loan");
	}

	private async Task SendAsync(HttpMethod method, string path, object body, string summary, string done)
	{
		try
		{
			var result = await _changes.SendAsync<PeopleChangeResponse>(method, path, body, summary, PeopleRoutes.Group);

			PlanParts.Saved(result.Queued, result.Value?.Message ?? done);

			if (result.Value?.Person is { } fresh)
				Draw(fresh);
			else
				await LoadAsync();
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync("Not saved", ex.Message, "OK");
		}
	}
}
