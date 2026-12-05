using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Where money stood when the records began, all optional and all
/// editable later: the ledger start date, account balances on a date,
/// what each goal already had and where it is held, investments, and who
/// owes whom. Only what is typed is sent; the server checks it as one
/// change and answers with the page as it now stands.
/// </summary>
public sealed class StartingPositionPage : ContentPage
{
	public const string Group = "start";
	public const string CacheKey = "start";

	private static readonly Currency[] Currencies = Enum.GetValues<Currency>();
	private static readonly DebtDirection[] Directions = Enum.GetValues<DebtDirection>();

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly ActivityIndicator _busy = new() { IsRunning = true, Margin = new Thickness(0, 40) };
	private readonly Button _save = new() { Text = "Save starting position" };

	private readonly CheckBox _hasStart = new() { VerticalOptions = LayoutOptions.Center };
	private readonly DatePicker _ledgerStart = new() { Format = "dd MMM yyyy" };
	private readonly DatePicker _asOf = new() { Format = "dd MMM yyyy" };

	private readonly List<(StartAccount Account, Entry Balance)> _balances = [];
	private readonly List<(StartGoal Goal, Entry Saved, Picker Account, List<StartAccount> Choices)> _goals = [];
	private readonly List<(StartInvestment Holding, Entry Value, Entry PutIn)> _investments = [];
	private readonly List<(Entry Name, Picker Currency, Entry Value, Entry PutIn)> _newInvestments = [];
	private readonly List<(Picker Direction, Entry Person, Entry Amount, Picker Currency, DatePicker Date)> _newPeople = [];

	private readonly VerticalStackLayout _newInvestmentRows = new() { Spacing = 10 };
	private readonly VerticalStackLayout _newPeopleRows = new() { Spacing = 10 };

	private StartingPositionResponse? _position;
	private bool _loading;

	public StartingPositionPage(ApiClient api, DataStore data, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_changes = changes;
		_session = session;

		Title = "Starting position";

		_save.Clicked += async (_, _) => await SaveAsync();
		_hasStart.CheckedChanged += (_, e) => _ledgerStart.IsEnabled = e.Value;
		_asOf.DateSelected += async (_, _) => await AsOfChangedAsync();

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 14,
				Children = { _notice, _waiting, _busy, _body }
			}
		};
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		await _changes.ShowWaitingAsync(_waiting, Group);

		// Typed figures are kept when coming back to the page.
		if (_position == null)
			await LoadAsync(null);
	}

	private async Task LoadAsync(DateOnly? asOf)
	{
		if (_loading)
			return;

		_loading = true;

		try
		{
			var path = asOf is { } d ? $"start?asOf={d:yyyy-MM-dd}" : "start";
			var loaded = asOf == null
				? await _data.LoadAsync(CacheKey, () => _api.GetAsync<StartingPositionResponse>(path))
				: await _data.LoadAsync($"{CacheKey}-{asOf:yyyy-MM-dd}", () => _api.GetAsync<StartingPositionResponse>(path));

			_busy.IsVisible = false;
			_notice.Show(loaded.Problem);

			if (loaded.Value is { } position)
				Draw(position);
		}
		finally
		{
			_loading = false;
		}
	}

	/// <summary>Balances are shown for the as-of date, so a new date loads them again.</summary>
	private async Task AsOfChangedAsync()
	{
		if (_position == null || _asOf.Date is not { } picked)
			return;

		var date = DateOnly.FromDateTime(picked);

		if (date != _position.AsOf)
			await LoadAsync(date);
	}

	private void Draw(StartingPositionResponse p)
	{
		_position = p;
		_body.Children.Clear();
		_balances.Clear();
		_goals.Clear();
		_investments.Clear();
		_newInvestments.Clear();
		_newPeople.Clear();
		_newInvestmentRows.Children.Clear();
		_newPeopleRows.Children.Clear();

		var format = _session.Me?.DateFormat;

		_body.Children.Add(new Label
		{
			Text = "Where your money stood when you began. Every part is optional, and you can change it later. Nothing here counts as income or spending.",
			Style = Parts.Style("Secondary")
		});

		// The ledger start date.
		_hasStart.IsChecked = p.LedgerStart != null;
		_ledgerStart.Date = (p.LedgerStart ?? p.AsOf).ToDateTime(TimeOnly.MinValue);
		_ledgerStart.IsEnabled = p.LedgerStart != null;

		_body.Children.Add(Card("Ledger start date",
			PlanParts.Muted(StartingPosition.LedgerStartHelp),
			new HorizontalStackLayout
			{
				Spacing = 4,
				Children = { _hasStart, new Label { Text = "Count from a start date", VerticalOptions = LayoutOptions.Center } }
			},
			Parts.Field("Start date", _ledgerStart,
				p.LedgerStart == null ? null : "Untick the box and save to take the start date away.")));

		// Account balances on a date.
		_asOf.Date = p.AsOf.ToDateTime(TimeOnly.MinValue);

		var accounts = new List<View>
		{
			PlanParts.Muted("Type what each account held on this date. Leave one empty to keep it as it is."),
			Parts.Field("Balances on", _asOf)
		};

		foreach (var a in p.Accounts.Where(a => !a.IsArchived))
		{
			var entry = new Entry { Keyboard = Keyboard.Numeric, Placeholder = Parts.AmountText(a.Balance) };
			_balances.Add((a, entry));
			accounts.Add(Parts.Field($"{a.Name} ({a.Currency})", entry,
				$"{Amounts.Format(a.Balance, a.Currency)} on {Display.Date(p.AsOf, format)}"));
		}

		if (_balances.Count == 0)
			accounts.Add(PlanParts.Muted("No accounts yet. Add one under Accounts first."));

		_body.Children.Add(Card("Account balances", accounts.ToArray()));

		// What each goal already had, and where it is held.
		if (p.Goals.Count > 0)
		{
			var goals = new List<View>
			{
				PlanParts.Muted("What you had already set aside for each goal before your records began, and the account it sits in. The goals in one account never come to more than its balance.")
			};

			foreach (var g in p.Goals)
			{
				var saved = new Entry
				{
					Keyboard = Keyboard.Numeric,
					Placeholder = "Nothing yet",
					Text = g.AlreadySaved is { } already ? Parts.AmountText(already) : null
				};

				var choices = p.Accounts.Where(a => !a.IsArchived && a.Currency == g.Currency).ToList();
				var picker = new Picker { Title = "Held in" };
				picker.Items.Add("Not in an account");

				foreach (var a in choices)
					picker.Items.Add(a.Name);

				picker.SelectedIndex = g.AccountId is { } held ? choices.FindIndex(a => a.Id == held) + 1 : 0;

				_goals.Add((g, saved, picker, choices));

				goals.Add(new Label { Text = g.Name, Style = Parts.Style("RowTitle"), Margin = new Thickness(0, 6, 0, 0) });
				goals.Add(PlanParts.Muted($"{Amounts.Format(g.Saved, g.Currency)} in it now, of {Amounts.Format(g.Target, g.Currency)}"));
				goals.Add(Parts.Field($"Already saved ({g.Currency})", saved));
				goals.Add(Parts.Field("Held in", picker));
			}

			_body.Children.Add(Card("Goals", goals.ToArray()));
		}

		// Investments.
		var investments = new List<View>
		{
			PlanParts.Muted("Each investment's value on the date above and, if you know it, the amount you put in.")
		};

		foreach (var h in p.Investments)
		{
			var value = new Entry { Keyboard = Keyboard.Numeric, Placeholder = h.Value is { } v ? Parts.AmountText(v) : "Value" };
			var putIn = new Entry { Keyboard = Keyboard.Numeric, Placeholder = "Optional", Text = h.AmountPutIn is { } put ? Parts.AmountText(put) : null };
			_investments.Add((h, value, putIn));

			investments.Add(new Label { Text = h.Name, Style = Parts.Style("RowTitle"), Margin = new Thickness(0, 6, 0, 0) });
			investments.Add(PlanParts.Muted(h.Value is { } worth
				? $"Worth {Amounts.Format(worth, h.Currency)}" + (h.ValuedOn is { } on ? $" on {Display.Date(on, format)}" : "")
				: "No value yet"));
			investments.Add(Parts.Field($"Value ({h.Currency})", value));
			investments.Add(Parts.Field("Amount put in", putIn));
		}

		investments.Add(_newInvestmentRows);
		investments.Add(Parts.SmallButton("Add an investment", () => { AddInvestment(p.Currency); return Task.CompletedTask; }));

		_body.Children.Add(Card("Investments", investments.ToArray()));

		// Who owes whom.
		var people = new List<View>
		{
			PlanParts.Muted("Money someone owes you, or that you owe, when you began. Each becomes a debt; nothing is written to your accounts.")
		};

		if (p.People.Count > 0)
		{
			var rows = new VerticalStackLayout();
			HoldingsParts.AddRows(rows, p.People.Select(x => (View)HoldingsParts.Row(
				Parts.IconTile(x.Direction == DebtDirection.IOwe ? Icons.Debts : Icons.Users, x.Direction == DebtDirection.IOwe ? Palette.Expense : Palette.Income, 34),
				x.Person,
				$"{DebtWords.Direction(x.Direction)} · since {Display.Date(x.StartDate, format)}",
				new Label { Text = Amounts.Format(x.Outstanding, x.Currency), Style = Parts.Style("Amount"), VerticalOptions = LayoutOptions.Center })));
			people.Add(rows);
		}

		people.Add(_newPeopleRows);
		people.Add(Parts.SmallButton("Add someone", () => { AddPerson(p.Currency, p.AsOf); return Task.CompletedTask; }));

		_body.Children.Add(Card("Who owes whom", people.ToArray()));

		// What the accounts hold for goals.
		if (p.Earmarks.Count > 0)
		{
			var earmarks = new List<View>();

			foreach (var e in p.Earmarks)
			{
				earmarks.Add(new Label { Text = e.Account, Style = Parts.Style("RowTitle"), Margin = new Thickness(0, 4, 0, 0) });

				var muted = PlanParts.Muted(e.Text);
				if (e.OverBy > 0)
					muted.TextColor = Palette.Warning;

				earmarks.Add(muted);
			}

			_body.Children.Add(Card("Set aside for goals", earmarks.ToArray()));
		}

		_body.Children.Add(PlanParts.Muted(p.ImportNote));
		_body.Children.Add(_save);
	}

	private void AddInvestment(Currency currency)
	{
		var name = new Entry { Placeholder = "e.g. Unit trust" };
		var picker = CurrencyPicker(currency);
		var value = new Entry { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
		var putIn = new Entry { Keyboard = Keyboard.Numeric, Placeholder = "Optional" };

		_newInvestments.Add((name, picker, value, putIn));
		_newInvestmentRows.Children.Add(new VerticalStackLayout
		{
			Children =
			{
				new Label { Text = "New investment", Style = Parts.Style("RowTitle"), Margin = new Thickness(0, 6, 0, 0) },
				Parts.Field("Name", name),
				Parts.Field("Currency", picker),
				Parts.Field("Value", value),
				Parts.Field("Amount put in", putIn)
			}
		});
	}

	private void AddPerson(Currency currency, DateOnly asOf)
	{
		var direction = new Picker { Title = "This is" };
		foreach (var d in Directions)
			direction.Items.Add(DebtWords.Direction(d));
		direction.SelectedIndex = Math.Max(0, Array.IndexOf(Directions, DebtDirection.OwedToMe));

		var person = new Entry { Placeholder = "Their name" };
		var amount = new Entry { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
		var picker = CurrencyPicker(currency);
		var date = new DatePicker { Format = "dd MMM yyyy", Date = asOf.ToDateTime(TimeOnly.MinValue) };

		_newPeople.Add((direction, person, amount, picker, date));
		_newPeopleRows.Children.Add(new VerticalStackLayout
		{
			Children =
			{
				new Label { Text = "New", Style = Parts.Style("RowTitle"), Margin = new Thickness(0, 6, 0, 0) },
				Parts.Field("This is", direction),
				Parts.Field("Person", person),
				Parts.Field("Amount", amount),
				Parts.Field("Currency", picker),
				Parts.Field("Since", date)
			}
		});
	}

	private static Picker CurrencyPicker(Currency selected)
	{
		var picker = new Picker { Title = "Currency" };
		foreach (var c in Currencies)
			picker.Items.Add(c.ToString());
		picker.SelectedIndex = Math.Max(0, Array.IndexOf(Currencies, selected));
		return picker;
	}

	private static Border Card(string title, params View[] children)
	{
		var stack = new VerticalStackLayout { Spacing = 8 };
		stack.Children.Add(new Label { Text = title, Style = Parts.Style("PanelTitle") });

		foreach (var child in children)
			stack.Children.Add(child);

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	/// <summary>An optional amount: empty is null, anything else must be a number.</summary>
	private static bool TryOptional(Entry entry, string what, List<string> problems, out decimal? amount)
	{
		amount = null;

		if (string.IsNullOrWhiteSpace(entry.Text))
			return true;

		if (!Parts.TryAmount(entry.Text, out var value) || value < 0)
		{
			problems.Add($"{what}: enter an amount, like 250.00.");
			return false;
		}

		amount = value;
		return true;
	}

	private async Task SaveAsync()
	{
		if (_position is not { } p)
			return;

		var problems = new List<string>();
		var request = new StartingPositionRequest
		{
			AsOf = _asOf.Date is { } asOf ? DateOnly.FromDateTime(asOf) : null
		};

		if (_hasStart.IsChecked)
		{
			var start = DateOnly.FromDateTime(_ledgerStart.Date ?? DateTime.Today);
			if (start != p.LedgerStart)
				request.LedgerStart = start;
		}
		else if (p.LedgerStart != null)
		{
			request.ClearLedgerStart = true;
		}

		foreach (var (account, entry) in _balances)
		{
			if (TryOptional(entry, account.Name, problems, out var balance) && balance != null)
				request.Accounts.Add(new StartBalanceRequest { AccountId = account.Id, Balance = balance });
		}

		foreach (var (goal, saved, picker, choices) in _goals)
		{
			if (!TryOptional(saved, goal.Name, problems, out var amount))
				continue;

			int? accountId = picker.SelectedIndex > 0 ? choices[picker.SelectedIndex - 1].Id : null;

			// Emptying a figure that was there takes it away.
			var already = amount ?? (goal.AlreadySaved != null ? 0 : null);

			if (already != goal.AlreadySaved || accountId != goal.AccountId)
				request.Goals.Add(new StartGoalRequest { GoalId = goal.Id, AlreadySaved = already, AccountId = accountId });
		}

		foreach (var (holding, value, putIn) in _investments)
		{
			var valueOk = TryOptional(value, holding.Name, problems, out var worth);
			var putOk = TryOptional(putIn, $"{holding.Name}, amount put in", problems, out var put);

			if (valueOk && putOk && (worth != null || put != holding.AmountPutIn))
			{
				request.Investments.Add(new StartInvestmentRequest
				{
					HoldingId = holding.Id, Currency = holding.Currency, Value = worth, AmountPutIn = put
				});
			}
		}

		foreach (var (name, currency, value, putIn) in _newInvestments)
		{
			if (string.IsNullOrWhiteSpace(name.Text) && string.IsNullOrWhiteSpace(value.Text))
				continue;

			if (string.IsNullOrWhiteSpace(name.Text))
			{
				problems.Add("A new investment needs a name.");
				continue;
			}

			if (TryOptional(value, name.Text.Trim(), problems, out var worth) & TryOptional(putIn, $"{name.Text.Trim()}, amount put in", problems, out var put))
			{
				request.Investments.Add(new StartInvestmentRequest
				{
					Name = name.Text.Trim(), Currency = Currencies[Math.Max(0, currency.SelectedIndex)], Value = worth, AmountPutIn = put
				});
			}
		}

		foreach (var (direction, person, amount, currency, date) in _newPeople)
		{
			if (string.IsNullOrWhiteSpace(person.Text) && string.IsNullOrWhiteSpace(amount.Text))
				continue;

			if (string.IsNullOrWhiteSpace(person.Text))
			{
				problems.Add("Say who owes, or whom you owe.");
				continue;
			}

			if (!Parts.TryAmount(amount.Text, out var owed) || owed <= 0)
			{
				problems.Add($"{person.Text.Trim()}: enter an amount above zero.");
				continue;
			}

			request.People.Add(new StartPersonRequest
			{
				Direction = Directions[Math.Max(0, direction.SelectedIndex)],
				Person = person.Text.Trim(),
				Amount = owed,
				Currency = Currencies[Math.Max(0, currency.SelectedIndex)],
				Date = date.Date is { } since ? DateOnly.FromDateTime(since) : null
			});
		}

		if (problems.Count > 0)
		{
			_notice.Show(string.Join(" ", problems), Icons.Warning);
			return;
		}

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			var result = await _changes.SendAsync<StartingPositionSaved>(HttpMethod.Put, "start", request,
				"Starting position", Group);

			PlanParts.Saved(result.Queued, result.Value?.Message is { Length: > 0 } message ? message : "Starting position saved");

			if (result.Value is { } saved)
				Draw(saved.Position);
			else
				await _changes.ShowWaitingAsync(_waiting, Group);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			_save.IsEnabled = true;
		}
	}
}
