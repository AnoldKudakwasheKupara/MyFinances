using Microsoft.Maui.Controls.Shapes;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The welcome for someone who has just signed in and has nothing
/// recorded yet: their main currency, a first account and, if they
/// like, a first budget, one short step at a time, then "You're all
/// set". Everything goes straight to the website, so it needs a
/// connection; "Skip for now" is always there. Opened modally after
/// sign-in when <see cref="Onboarding.ShouldShowAsync"/> says so.
/// </summary>
public sealed class OnboardingPage : ContentPage
{
	private const int Steps = 3;
	private const int DoneStep = 3;

	private const string OfflineText =
		"You're offline. This guide needs a connection: connect and carry on, or skip it for now and set things up later.";

	// Font Awesome solid.
	private const string CoinsGlyph = "";
	private const string CheckGlyph = "";
	private const string CircleCheckGlyph = "";

	private static readonly Currency[] Currencies = Enum.GetValues<Currency>();
	private static readonly AccountType[] Types = Enum.GetValues<AccountType>();

	private static readonly Color Green = Color.FromArgb("#10675D");
	private static readonly Color Beige = Color.FromArgb("#C2B480");
	private static readonly Color SoftWhite = Color.FromArgb("#D9FFFFFF");
	private static readonly Color FaintWhite = Color.FromArgb("#4DFFFFFF");

	private readonly ApiClient _api;
	private readonly Session _session;
	private readonly Onboarding _onboarding;

	// The green band: where they are and what this step is for.
	private readonly Label _stepGlyph = new() { FontFamily = "FA", FontSize = 24, TextColor = Beige, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
	private readonly Label _eyebrow = new() { FontFamily = "MontserratSemiBold", FontSize = 12, CharacterSpacing = 1.5, TextColor = Beige };
	private readonly Label _title = new() { FontFamily = "MontserratBold", FontSize = 26, TextColor = Colors.White };
	private readonly Label _lede = new() { FontSize = 15, TextColor = SoftWhite };
	private readonly HorizontalStackLayout _dots = new() { Spacing = 6 };
	private readonly Button _skip;

	// The card and its buttons.
	private readonly Notice _notice = new();
	private readonly ContentView _stepView = new();
	private readonly Button _next = new() { Style = Parts.Style("PrimaryButton") };
	private readonly Button _secondary = new() { Style = Parts.Style("LightButton") };
	private readonly View[] _views;

	// 1: the main currency.
	private readonly Dictionary<Currency, Border> _currencyRows = [];
	private SettingsResponse? _settings;
	private Currency _currency = Currency.USD;
	private bool _currencyPicked;

	// 2: the first account.
	private readonly Entry _accountName = new() { Placeholder = "e.g. Main bank account", MaxLength = 100 };
	private readonly Dictionary<AccountType, Border> _typeChips = [];
	private readonly Entry _opening = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly Label _openingLabel = new() { Style = Parts.Style("FieldLabel") };
	private readonly Label _openingError = Parts.ErrorLabel();
	private readonly Guid _accountKey = Guid.NewGuid();
	private AccountType _type = AccountType.Bank;
	private AccountResponse? _account;

	// 3: a budget, if they want one.
	private readonly Picker _category = new() { Title = "Choose a category" };
	private readonly Entry _budgetAmount = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly Label _budgetLabel = new() { Style = Parts.Style("FieldLabel") };
	private readonly Label _categoryError = Parts.ErrorLabel();
	private readonly Label _budgetError = Parts.ErrorLabel();
	private readonly VerticalStackLayout _budgetFields = new();
	private readonly Label _noCategories = new()
	{
		Text = "There are no expense categories to budget for yet. You can add a budget any time from the Budgets tab.",
		Style = Parts.Style("Secondary"),
		IsVisible = false
	};
	private readonly Guid _budgetKey = Guid.NewGuid();
	private List<CategoryResponse> _expense = [];
	private (string Category, decimal Amount)? _budget;

	// All set.
	private readonly VerticalStackLayout _summary = new() { Spacing = 12 };

	private int _step;
	private bool _busy;
	private bool _started;
	private bool _offlineShown;

	public OnboardingPage(ApiClient api, Session session, Onboarding onboarding)
	{
		_api = api;
		_session = session;
		_onboarding = onboarding;

		Title = "Welcome";
		Shell.SetNavBarIsVisible(this, false);
		NavigationPage.SetHasNavigationBar(this, false);
		SafeAreaEdges = SafeAreaEdges.None;
		this.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb("#FAF9F6"), Color.FromArgb("#111517"));

		_skip = new Button
		{
			Text = "Skip for now",
			BackgroundColor = Colors.Transparent,
			TextColor = Beige,
			FontFamily = "MontserratSemiBold",
			FontSize = 14,
			Padding = new Thickness(12, 0),
			MinimumHeightRequest = 48,
			VerticalOptions = LayoutOptions.Center
		};
		_skip.Clicked += async (_, _) => await SkipAsync();

		_next.Clicked += async (_, _) => await NextAsync();
		_secondary.Clicked += async (_, _) => await SecondaryAsync();

		_views = [CurrencyStep(), AccountStep(), BudgetStep(), AllSetStep()];

		Content = new ScrollView
		{
			SafeAreaEdges = SafeAreaEdges.None,
			Content = new VerticalStackLayout
			{
				Children =
				{
					Hero(),
					new VerticalStackLayout
					{
						Margin = new Thickness(16, -32, 16, 40),
						Spacing = 14,
						Children =
						{
							new Border { Style = Parts.Style("Card"), Padding = new Thickness(20, 22), Content = _stepView },
							_notice,
							_next,
							_secondary
						}
					}
				}
			}
		};

		ShowStep(0);
	}

	// ---------- Coming and going ----------

	private static bool Online => Connectivity.Current.NetworkAccess == NetworkAccess.Internet;

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		Connectivity.Current.ConnectivityChanged += OnConnectivityChanged;
		ShowOffline();

		if (_started)
			return;

		_started = true;
		await LoadSettingsAsync();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();
		Connectivity.Current.ConnectivityChanged -= OnConnectivityChanged;
	}

	private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs e) =>
		MainThread.BeginInvokeOnMainThread(async () =>
		{
			ShowOffline();

			if (Online && _settings == null)
				await LoadSettingsAsync();
		});

	/// <summary>Says so while there's no connection, and takes it back when there is.</summary>
	private void ShowOffline()
	{
		if (!Online)
		{
			_notice.Show(OfflineText);
			_offlineShown = true;
		}
		else if (_offlineShown)
		{
			_notice.Hide();
			_offlineShown = false;
		}
	}

	/// <summary>Android's back: one step back from the account, otherwise the same as "Skip for now".</summary>
	protected override bool OnBackButtonPressed()
	{
		if (_busy)
			return true;

		if (_step == 1 && _account == null)
			ShowStep(0);
		else if (_step == DoneStep)
			_ = FinishAsync();
		else
			_ = SkipAsync();

		return true;
	}

	// ---------- Steps ----------

	private void ShowStep(int step)
	{
		_step = step;
		_stepView.Content = _views[step];

		var (glyph, title, lede) = step switch
		{
			0 => (CoinsGlyph, "Your main currency", "Welcome to MyFinances! Three quick steps and you're ready."),
			1 => (Icons.Wallet, "Your first account", "Where your money is: a bank account, mobile money or the cash in your wallet."),
			2 => (Icons.Budgets, "A budget? (optional)", "A monthly limit for one kind of spending. Skip it if you'd rather not."),
			_ => (CircleCheckGlyph, "You're all set", "Your money has a home. Record what comes in and goes out with the round + button.")
		};

		_stepGlyph.Text = glyph;
		_title.Text = title;
		_lede.Text = lede;
		_eyebrow.Text = step < Steps ? $"STEP {step + 1} OF {Steps}" : "ALL DONE";
		_skip.IsVisible = step != DoneStep;

		_next.Text = step switch
		{
			0 => "Continue",
			1 => "Create account",
			2 => "Create budget",
			_ => "Go to my dashboard"
		};

		_secondary.IsVisible = step is 1 or 2;
		_secondary.Text = step == 1 ? "Back" : _noCategories.IsVisible ? "Continue" : "Skip this step";
		_next.IsVisible = step != 2 || !_noCategories.IsVisible;

		PaintDots();

		if (step == DoneStep)
			FillSummary();

		// A new step on the same screen: say so to TalkBack (not while the page is being built).
		if (_started)
			SemanticScreenReader.Announce($"{_eyebrow.Text}. {title}");
	}

	private async Task NextAsync()
	{
		switch (_step)
		{
			case 0:
				if (await TryAsync(SaveCurrencyAsync))
					ShowStep(1);
				break;

			case 1:
				if (await TryAsync(CreateAccountAsync))
				{
					ShowStep(2);
					await LoadCategoriesAsync();
				}
				break;

			case 2:
				if (await TryAsync(CreateBudgetAsync))
					ShowStep(DoneStep);
				break;

			default:
				await FinishAsync();
				break;
		}
	}

	private Task SecondaryAsync()
	{
		if (_busy)
			return Task.CompletedTask;

		if (_step == 1)
			ShowStep(0);
		else if (_step == 2)
			ShowStep(DoneStep);

		return Task.CompletedTask;
	}

	/// <summary>
	/// Runs a step's save with the buttons held, and turns "no
	/// connection" and the website's refusals into the note on the card.
	/// </summary>
	private async Task<bool> TryAsync(Func<Task<bool>> work)
	{
		if (_busy)
			return false;

		_busy = true;
		_next.IsEnabled = _secondary.IsEnabled = _skip.IsEnabled = false;
		_notice.Hide();
		_offlineShown = false;

		try
		{
			return await work();
		}
		catch (OfflineException)
		{
			_notice.Show(OfflineText);
			_offlineShown = true;
			return false;
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
			return false;
		}
		finally
		{
			_busy = false;
			_next.IsEnabled = _secondary.IsEnabled = _skip.IsEnabled = true;
		}
	}

	private async Task SkipAsync()
	{
		if (_busy)
			return;

		_onboarding.MarkDone();
		await CloseAsync();
	}

	private async Task FinishAsync()
	{
		_onboarding.MarkDone();
		await CloseAsync();

		try
		{
			if (Shell.Current != null)
				await Shell.Current.GoToAsync($"//{AppShell.Tabs.Home}");
		}
		catch (Exception)
		{
			// Already there, or the shell isn't up yet: the dashboard is what opens anyway.
		}
	}

	private async Task CloseAsync()
	{
		if (Navigation.ModalStack.Contains(this))
			await Navigation.PopModalAsync();
	}

	// ---------- 1: the main currency ----------

	private View CurrencyStep()
	{
		var rows = new VerticalStackLayout { Spacing = 8 };

		foreach (var c in Currencies)
		{
			var row = CurrencyRow(c);
			_currencyRows[c] = row;
			rows.Children.Add(row);
		}

		PaintCurrencies();

		return new VerticalStackLayout
		{
			Spacing = 14,
			Children =
			{
				new Label
				{
					Text = "Totals, budgets and reports are shown in this currency. Money in other currencies is converted at the rates you record.",
					Style = Parts.Style("Secondary")
				},
				rows,
				new Label { Text = "You can change it later in Settings.", Style = Parts.Style("Secondary") }
			}
		};
	}

	private Border CurrencyRow(Currency c)
	{
		var check = new Label { Text = CheckGlyph, FontFamily = "FA", FontSize = 16, TextColor = Green, VerticalOptions = LayoutOptions.Center, IsVisible = false };

		var row = new Border
		{
			Padding = new Thickness(14, 0),
			HeightRequest = 56,
			StrokeShape = new RoundRectangle { CornerRadius = 10 },
			Content = new Grid
			{
				ColumnDefinitions = { new(new GridLength(56)), new(GridLength.Star), new(GridLength.Auto) },
				ColumnSpacing = 8,
				Children =
				{
					new Label { Text = c.ToString(), FontFamily = "MontserratBold", FontSize = 15, VerticalOptions = LayoutOptions.Center }
						.ThemedText(("#1E293B", "#E4E7E9")),
					new Label { Text = CurrencyName(c), Style = Parts.Style("Secondary"), FontSize = 14, VerticalOptions = LayoutOptions.Center }.Column(1),
					check.Column(2)
				}
			}
		};

		AutomationProperties.SetIsInAccessibleTree(row, true);

		return row.OnTap(() =>
		{
			_currency = c;
			_currencyPicked = true;
			PaintCurrencies();
			return Task.CompletedTask;
		});
	}

	private void PaintCurrencies()
	{
		foreach (var (c, row) in _currencyRows)
		{
			var on = c == _currency;
			var check = (Label)((Grid)row.Content!).Children[2];

			check.IsVisible = on;
			row.StrokeThickness = on ? 2 : 1;

			if (on)
				row.Themed(("#10675D", "#9FCDC7"), ("#E8F3F1", "#1F3A36"));
			else
				row.Themed(("#E7E3DB", "#2C3337"), ("#FFFFFF", "#1A1F22"));

			SemanticProperties.SetDescription(row, $"{CurrencyName(c)}, {c}" + (on ? ", selected" : ""));
		}

		_openingLabel.Text = $"Opening balance ({_currency})";
		_budgetLabel.Text = $"Each month ({_currency})";
	}

	private static string CurrencyName(Currency c) => c switch
	{
		Currency.USD => "US dollar",
		Currency.ZWG => "Zimbabwe Gold",
		Currency.ZAR => "South African rand",
		Currency.GBP => "British pound",
		Currency.EUR => "Euro",
		_ => c.ToString()
	};

	private async Task LoadSettingsAsync()
	{
		try
		{
			_settings = await _api.GetAsync<SettingsResponse>("settings");

			// What they chose at sign-up, unless they've already tapped another.
			if (!_currencyPicked)
			{
				_currency = _settings.ReportingCurrency;
				PaintCurrencies();
			}
		}
		catch (Exception ex) when (ex is OfflineException or ApiException)
		{
			// Tried again on Continue, where a problem is shown.
		}
	}

	private async Task<bool> SaveCurrencyAsync()
	{
		_settings ??= await _api.GetAsync<SettingsResponse>("settings");

		if (_settings.ReportingCurrency == _currency)
			return true;

		// The website's settings form sends everything at once: all as it was, but the currency.
		var s = _settings;
		var request = new SettingsRequest
		{
			FullName = s.FullName,
			ReportingCurrency = _currency,
			DateFormat = s.DateFormat,
			FinancialYearStartMonth = s.FinancialYearStartMonth,
			DefaultDashboardPeriod = s.DefaultDashboardPeriod,
			Theme = s.Theme,
			BudgetWarningPercent = s.BudgetWarningPercent,
			BudgetLimitPercent = s.BudgetLimitPercent,
			BillReminderDays = s.BillReminderDays,
			EmailReminders = s.EmailReminders,
			ShowArchivedAccounts = s.ShowArchivedAccounts,
			DefaultAccountId = s.DefaultAccountId
		};

		var saved = await _api.SendAsync<SettingsSaved>(HttpMethod.Put, "settings", request, Guid.NewGuid());
		_settings = saved.Settings;

		try
		{
			// New forms then start in the new currency.
			_session.Me = await _api.MeAsync();
		}
		catch (Exception ex) when (ex is OfflineException or ApiException)
		{
			// The menu catches up next time.
		}

		return true;
	}

	// ---------- 2: the first account ----------

	private View AccountStep()
	{
		var chips = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };

		foreach (var t in Types)
		{
			var chip = Chip(t.Text(), () =>
			{
				_type = t;
				PaintTypes();
			});

			_typeChips[t] = chip;
			chips.Children.Add(chip);
		}

		PaintTypes();

		return new VerticalStackLayout
		{
			Spacing = 6,
			Children =
			{
				Parts.Field("Name", _accountName),
				new Label { Text = "Kind of account", Style = Parts.Style("FieldLabel"), Margin = new Thickness(0, 10, 0, 4) },
				chips,
				new VerticalStackLayout
				{
					Margin = new Thickness(0, 4, 0, 0),
					Children =
					{
						_openingLabel,
						new Border { Style = Parts.Style("Field"), Content = _opening },
						new Label { Text = "What's in it today. Leave it empty if it starts at nothing.", Style = Parts.Style("Secondary"), Margin = new Thickness(0, 4, 0, 0) },
						_openingError
					}
				}
			}
		};
	}

	private void PaintTypes()
	{
		foreach (var (t, chip) in _typeChips)
			PaintChip(chip, t.Text(), t == _type);
	}

	private async Task<bool> CreateAccountAsync()
	{
		// Made already (a second tap after going back, say): carry on with it.
		if (_account != null)
			return true;

		var opening = 0m;

		_openingError.Show(!string.IsNullOrWhiteSpace(_opening.Text) && !Parts.TryAmount(_opening.Text, out opening)
			? "Enter an amount, such as 1250.50."
			: null);

		if (_openingError.IsVisible)
			return false;

		var name = _accountName.Text?.Trim();

		_account = await _api.CreateAccountAsync(new AccountRequest
		{
			// The same key on every try, so a retry after a dropped answer doesn't make a second account.
			ClientId = _accountKey,
			Name = string.IsNullOrEmpty(name) ? _type.Text() : name,
			Type = _type,
			Currency = _currency,
			OpeningBalance = opening,
			OpeningDate = DateOnly.FromDateTime(DateTime.Today)
		});

		Feedback.Buzz();
		return true;
	}

	// ---------- 3: a budget, if they want one ----------

	private View BudgetStep()
	{
		_budgetFields.Children.Add(Parts.Field("Category", _category, error: _categoryError));
		_budgetFields.Children.Add(new VerticalStackLayout
		{
			Children =
			{
				_budgetLabel,
				new Border { Style = Parts.Style("Field"), Content = _budgetAmount },
				_budgetError
			}
		});

		return new VerticalStackLayout
		{
			Spacing = 10,
			Children =
			{
				new Label
				{
					Text = "Pick something you spend on every month, such as groceries or transport, and how much you mean to spend on it. " +
						"You can add more budgets, or none, any time.",
					Style = Parts.Style("Secondary")
				},
				_budgetFields,
				_noCategories
			}
		};
	}

	private async Task LoadCategoriesAsync()
	{
		try
		{
			var all = await _api.CategoriesAsync();
			_expense = all.Where(c => c.Kind == CategoryKind.Expense && c.IsActive).OrderBy(c => c.Name).ToList();
		}
		catch (OfflineException)
		{
			_notice.Show(OfflineText);
			_offlineShown = true;
			return;
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
			return;
		}

		_category.Items.Clear();

		foreach (var c in _expense)
			_category.Items.Add(c.Name);

		_noCategories.IsVisible = _expense.Count == 0;
		_budgetFields.IsVisible = _expense.Count > 0;

		if (_step == 2)
			ShowStep(2);
	}

	private async Task<bool> CreateBudgetAsync()
	{
		// Offline when the step opened: fetch the categories now, then let them pick.
		if (_expense.Count == 0)
		{
			await LoadCategoriesAsync();
			return false;
		}

		var amount = 0m;

		_categoryError.Show(_category.SelectedIndex < 0 ? "Choose a category." : null);
		_budgetError.Show(!Parts.TryAmount(_budgetAmount.Text, out amount) || amount < 0.01m || amount > 9_999_999_999_999m
			? "Enter an amount above zero."
			: null);

		if (_categoryError.IsVisible || _budgetError.IsVisible)
			return false;

		var category = _expense[_category.SelectedIndex];
		var today = DateTime.Today;

		await _api.SendAsync<BudgetDetailResponse>(HttpMethod.Post, "budgets", new BudgetRequest
		{
			CategoryId = category.Id,
			Period = BudgetPeriod.Monthly,
			Amount = amount,
			Currency = _currency,
			StartDate = new DateOnly(today.Year, today.Month, 1)
		}, _budgetKey);

		_budget = (category.Name, amount);
		Feedback.Buzz();
		return true;
	}

	// ---------- All set ----------

	private View AllSetStep()
	{
		var tile = new Border
		{
			WidthRequest = 64,
			HeightRequest = 64,
			HorizontalOptions = LayoutOptions.Center,
			StrokeThickness = 0,
			StrokeShape = new RoundRectangle { CornerRadius = 32 },
			Content = new Label { Text = CheckGlyph, FontFamily = "FA", FontSize = 26, TextColor = Palette.Income, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
		}.Themed(("#E6F4EC", "#16291F"), ("#E6F4EC", "#16291F"));

		return new VerticalStackLayout
		{
			Spacing = 16,
			Children =
			{
				tile,
				new Label { Text = "Here's what is ready:", Style = Parts.Style("PanelTitle"), HorizontalTextAlignment = TextAlignment.Center },
				_summary
			}
		};
	}

	private void FillSummary()
	{
		_summary.Children.Clear();
		_summary.Children.Add(SummaryRow(true, $"Main currency: {CurrencyName(_currency)} ({_currency})"));

		_summary.Children.Add(_account is { } a
			? SummaryRow(true, $"{a.Name}, starting at {Amounts.Format(a.OpeningBalance, a.Currency)}")
			: SummaryRow(false, "No account yet. Add one any time from More, then Accounts."));

		_summary.Children.Add(_budget is { } b
			? SummaryRow(true, $"A budget of {Amounts.Format(b.Amount, _currency)} a month for {b.Category}")
			: SummaryRow(false, "No budget yet. Add one any time from the Budgets tab."));
	}

	private static Grid SummaryRow(bool done, string text) => new()
	{
		ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
		ColumnSpacing = 12,
		Children =
		{
			new Label
			{
				Text = done ? CircleCheckGlyph : Icons.Clock,
				FontFamily = "FA",
				FontSize = 16,
				TextColor = done ? Palette.Income : Palette.Muted,
				VerticalOptions = LayoutOptions.Start,
				Margin = new Thickness(0, 1, 0, 0)
			},
			new Label { Text = text, FontSize = 15 }.ThemedText(("#1E293B", "#E4E7E9")).Column(1)
		}
	};

	// ---------- Pieces ----------

	/// <summary>The green band at the top, drawn up under the status bar as on the sign-in screen.</summary>
	private Grid Hero()
	{
		var glyphTile = new Border
		{
			WidthRequest = 56,
			HeightRequest = 56,
			HorizontalOptions = LayoutOptions.Start,
			StrokeThickness = 0,
			StrokeShape = new RoundRectangle { CornerRadius = 16 },
			BackgroundColor = Color.FromArgb("#26FFFFFF"),
			Content = _stepGlyph
		};

		var brand = new HorizontalStackLayout
		{
			Spacing = 10,
			VerticalOptions = LayoutOptions.Center,
			Children =
			{
				new Label { Text = Icons.Wallet, FontFamily = "FA", FontSize = 18, TextColor = Beige, VerticalOptions = LayoutOptions.Center },
				new Label { Text = "MyFinances", FontFamily = "MontserratBold", FontSize = 17, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center }
			}
		};

		return new Grid
		{
			Padding = new Thickness(24, 44, 12, 60),
			Background = new LinearGradientBrush(
				[
					new GradientStop(Color.FromArgb("#0C5047"), 0),
					new GradientStop(Color.FromArgb("#10675D"), 0.45f),
					new GradientStop(Color.FromArgb("#0A443D"), 1)
				],
				new Point(0, 0), new Point(1, 1)),
			Children =
			{
				new VerticalStackLayout
				{
					Spacing = 14,
					Children =
					{
						new Grid
						{
							ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
							Children = { brand, _skip.Column(1) }
						},
						glyphTile,
						new VerticalStackLayout
						{
							Spacing = 6,
							Margin = new Thickness(0, 0, 12, 0),
							Children = { _eyebrow, _title, _lede }
						},
						_dots
					}
				}
			}
		};
	}

	private void PaintDots()
	{
		_dots.Children.Clear();

		for (var i = 0; i < Steps; i++)
		{
			_dots.Children.Add(new BoxView
			{
				HeightRequest = 8,
				WidthRequest = i == _step ? 24 : 8,
				CornerRadius = 4,
				Color = i <= _step ? Beige : FaintWhite,
				VerticalOptions = LayoutOptions.Center
			});
		}

		SemanticProperties.SetDescription(_dots, _step < Steps ? $"Step {_step + 1} of {Steps}" : "All steps done");
	}

	/// <summary>A round choice, at least 48 high, green when picked.</summary>
	private static Border Chip(string text, Action pick)
	{
		var chip = new Border
		{
			Padding = new Thickness(16, 0),
			HeightRequest = 48,
			Margin = new Thickness(0, 0, 8, 8),
			StrokeShape = new RoundRectangle { CornerRadius = 24 },
			StrokeThickness = 1,
			Content = new Label { Text = text, FontFamily = "MontserratSemiBold", FontSize = 14, VerticalOptions = LayoutOptions.Center }
		};

		AutomationProperties.SetIsInAccessibleTree(chip, true);

		return chip.OnTap(() =>
		{
			pick();
			return Task.CompletedTask;
		});
	}

	private static void PaintChip(Border chip, string text, bool on)
	{
		var label = (Label)chip.Content!;

		if (on)
		{
			chip.Themed(("#10675D", "#10675D"), ("#10675D", "#10675D"));
			label.ThemedText(("#FFFFFF", "#FFFFFF"));
		}
		else
		{
			chip.Themed(("#E7E3DB", "#2C3337"), ("#FFFFFF", "#1A1F22"));
			label.ThemedText(("#3F4245", "#E4E7E9"));
		}

		SemanticProperties.SetDescription(chip, on ? $"{text}, selected" : text);
	}
}
