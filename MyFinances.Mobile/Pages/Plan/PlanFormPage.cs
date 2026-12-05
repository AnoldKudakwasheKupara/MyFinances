using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The plan editor, as the website's: income you expect, the lines it
/// goes to, and the saving worked out as you type. A save starts from
/// this cycle or the next; past cycles never change. Without a
/// connection the save waits in the outbox.
/// </summary>
public sealed class PlanFormPage : ContentPage
{
	private static readonly IncomeFrequency[] HowOftenChoices =
		[IncomeFrequency.Monthly, IncomeFrequency.Weekly, IncomeFrequency.Fortnightly, IncomeFrequency.Quarterly, IncomeFrequency.Yearly, IncomeFrequency.Irregular];
	private static readonly PlanLineBehaviour[] BehaviourChoices = Enum.GetValues<PlanLineBehaviour>();
	private static readonly CategoryGroup[] GroupChoices = Enum.GetValues<CategoryGroup>();

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly Entry _name = new() { Placeholder = "My plan", MaxLength = Plans.MaxName };
	private readonly Picker _payDay = new() { Title = "Payday" };
	private readonly Picker _currency = PlanParts.CurrencyPicker();
	private readonly Picker _from = new() { Title = "Starts" };
	private readonly VerticalStackLayout _incomes = new() { Spacing = 12 };
	private readonly VerticalStackLayout _lines = new() { Spacing = 12 };
	private readonly Label _incomeTotal = new() { FontFamily = "MontserratBold", FontSize = 15 };
	private readonly Label _lineTotal = new() { FontFamily = "MontserratBold", FontSize = 15 };
	private readonly Label _saving = new() { FontFamily = "MontserratBold", FontSize = 18 };
	private readonly Label _savingNote = new() { FontSize = 12 };
	private readonly Button _save = new() { Text = "Save plan" };
	private readonly Label _payHelp = new() { Margin = new Thickness(0, 4, 0, 0) };
	private readonly VerticalStackLayout _comingIn = new() { Spacing = 8 };
	private readonly Border _learner = new() { IsVisible = false };
	private readonly Button _learnerButton = new() { Text = "Add the learner lines", Style = Parts.Style("LightButton") };

	private readonly List<IncomeRow> _incomeRows = [];
	private readonly List<LineRow> _lineRows = [];
	private List<(string Text, int? CategoryId, CategoryGroup? Group)> _targets = [];
	private List<MemberResponse> _members = [];
	private PlansResponse? _overview;
	private bool _started;
	private int _key;

	public PlanFormPage(ApiClient api, DataStore data, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_changes = changes;
		_session = session;

		Title = "Edit plan";

		for (var d = 1; d <= 28; d++)
			_payDay.Items.Add(d == 1 ? "1st (calendar month)" : Ordinal(d));

		_payDay.SelectedIndex = 0;
		_payHelp.Style = Parts.Style("Muted");
		_currency.SelectedIndexChanged += (_, _) => Recalculate();
		_learnerButton.Clicked += async (_, _) => await AddLearnerAsync();

		_learner.Style = Parts.Style("Card");
		_learner.Content = new VerticalStackLayout
		{
			Spacing = 8,
			Children =
			{
				new Label { Text = "Living on an allowance?", Style = Parts.Style("PanelTitle") },
				PlanParts.Muted("Start from lines a learner usually needs: data and airtime, transport, lunch and snacks, supplies and fun. What is left is your saving jar. They are added below, and nothing changes until you save."),
				_learnerButton
			}
		};
		_save.Clicked += async (_, _) => await SaveAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		_savingNote.Style = Parts.Style("Muted");

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 14,
				Children =
				{
					_notice,
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("Name", _name),
								Parts.Field("Payday", _payDay),
								_payHelp,
								Parts.Field("Plan currency", _currency, "Income and spending in other currencies are converted.")
							}
						}
					},
					Section("Income you expect", "Count on regular pay. Leave side income uncounted: it shows as extra when it comes.",
						_incomes, "Add income", () => { AddIncome(null); Recalculate(); }),
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Spacing = 8,
							Children =
							{
								new Label { Text = "Your money coming in", Style = Parts.Style("PanelTitle") },
								PlanParts.Muted("Counted money sets the plan. Extra money shows when it arrives and is never planned on."),
								_comingIn
							}
						}
					},
					_learner,
					Section("Where it goes", "One line per category or group, as an amount or a share of income.",
						_lines, "Add a line", () => { AddLine(null); Recalculate(); }),
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Spacing = 6,
							Children =
							{
								new Label { Text = "YOUR PLAN SO FAR", Style = Parts.Style("Eyebrow"), FontSize = 10 },
								Sum("Income counted on", _incomeTotal),
								Sum("Lines", _lineTotal),
								new BoxView { Style = Parts.Style("Rule") },
								Sum("Planned saving", _saving),
								_savingNote
							}
						}
					},
					new Border
					{
						Style = Parts.Style("Card"),
						Content = Parts.Field("Starts", _from, "Past cycles never change.")
					},
					new Grid
					{
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
						ColumnSpacing = 10,
						Children = { cancel, _save.Column(1) }
					}
				}
			}
		};
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (_started)
			return;

		_started = true;
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var overview = await _data.LoadAsync(MonthPlanParts.OverviewKey, () => _api.GetAsync<PlansResponse>("plans"));
		var categories = (await _data.LoadAsync("categories", () => _api.GetAsync<List<CategoryResponse>>("categories"))).Value ?? [];
		_members = ((await _data.LoadAsync(HouseholdParts.CacheKey, () => _api.GetAsync<List<MemberResponse>>("members"))).Value ?? [])
			.Where(m => m.IsActive).ToList();

		_overview = overview.Value;
		_notice.Show(overview.Problem);

		var plan = _overview?.Current;
		var used = plan?.Lines.Select(l => l.CategoryId).ToHashSet() ?? [];

		_targets = categories
			.Where(c => c.Kind == CategoryKind.Expense && (c.IsActive || used.Contains(c.Id)))
			.OrderBy(c => c.Name)
			.Select(c => (c.Name, (int?)c.Id, (CategoryGroup?)null))
			.Concat(GroupChoices.Select(g => ($"Group: {CategoryGroups.Text(g)}", (int?)null, (CategoryGroup?)g)))
			.ToList();

		if (categories.Count == 0)
			_notice.Show("The categories show once there's a connection.", Icons.Warning);

		// When the plan starts: this cycle or the next, with their dates.
		if (_overview != null)
		{
			_from.Items.Add($"This cycle, from {_overview.CycleStart:d MMM}");
			_from.Items.Add($"Next cycle, from {_overview.NextCycleStart:d MMM}");
			_from.SelectedIndex = plan != null && plan.EffectiveFrom < _overview.CycleStart ? 1 : 0;
		}
		else
		{
			_from.Items.Add("This cycle");
			_from.Items.Add("Next cycle");
			_from.SelectedIndex = 0;
		}

		if (plan != null)
		{
			_name.Text = plan.Name;
			_payDay.SelectedIndex = Math.Clamp(plan.PayDay, 1, 28) - 1;
			_currency.SelectedIndex = Array.IndexOf(PlanParts.Currencies, plan.Currency);

			foreach (var i in plan.Incomes)
				AddIncome(i);

			foreach (var l in plan.Lines.Where(l => l.ParentKey == null))
				AddLine(l);

			// Sub-lines sit under their line.
			foreach (var l in plan.Lines.Where(l => l.ParentKey != null))
				_lineRows.FirstOrDefault(r => r.Key == l.ParentKey)?.AddSub(l);
		}
		else
		{
			_currency.SelectedIndex = Math.Max(0, Array.IndexOf(PlanParts.Currencies, _session.Me?.ReportingCurrency ?? Currency.USD));
			AddIncome(null);
			AddLine(null);
		}

		Recalculate();
	}

	// ---------- Rows ----------

	private void AddIncome(PlanIncomeResponse? from)
	{
		if (_incomeRows.Count >= Plans.MaxIncomes)
			return;

		var row = new IncomeRow(from?.Key ?? $"n{++_key}", PlanCurrency);
		row.Fill(from);
		row.Changed += Recalculate;
		row.KindPicked += KindPicked;
		row.Renamed += RefreshSources;
		row.Removed += () =>
		{
			_incomeRows.Remove(row);
			_incomes.Children.Remove(row.View);
			RefreshSources();
			Recalculate();
		};

		_incomeRows.Add(row);
		_incomes.Children.Add(row.View);
		RefreshSources();
	}

	private void AddLine(PlanLineResponse? from)
	{
		if (_lineRows.Count >= Plans.MaxLines)
			return;

		var row = new LineRow(_targets, _members, from?.Key ?? $"n{++_key}");
		row.SetSources(_incomeRows);
		row.Fill(from);
		row.Changed += Recalculate;
		row.Removed += () =>
		{
			_lineRows.Remove(row);
			_lines.Children.Remove(row.View);
			Recalculate();
		};

		_lineRows.Add(row);
		_lines.Children.Add(row.View);
	}

	private void RefreshSources()
	{
		foreach (var line in _lineRows)
			line.SetSources(_incomeRows);
	}

	// ---------- The saving, worked out as you type ----------

	private Currency PlanCurrency => PlanParts.PickedCurrency(_currency);

	/// <summary>
	/// A preview only: the server works the plan out when it is saved.
	/// Income in another currency is left out of the preview.
	/// </summary>
	private void Recalculate()
	{
		var currency = PlanCurrency;
		var perIncome = new Dictionary<string, decimal>();
		var income = 0m;
		var otherCurrency = false;

		foreach (var i in _incomeRows)
		{
			i.RenameIfNeeded();

			if (i.Currency != currency)
			{
				otherCurrency |= i.IsCounted && i.Amount > 0;
				continue;
			}

			var monthly = i.Monthly;
			perIncome[i.Key] = monthly;

			if (i.IsCounted)
				income += monthly;
		}

		ShowComingIn();

		var lines = 0m;

		foreach (var l in _lineRows)
		{
			var amount = l.Mode == PlanLineMode.Fixed
				? l.Value
				: Math.Round((l.SourceKey != null ? perIncome.GetValueOrDefault(l.SourceKey) : income) * l.Value / 100, 2);

			l.ShowAmount(amount, currency);
			lines += amount;
		}

		_incomeTotal.Text = PlanParts.Format(income, currency);
		_lineTotal.Text = PlanParts.Format(lines, currency);

		if (income <= 0)
		{
			_saving.Text = "Not known yet";
			_saving.TextColor = Palette.Head;
			_savingNote.Text = "Add income you can count on to see what you can save.";
		}
		else
		{
			var saving = income - lines;
			_saving.Text = PlanParts.Format(saving, currency);
			_saving.TextColor = saving < 0 ? Palette.Expense : Palette.Income;
			_savingNote.Text = saving < 0
				? $"The lines come to {PlanParts.Format(-saving, currency)} more than the income each month."
				: "Income counted on less the lines. Worked out, never typed.";
		}

		if (otherCurrency)
			_savingNote.Text += " Income in another currency is converted when you save.";
	}

	// ---------- Money coming in ----------

	/// <summary>Each source marked Counted or Extra, with its monthly figure; the learner lines and the payday help follow the kinds.</summary>
	private void ShowComingIn()
	{
		_comingIn.Children.Clear();

		foreach (var i in _incomeRows.Where(i => !i.IsBlank))
		{
			var counted = i.IsCounted;
			string figure;

			if (i.HowOften == IncomeFrequency.Irregular)
				figure = "Whenever it comes";
			else if (counted)
				figure = $"{PlanParts.Format(i.Monthly, i.Currency)} a month" + (i.Lowest is > 0 ? ", your lowest usual month" : "");
			else
				figure = $"About {PlanParts.Format(i.Monthly, i.Currency)} a month (an estimate)";

			_comingIn.Children.Add(new Grid
			{
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 10,
				Children =
				{
					new VerticalStackLayout
					{
						Spacing = 2,
						Children =
						{
							new Label { Text = i.Name, Style = Parts.Style("RowTitle") },
							PlanParts.Muted($"{IncomeKinds.Text(i.Kind)} · {figure}")
						}
					},
					new Label
					{
						Text = counted ? "Counted" : "Extra",
						FontFamily = "MontserratBold",
						FontSize = 12,
						TextColor = counted ? Palette.Income : Palette.Muted,
						VerticalOptions = LayoutOptions.Center
					}.Column(1)
				}
			});
		}

		if (_comingIn.Children.Count == 0)
			_comingIn.Children.Add(PlanParts.Muted("Nothing yet. Add where your money comes from above."));

		_learner.IsVisible = _incomeRows.Any(i => i.Kind == IncomeKind.Allowance);
		_payHelp.Text = _incomeRows.Any(i => i.Kind == IncomeKind.Job)
			? "Your cycle starts on payday and runs to the day before the next."
			: "Without a job, the cycle usually starts on the 1st. Pick another day if your money comes then.";
	}

	/// <summary>A kind picked by hand: the cycle starts on payday for a job, on the 1st for everyone else.</summary>
	private void KindPicked()
	{
		var payday = IncomeKinds.DefaultPayDay(_incomeRows.Where(i => !i.IsBlank || _incomeRows.Count == 1).Select(i => i.Kind), _payDay.SelectedIndex + 1);
		_payDay.SelectedIndex = Math.Clamp(payday, 1, 28) - 1;
		Recalculate();
	}

	/// <summary>
	/// The learner template: the server finds or adds the categories and
	/// hands back the lines, which join the editor unsaved. Lines for a
	/// category already in the plan are left as they are.
	/// </summary>
	private async Task AddLearnerAsync()
	{
		_learnerButton.IsEnabled = false;

		try
		{
			var template = await _api.SendAsync<PlanTemplateResponse>(HttpMethod.Post, "plans/templates/learner");
			var added = 0;

			foreach (var t in template.Lines)
			{
				if (_lineRows.Any(r => r.CategoryId == t.CategoryId))
					continue;

				var target = _targets.FindIndex(x => x.CategoryId == t.CategoryId);
				if (target < 0)
					_targets.Add((t.Name, t.CategoryId, null));

				var category = target >= 0 ? _targets[target].Text : t.Name;

				// Drop an empty line the editor started with.
				var blank = _lineRows.FirstOrDefault(r => r.IsBlank);
				if (blank != null)
				{
					_lineRows.Remove(blank);
					_lines.Children.Remove(blank.View);
				}

				AddLine(new PlanLineResponse(0, t.Name, t.Icon, t.CategoryId, null, null, PlanLineMode.Fixed, t.Value, null, t.Behaviour,
					false, null, null, 0, t.Value, Label: string.Equals(category, t.Name, StringComparison.OrdinalIgnoreCase) ? null : t.Name));
				added++;
			}

			Recalculate();

			var jar = template.SavingJar != null ? $" What is left goes to {template.SavingJar}." : "";
			Feedback.Done(added == 0
				? "Those lines are already in your plan."
				: $"{added} {(added == 1 ? "line" : "lines")} added. Set an amount on each, then save.{jar}");
		}
		catch (OfflineException)
		{
			_notice.Show("The learner lines need a connection. Try again when you're online.", Icons.Wifi);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			_learnerButton.IsEnabled = true;
		}
	}

	// ---------- Save ----------

	private async Task SaveAsync()
	{
		var request = new PlanRequest
		{
			Name = string.IsNullOrWhiteSpace(_name.Text) ? null : _name.Text.Trim(),
			PayDay = Math.Max(0, _payDay.SelectedIndex) + 1,
			Currency = PlanCurrency,
			From = _from.SelectedIndex == 1 ? PlanStart.NextCycle : PlanStart.ThisCycle,
			Notes = _overview?.Current?.Notes,
			Incomes = _incomeRows.Where(i => !i.IsBlank).Select(i => i.ToRequest()).ToList(),
			Lines = _lineRows.Where(l => !l.IsBlank).SelectMany(l => l.ToRequests()).ToList()
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			var result = await _changes.SendAsync<PlanResponse>(HttpMethod.Post, "plans", request, "Your plan", MonthPlanParts.Group);

			PlanParts.Saved(result.Queued, request.From == PlanStart.NextCycle ? "Saved from the next cycle" : "Saved");

			await Shell.Current.GoToAsync("..");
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

	// ---------- Layout ----------

	private static Border Section(string title, string text, View rows, string add, Action onAdd)
	{
		var button = Parts.SmallButton($"+ {add}", () => { onAdd(); return Task.CompletedTask; });
		button.HorizontalOptions = LayoutOptions.Start;

		return new Border
		{
			Style = Parts.Style("Card"),
			Content = new VerticalStackLayout
			{
				Spacing = 10,
				Children =
				{
					new Label { Text = title, Style = Parts.Style("PanelTitle") },
					new Label { Text = text, Style = Parts.Style("Secondary") },
					rows,
					button
				}
			}
		};
	}

	private static Grid Sum(string label, Label value) => new()
	{
		ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
		Children =
		{
			new Label { Text = label, Style = Parts.Style("Secondary"), VerticalOptions = LayoutOptions.Center },
			value.Column(1)
		}
	};

	private static string Ordinal(int d) => d + (d is 11 or 12 or 13 ? "th" : (d % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

	private static Button RemoveButton(string what, Action remove)
	{
		var button = new Button { Text = Icons.Trash, FontFamily = "FA", Style = Parts.Style("LightButton"), WidthRequest = 48, Padding = 0, VerticalOptions = LayoutOptions.End };
		button.Clicked += (_, _) => remove();
		SemanticProperties.SetDescription(button, $"Remove {what}");
		return button;
	}

	private static bool TryAmount(Entry entry, out decimal amount) => Parts.TryAmount(entry.Text, out amount);

	// ---------- One income ----------

	private sealed class IncomeRow
	{
		private readonly Entry _source = new() { Placeholder = "e.g. your employer", MaxLength = 80 };
		private readonly Entry _amount = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
		private readonly Picker _currency = PlanParts.CurrencyPicker();
		private readonly Picker _frequency = new() { Title = "How often" };
		private readonly Switch _guaranteed = new() { IsToggled = true };
		private readonly Picker _kind = new() { Title = "Where it comes from" };
		private readonly Label _kindHelp = new() { Margin = new Thickness(0, 4, 0, 0) };
		private readonly Entry _lowest = new() { Keyboard = Keyboard.Numeric, Placeholder = "Optional" };
		private readonly VerticalStackLayout _lowestField;
		private readonly Label _sureHelp = new() { Margin = new Thickness(0, 2, 0, 0) };
		private int? _counterpartyId;
		private string? _sourceName;
		private bool _filling;

		public IncomeRow(string key, Currency currency)
		{
			Key = key;

			foreach (var f in HowOftenChoices)
				_frequency.Items.Add(IncomeKinds.Text(f));

			foreach (var k in IncomeKinds.All)
				_kind.Items.Add(k.Name);

			_kindHelp.Style = Parts.Style("Muted");
			_sureHelp.Style = Parts.Style("Muted");
			_lowestField = Parts.Field("Lowest usual month", _lowest,
				"A lean month for the business. The plan counts this; anything above it arrives as extra.");

			_frequency.SelectedIndex = 0;
			_kind.SelectedIndex = 0;
			_currency.SelectedIndex = Array.IndexOf(PlanParts.Currencies, currency);

			_source.Unfocused += (_, _) => Renamed?.Invoke();
			_amount.TextChanged += (_, _) => Changed?.Invoke();
			_currency.SelectedIndexChanged += (_, _) => Changed?.Invoke();
			_frequency.SelectedIndexChanged += (_, _) => { ShowKind(); Changed?.Invoke(); };
			_guaranteed.Toggled += (_, _) => { ShowKind(); Changed?.Invoke(); };
			_lowest.TextChanged += (_, _) => Changed?.Invoke();
			_kind.SelectedIndexChanged += (_, _) =>
			{
				// "How sure" follows the kind when it is picked: a job is counted on, side work comes and goes.
				if (!_filling)
					_guaranteed.IsToggled = IncomeKinds.CountOnByDefault(Kind);

				ShowKind();
				Changed?.Invoke();

				if (!_filling)
					KindPicked?.Invoke();
			};

			ShowKind();

			View = new Border
			{
				Style = Parts.Style("Card"),
				Padding = new Thickness(12),
				Content = new VerticalStackLayout
				{
					Children =
					{
						new Grid
						{
							ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
							ColumnSpacing = 8,
							Children = { Parts.Field("From", _source), RemoveButton("this income", () => Removed?.Invoke()).Column(1) }
						},
						Parts.Field("Where it comes from", _kind),
						_kindHelp,
						PlanParts.Pair(Parts.Field("Amount", _amount), Parts.Field("Currency", _currency)),
						Parts.Field("How often", _frequency),
						_lowestField,
						new Grid
						{
							Margin = new Thickness(0, 10, 0, 0),
							ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
							Children =
							{
								new Label { Text = "I can count on it", Style = Parts.Style("FieldLabel"), VerticalOptions = LayoutOptions.Center },
								_guaranteed.Column(1)
							}
						},
						_sureHelp
					}
				}
			};
		}

		public event Action? Changed;

		public event Action? Renamed;

		public event Action? KindPicked;

		public event Action? Removed;

		public string Key { get; }

		public View View { get; }

		public string Name => string.IsNullOrWhiteSpace(_source.Text) ? "Income" : _source.Text.Trim();

		public decimal Amount => TryAmount(_amount, out var a) ? a : 0;

		public Currency Currency => PlanParts.PickedCurrency(_currency);

		public IncomeFrequency HowOften => HowOftenChoices[Math.Max(0, _frequency.SelectedIndex)];

		public Frequency Frequency => IncomeKinds.Legacy(HowOften);

		public IncomeKind Kind => IncomeKinds.All[Math.Max(0, _kind.SelectedIndex)].Kind;

		public bool IsGuaranteed => _guaranteed.IsToggled && HowOften != IncomeFrequency.Irregular;

		/// <summary>The lowest usual amount, asked of a business only.</summary>
		public decimal? Lowest => IncomeKinds.Info(Kind).AsksLowest && TryAmount(_lowest, out var l) && l > 0 ? l : null;

		public bool IsCounted => IncomeKinds.IsCounted(IsGuaranteed, HowOften);

		/// <summary>The monthly figure the plan works with, in this income's currency.</summary>
		public decimal Monthly => IncomeKinds.Monthly(Amount, HowOften, IsGuaranteed, Lowest);

		/// <summary>The kind's help, the lowest month for a business, and money that comes whenever never counted on.</summary>
		private void ShowKind()
		{
			var info = IncomeKinds.Info(Kind);
			var whenever = HowOften == IncomeFrequency.Irregular;

			_kindHelp.Text = info.Help;
			_lowestField.IsVisible = info.AsksLowest;
			_amount.Placeholder = whenever ? "Optional" : "0.00";
			_guaranteed.IsEnabled = !whenever;

			if (whenever && _guaranteed.IsToggled)
				_guaranteed.IsToggled = false;

			_sureHelp.Text = whenever
				? "Money that comes whenever is never counted on. It shows as extra when it arrives."
				: _guaranteed.IsToggled
					? "Counted: the plan is built on it."
					: "It comes and goes: it shows as extra when it arrives.";
		}

		public bool IsBlank => string.IsNullOrWhiteSpace(_source.Text) && Amount == 0;

		public void Fill(PlanIncomeResponse? i)
		{
			if (i == null)
				return;

			_counterpartyId = i.CounterpartyId;
			_sourceName = i.Source;
			_source.Text = i.Source;
			_amount.Text = Parts.AmountText(i.ExpectedAmount);
			_currency.SelectedIndex = Array.IndexOf(PlanParts.Currencies, i.Currency);
			_filling = true;
			_kind.SelectedIndex = Math.Max(0, IncomeKinds.All.ToList().FindIndex(k => k.Kind == i.Kind));
			_frequency.SelectedIndex = Math.Max(0, Array.IndexOf(HowOftenChoices, i.HowOften));
			_guaranteed.IsToggled = i.IsGuaranteed;
			_lowest.Text = i.LowestUsualAmount is { } lowest ? Parts.AmountText(lowest) : null;
			_filling = false;
			ShowKind();
		}

		/// <summary>A payer typed afresh is found or added by name, not kept as the old one.</summary>
		public void RenameIfNeeded()
		{
			if (_counterpartyId != null && !string.Equals(_source.Text?.Trim(), _sourceName, StringComparison.OrdinalIgnoreCase))
				_counterpartyId = null;
		}

		public PlanIncomeRequest ToRequest()
		{
			RenameIfNeeded();

			return new PlanIncomeRequest
			{
				Key = Key,
				CounterpartyId = _counterpartyId,
				Source = _counterpartyId == null ? _source.Text?.Trim() : null,
				ExpectedAmount = Amount,
				Currency = Currency,
				Frequency = Frequency,
				IsGuaranteed = IsGuaranteed,
				Kind = Kind,
				HowOften = HowOften,
				LowestUsualAmount = Lowest
			};
		}
	}

	// ---------- One line ----------

	private sealed class LineRow
	{
		private readonly List<(string Text, int? CategoryId, CategoryGroup? Group)> _targets;
		private readonly List<MemberResponse> _members;
		private readonly Picker _target = new() { Title = "Category or group" };
		private readonly Picker _member = new() { Title = "Whose spending" };
		private readonly Picker _mode = new() { Title = "Set as", Items = { "An amount", "A share of income (%)" } };
		private readonly Entry _value = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
		private readonly Picker _source = new() { Title = "Of which income" };
		private readonly VerticalStackLayout _sourceField;
		private readonly Picker _behaviour = new() { Title = "How it's spent" };
		private readonly Entry _ceiling = new() { Keyboard = Keyboard.Numeric, Placeholder = "Optional" };
		private readonly Switch _rollover = new();
		private readonly Label _amount = new() { Style = Parts.Style("Muted") };
		private readonly List<string?> _sourceKeys = [null];
		private string? _wantedSource;
		private readonly Entry _name = new() { Placeholder = "Optional, e.g. Giving", MaxLength = Plans.MaxName };
		private readonly VerticalStackLayout _subs = new() { Spacing = 8 };
		private readonly List<SubRow> _subRows = [];
		private string? _notes;

		public LineRow(List<(string Text, int? CategoryId, CategoryGroup? Group)> targets, List<MemberResponse> members, string key)
		{
			_targets = targets;
			_members = members;
			Key = key;

			var addSub = Parts.SmallButton("Add a sub-line", () => { AddSub(null); return Task.CompletedTask; });
			addSub.HorizontalOptions = LayoutOptions.Start;

			foreach (var t in targets)
				_target.Items.Add(t.Text);

			_member.Items.Add("Everyone");

			foreach (var m in members)
				_member.Items.Add(m.Name);

			_member.SelectedIndex = 0;
			_mode.SelectedIndex = 0;

			foreach (var b in BehaviourChoices)
				_behaviour.Items.Add(Plans.Text(b));

			_behaviour.SelectedIndex = Array.IndexOf(BehaviourChoices, PlanLineBehaviour.Variable);

			_sourceField = Parts.Field("Of which income", _source);
			_sourceField.IsVisible = false;

			_target.SelectedIndexChanged += (_, _) => Changed?.Invoke();
			_mode.SelectedIndexChanged += (_, _) =>
			{
				_sourceField.IsVisible = Mode == PlanLineMode.PercentOfIncome;
				_value.Placeholder = Mode == PlanLineMode.PercentOfIncome ? "e.g. 10" : "0.00";
				Changed?.Invoke();
			};
			_value.TextChanged += (_, _) => Changed?.Invoke();
			_source.SelectedIndexChanged += (_, _) => Changed?.Invoke();

			View = new Border
			{
				Style = Parts.Style("Card"),
				Padding = new Thickness(12),
				Content = new VerticalStackLayout
				{
					Children =
					{
						new Grid
						{
							ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
							ColumnSpacing = 8,
							Children = { Parts.Field("What", _target), RemoveButton("this line", () => Removed?.Invoke()).Column(1) }
						},
						Parts.Field("Name", _name, "A line of sub-lines only, such as Giving, needs just a name."),
						Parts.Field("Whose spending", _member),
						PlanParts.Pair(Parts.Field("Set as", _mode), Parts.Field("Value", _value)),
						_sourceField,
						PlanParts.Pair(Parts.Field("How it's spent", _behaviour), Parts.Field("Ceiling", _ceiling)),
						new Grid
						{
							Margin = new Thickness(0, 10, 0, 0),
							ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
							Children =
							{
								new Label { Text = "Carry what's left to the next cycle", Style = Parts.Style("FieldLabel"), VerticalOptions = LayoutOptions.Center },
								_rollover.Column(1)
							}
						},
						_amount,
						_subs,
						addSub
					}
				}
			};
		}

		public string Key { get; }

		/// <summary>
		/// A share of this line for one category or one person, such as
		/// church or a relative: one level deep, a fixed amount, and the
		/// line shows their sum. Saving counts the line only.
		/// </summary>
		public void AddSub(PlanLineResponse? from)
		{
			if (_subRows.Count >= Plans.MaxSubLines)
				return;

			var sub = new SubRow(_targets.Where(t => t.CategoryId != null).ToList());
			sub.Fill(from);
			sub.Removed += () =>
			{
				_subRows.Remove(sub);
				_subs.Children.Remove(sub.View);
			};

			_subRows.Add(sub);
			_subs.Children.Add(sub.View);
		}

		public IEnumerable<PlanLineRequest> ToRequests() =>
			new[] { ToRequest() }.Concat(_subRows.Where(s => !s.IsBlank).Select(s => s.ToRequest(Key)));

		public event Action? Changed;

		public event Action? Removed;

		public View View { get; }

		public PlanLineMode Mode => _mode.SelectedIndex == 1 ? PlanLineMode.PercentOfIncome : PlanLineMode.Fixed;

		public decimal Value => TryAmount(_value, out var v) ? v : 0;

		public int? CategoryId => _target.SelectedIndex >= 0 && _target.SelectedIndex < _targets.Count ? _targets[_target.SelectedIndex].CategoryId : null;

		public string? SourceKey => _source.SelectedIndex > 0 && _source.SelectedIndex < _sourceKeys.Count ? _sourceKeys[_source.SelectedIndex] : null;

		public bool IsBlank => _target.SelectedIndex < 0 && Value == 0 && string.IsNullOrWhiteSpace(_name.Text) && _subRows.All(s => s.IsBlank);

		public void Fill(PlanLineResponse? l)
		{
			if (l == null)
				return;

			_target.SelectedIndex = _targets.FindIndex(t => l.CategoryId != null ? t.CategoryId == l.CategoryId : t.Group == l.Group && t.CategoryId == null);
			_member.SelectedIndex = l.MemberId is { } id ? Math.Max(0, _members.FindIndex(m => m.Id == id) + 1) : 0;
			_mode.SelectedIndex = l.Mode == PlanLineMode.PercentOfIncome ? 1 : 0;
			_value.Text = Parts.AmountText(l.Value);
			_behaviour.SelectedIndex = Array.IndexOf(BehaviourChoices, l.Behaviour);
			_ceiling.Text = l.Ceiling is { } c ? Parts.AmountText(c) : null;
			_rollover.IsToggled = l.Rollover;
			_wantedSource = l.SourceKey;
			_name.Text = l.Label;
			_notes = l.Notes;
			SelectSource();
		}

		public void SetSources(List<IncomeRow> incomes)
		{
			var keep = SourceKey ?? _wantedSource;

			_source.Items.Clear();
			_sourceKeys.Clear();
			_source.Items.Add("All income counted on");
			_sourceKeys.Add(null);

			foreach (var i in incomes)
			{
				_source.Items.Add(i.Name);
				_sourceKeys.Add(i.Key);
			}

			_wantedSource = keep;
			SelectSource();
		}

		private void SelectSource() => _source.SelectedIndex = Math.Max(0, _sourceKeys.IndexOf(_wantedSource));

		public void ShowAmount(decimal amount, Currency currency) =>
			_amount.Text = Mode == PlanLineMode.PercentOfIncome ? $"About {PlanParts.Format(amount, currency)} a cycle" : string.Empty;

		public PlanLineRequest ToRequest()
		{
			var target = _target.SelectedIndex >= 0 ? _targets[_target.SelectedIndex] : default;

			return new PlanLineRequest
			{
				Key = Key,
				Name = string.IsNullOrWhiteSpace(_name.Text) ? null : _name.Text.Trim(),
				CategoryId = target.CategoryId,
				Group = target.Group,
				MemberId = _member.SelectedIndex > 0 ? _members[_member.SelectedIndex - 1].Id : null,
				Mode = Mode,
				Value = Value,
				SourceKey = Mode == PlanLineMode.PercentOfIncome ? SourceKey : null,
				Behaviour = BehaviourChoices[Math.Max(0, _behaviour.SelectedIndex)],
				Rollover = _rollover.IsToggled,
				Ceiling = TryAmount(_ceiling, out var c) && c > 0 ? c : null,
				Notes = _notes
			};
		}
	}
	// ---------- One sub-line ----------

	private sealed class SubRow
	{
		private const string Person = "A person (by name)";

		private readonly List<(string Text, int? CategoryId, CategoryGroup? Group)> _categories;
		private readonly Entry _name = new() { Placeholder = "e.g. Church", MaxLength = Plans.MaxName };
		private readonly Picker _target = new() { Title = "Category or person" };
		private readonly Entry _payee = new() { Placeholder = "Their name", MaxLength = Counterparties.MaxName };
		private readonly VerticalStackLayout _payeeField;
		private readonly Entry _value = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
		private int? _counterpartyId;
		private string? _counterpartyName;

		public SubRow(List<(string Text, int? CategoryId, CategoryGroup? Group)> categories)
		{
			_categories = categories;
			_target.Items.Add(Person);

			foreach (var c in categories)
				_target.Items.Add(c.Text);

			_payeeField = Parts.Field("Who", _payee);
			_payeeField.IsVisible = false;
			_target.SelectedIndexChanged += (_, _) => _payeeField.IsVisible = _target.SelectedIndex == 0;

			View = new Border
			{
				Style = Parts.Style("Card"),
				Padding = new Thickness(10),
				Margin = new Thickness(12, 0, 0, 0),
				Content = new VerticalStackLayout
				{
					Children =
					{
						new Grid
						{
							ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
							ColumnSpacing = 8,
							Children = { Parts.Field("Sub-line", _name), RemoveButton("this sub-line", () => Removed?.Invoke()).Column(1) }
						},
						Parts.Field("For", _target),
						_payeeField,
						Parts.Field("Its share", _value, "Part of the line's amount. 0 if it has no share of its own.")
					}
				}
			};
		}

		public event Action? Removed;

		public View View { get; }

		public bool IsBlank => _target.SelectedIndex < 0 || (_target.SelectedIndex == 0 && string.IsNullOrWhiteSpace(_payee.Text));

		public void Fill(PlanLineResponse? l)
		{
			if (l == null)
				return;

			_name.Text = l.Label;
			_value.Text = Parts.AmountText(l.Value);

			if (l.CounterpartyId != null)
			{
				_counterpartyId = l.CounterpartyId;
				_counterpartyName = l.Counterparty;
				_payee.Text = l.Counterparty;
				_target.SelectedIndex = 0;
			}
			else
			{
				var i = _categories.FindIndex(c => c.CategoryId == l.CategoryId);
				_target.SelectedIndex = i >= 0 ? i + 1 : -1;
			}
		}

		public PlanLineRequest ToRequest(string parentKey)
		{
			var person = _target.SelectedIndex == 0;
			var payee = Counterparties.Clean(_payee.Text);
			var same = person && _counterpartyId != null && string.Equals(payee, _counterpartyName, StringComparison.OrdinalIgnoreCase);

			return new PlanLineRequest
			{
				ParentKey = parentKey,
				Name = string.IsNullOrWhiteSpace(_name.Text) ? null : _name.Text.Trim(),
				CategoryId = person ? null : _categories[_target.SelectedIndex - 1].CategoryId,
				CounterpartyId = same ? _counterpartyId : null,
				Counterparty = person && !same ? payee : null,
				Mode = PlanLineMode.Fixed,
				Value = TryAmount(_value, out var v) ? v : 0
			};
		}
	}
}
