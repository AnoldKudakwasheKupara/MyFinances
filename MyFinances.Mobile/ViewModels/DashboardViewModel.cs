using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Services;

namespace MyFinances.Mobile.ViewModels;

/// <summary>
/// The dashboard as the website shows it, ready to draw. Every figure
/// comes from the server; when there is no signal the last copy is
/// shown with when it was fetched.
/// </summary>
public sealed class DashboardViewModel : INotifyPropertyChanged
{
	private const string CacheKey = "dashboard";

	private readonly ApiClient _api;
	private readonly Session _session;
	private readonly Cache _cache;
	private readonly SyncService _sync;
	private string? _pending;

	private DashboardResponse? _data;
	private bool _isRefreshing;
	private bool _isLoading = true;
	private string? _notice;
	private bool _noticeIsError;
	private DashboardPeriod? _period;

	public DashboardViewModel(ApiClient api, Session session, Cache cache, SyncService sync)
	{
		_api = api;
		_session = session;
		_cache = cache;
		_sync = sync;

		// What is still waiting to be sent, and a fresh dashboard once it has gone.
		_sync.Changed += () => _ = CountPendingAsync();
		_sync.Sent += () => _ = LoadAsync(fromCache: false);

		RefreshCommand = new Command(async () => await LoadAsync(fromCache: false));
	}

	public event PropertyChangedEventHandler? PropertyChanged;

	public Command RefreshCommand { get; }

	public DashboardResponse? Data => _data;

	public bool IsRefreshing
	{
		get => _isRefreshing;
		set => Set(ref _isRefreshing, value);
	}

	public bool IsLoading
	{
		get => _isLoading;
		private set => Set(ref _isLoading, value);
	}

	/// <summary>A note at the top: shown offline, or when something went wrong.</summary>
	public string? Notice
	{
		get => _notice;
		private set
		{
			Set(ref _notice, value);
			OnPropertyChanged(nameof(HasNotice));
		}
	}

	public bool HasNotice => !string.IsNullOrEmpty(_notice);

	/// <summary>"2 changes waiting to send", or nothing.</summary>
	public string? Pending
	{
		get => _pending;
		private set
		{
			Set(ref _pending, value);
			OnPropertyChanged(nameof(HasPending));
		}
	}

	public bool HasPending => !string.IsNullOrEmpty(_pending);

	public async Task CountPendingAsync()
	{
		var ops = await _sync.Outbox.AllAsync();
		var failed = ops.Count(o => o.Failed);

		Pending = ops.Count == 0 ? null
			: failed > 0 ? (failed == 1 ? "1 change wasn't accepted. Open Transactions to fix it." : $"{failed} changes weren't accepted. Open Transactions to fix them.")
			: ops.Count == 1 ? "1 change is waiting to send." : $"{ops.Count} changes are waiting to send.";
	}

	public bool NoticeIsError
	{
		get => _noticeIsError;
		private set => Set(ref _noticeIsError, value);
	}

	public IReadOnlyList<string> Periods { get; } =
		Enum.GetValues<DashboardPeriod>().Select(p => p.Text()).ToList();

	public int PeriodIndex
	{
		get => _data == null ? 0 : (int)_data.Period;
		set
		{
			if (value < 0 || _data == null || value == (int)_data.Period)
				return;

			_period = (DashboardPeriod)value;
			_ = LoadAsync(fromCache: false);
		}
	}

	// ---------- Masthead ----------

	public string Today => DateTime.Now.ToString("dddd, d MMMM yyyy").ToUpperInvariant();

	public string Greeting
	{
		get
		{
			var hour = DateTime.Now.Hour;
			return hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
		}
	}

	public string FirstName => _session.Me?.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;

	public bool HasName => FirstName.Length > 0;

	/// <summary>", " before the name, or nothing when there is no name to show.</summary>
	public string NameComma => HasName ? ", " : string.Empty;

	public string RangeText => _data == null ? string.Empty : $"{Date(_data.From)} – {Date(_data.To)}";

	public bool HasAccounts => _data?.HasAccounts == true;

	public bool NoAccounts => _data != null && !_data.HasAccounts;

	public bool HasTransactions => _data?.HasTransactions == true;

	// ---------- Lists ----------

	public ObservableCollection<Tile> Tiles { get; } = new();

	public ObservableCollection<Row> Accounts { get; } = new();

	public ObservableCollection<Row> Recent { get; } = new();

	public ObservableCollection<Meter> Budgets { get; } = new();

	public ObservableCollection<Meter> Goals { get; } = new();

	/// <summary>Habit categories this calendar month, against their limits.</summary>
	public ObservableCollection<HabitRow> Habits { get; } = new();

	public bool HasHabits => Habits.Count > 0;

	public ObservableCollection<Row> Bills { get; } = new();

	public ObservableCollection<SummaryItem> Summary { get; } = new();

	public ObservableCollection<SpendingRow> Spending { get; } = new();

	public bool NoBudgets => Budgets.Count == 0;

	// ---------- This cycle, from the monthly plan ----------

	public bool HasCycle => _data?.Cycle != null;

	public string CycleLeft => _data?.Cycle is { } c ? Amounts.Format(c.LeftToSpend, c.Currency) : string.Empty;

	public string CycleVerdict => _data?.Cycle is { } c ? MyFinances.Contracts.Plans.Text(c.Verdict) : string.Empty;

	public string CycleGlyph => _data?.Cycle is { } c ? Pages.MonthPlanParts.Glyph(c.Verdict) : string.Empty;

	public Color CycleInk => _data?.Cycle is { } c ? Pages.MonthPlanParts.Ink(c.Verdict) : Palette.Head;

	public string CycleNote => _data?.Cycle is { } c
		? $"{(c.DaysLeft == 1 ? "1 day" : $"{c.DaysLeft} days")} left in the cycle" + (c.Reason is { } r ? $" · {r}" : "")
		: string.Empty;

	public bool NoGoals => Goals.Count == 0;

	public bool NoBills => Bills.Count == 0;

	public bool NoRecent => Recent.Count == 0;

	public bool NoSpending => Spending.Count == 0;

	// ---------- Loading ----------

	public async Task LoadAsync(bool fromCache)
	{
		// A pull to refresh while the page is still loading waits for that load.
		if (!await _loading.WaitAsync(0))
		{
			IsRefreshing = false;
			return;
		}

		try
		{
			await LoadOnceAsync(fromCache);
		}
		finally
		{
			_loading.Release();
		}
	}

	private readonly SemaphoreSlim _loading = new(1, 1);

	/// <summary>
	/// IsRefreshing is only ever turned on by the pull gesture: setting
	/// it from here would make the RefreshView run its command again.
	/// </summary>
	private async Task LoadOnceAsync(bool fromCache)
	{
		if (fromCache && _data == null)
		{
			var (cached, savedAt) = await _cache.LoadAsync<DashboardResponse>(CacheKey);

			if (cached != null)
			{
				Show(cached);
				Notice = $"Last updated {Ago(savedAt)}.";
				NoticeIsError = false;
			}
		}

		try
		{
			_session.Me = await _api.MeAsync();

			var fresh = await _api.DashboardAsync(_period);
			await _cache.SaveAsync(CacheKey, fresh);

			Show(fresh);
			Notice = null;
		}
		catch (OfflineException ex)
		{
			Notice = _data == null ? ex.Message : $"You're offline. Showing what was here {Ago((await _cache.LoadAsync<DashboardResponse>(CacheKey)).SavedAt)}.";
			NoticeIsError = _data == null;
		}
		catch (ApiException ex)
		{
			Notice = ex.Message;
			NoticeIsError = true;
		}
		catch (Exception ex)
		{
			// Whatever it was, the page stays open and says so.
			System.Diagnostics.Debug.WriteLine(ex);
			Notice = "Something went wrong loading your dashboard. Pull down to try again.";
			NoticeIsError = true;
		}
		finally
		{
			IsRefreshing = false;
			IsLoading = false;
		}
	}

	/// <summary>The colours were picked for the theme; pick them again after it changes.</summary>
	public void ThemeChanged()
	{
		if (_data != null)
			Show(_data);
	}

	/// <summary>Amounts hidden or shown again: the figures are written afresh.</summary>
	public void Redraw() => ThemeChanged();

	private void Show(DashboardResponse d)
	{
		_data = d;
		_period = d.Period;
		var c = d.Currency;

		// The home-screen widget shows this month's figures.
		if (d.Period == DashboardPeriod.ThisMonth)
			Widget.Update(MyFinances.Services.Money.Format(d.Available.Amount, c), MyFinances.Services.Money.Format(d.Expenses.Amount, c));

		// The plan widget shows the running cycle, whatever period is shown here.
		Widget.UpdatePlan(d.Cycle);

		Tiles.Clear();
		Tiles.Add(new Tile("BALANCE", Icons.Wallet, "Total available", Amounts.Format(d.Available.Amount, c),
			d.AvailableUnconverted.Count == 0
				? Change(d.Available.ChangePercent, higherIsGood: true)
				: ($"Leaves out {string.Join(", ", d.AvailableUnconverted.Select(u => Amounts.Format(u.Amount, u.Currency)))}: no rate", null),
			Tone.Ink, AppShell.Routes.Accounts));
		Tiles.Add(new Tile("MONEY IN", Icons.ArrowDown, "Income", Amounts.Format(d.Income.Amount, c),
			Change(d.Income.ChangePercent, higherIsGood: true), Tone.Green, Filtered(d, TransactionType.Income)));
		Tiles.Add(new Tile("MONEY OUT", Icons.ArrowUp, "Expenses", Amounts.Format(d.Expenses.Amount, c),
			Change(d.Expenses.ChangePercent, higherIsGood: false), Tone.Rose, Filtered(d, TransactionType.Expense)));
		Tiles.Add(new Tile("WEALTH", Icons.TrendUp, "Net worth", Amounts.Format(d.NetWorth.Amount, c),
			Change(d.NetWorth.ChangePercent, higherIsGood: true), Tone.Teal, AppShell.Routes.Holdings));

		Accounts.Clear();
		foreach (var a in d.Accounts)
		{
			Accounts.Add(new Row(a.Type.Icon(), a.Name, a.Type.Text(), Amounts.Format(a.Balance, a.Currency),
				a.Balance < 0 ? Palette.Expense : null, a.Currency.ToString(), $"account?id={a.Id}"));
		}

		Recent.Clear();
		foreach (var t in d.Recent)
		{
			var (amount, color) = Display.Amount(t);

			Recent.Add(new Row(t.Type.Icon(), t.Description, Display.Where(t, _session.Me?.DateFormat), amount, color, null, $"transaction?id={t.Id}"));
		}

		Budgets.Clear();
		foreach (var b in d.Budgets.OrderByDescending(b => b.Percent).Take(5))
		{
			Budgets.Add(new Meter(b.Name, $"{b.Percent:0}%",
				$"{Amounts.Format(b.Spent, b.Currency)} of {Amounts.Format(b.Amount, b.Currency)}",
				(double)Math.Min(100, b.Percent) / 100,
				b.State switch
				{
					BudgetState.Over => Palette.Expense,
					BudgetState.Warning => Color.FromArgb("#F5B042"),
					_ => Palette.Bright
				}));
		}

		Goals.Clear();
		foreach (var g in d.Goals)
		{
			Goals.Add(new Meter(g.Name, $"{g.Percent:0}%",
				$"{Amounts.Format(g.Saved, g.Currency)} of {Amounts.Format(g.Target, g.Currency)}",
				(double)Math.Min(100, g.Percent) / 100,
				g.Percent >= 100 ? Palette.Income : Palette.Bright));
		}

		Habits.Clear();
		foreach (var h in d.Habits ?? [])
		{
			var over = h.Over > 0;
			var byMember = h.ByMember.Count > 1 || h.ByMember.Any(m => m.MemberId == null)
				? string.Join(" · ", h.ByMember.Select(m => $"{m.Name} {Amounts.Format(m.Amount, h.Currency)}"))
				: null;

			Habits.Add(new HabitRow(
				h.Name,
				h.MonthlyLimit is { } limit ? $"{Amounts.Format(h.ThisMonth, h.Currency)} of {Amounts.Format(limit, h.Currency)}" : Amounts.Format(h.ThisMonth, h.Currency),
				h.Percent != null,
				(double)Math.Min(100, h.Percent ?? 0) / 100,
				over ? Palette.Expense : h.Percent >= 80 ? Color.FromArgb("#F5B042") : Palette.Bright,
				// The sentence names amounts, so it stays out of sight while they are hidden.
				Amounts.Hidden ? null : h.Sentence,
				byMember));
		}

		Bills.Clear();
		foreach (var b in d.Bills)
		{
			var (state, color) = b.State switch
			{
				BillState.Overdue => ("Overdue", Palette.Expense),
				BillState.DueSoon => ("Due soon", Palette.Warning),
				_ => ("Upcoming", (Color?)null)
			};

			Bills.Add(new Row(Icons.Bills, b.Name, $"{Date(b.NextDueDate)} · {state}", Amounts.Format(b.Amount, b.Currency), color, null, AppShell.Routes.Bills));
		}

		Spending.Clear();
		var palette = Palette.Series;
		var shown = d.Spending.Take(7).ToList();
		var rest = d.Spending.Skip(7).Sum(s => s.Amount);
		var total = d.Spending.Sum(s => s.Amount);

		for (var i = 0; i < shown.Count; i++)
			Spending.Add(new SpendingRow(shown[i].Name, Amounts.Format(shown[i].Amount, c), Share(shown[i].Amount, total), palette[i % palette.Length]));

		if (rest > 0)
			Spending.Add(new SpendingRow("Other", Amounts.Format(rest, c), Share(rest, total), Palette.Other));

		Summary.Clear();
		Summary.Add(new SummaryItem("TOTAL INCOME", Amounts.Format(d.Income.Amount, c), null));
		Summary.Add(new SummaryItem("TOTAL EXPENSES", Amounts.Format(d.Expenses.Amount, c), null));
		Summary.Add(new SummaryItem("NET CASH FLOW", Amounts.Signed(d.NetCashFlow, c), d.NetCashFlow < 0 ? Palette.Expense : null));
		Summary.Add(new SummaryItem("SAVINGS RATE", d.SavingsRate == null ? "—" : $"{d.SavingsRate:0.#}%", null));
		Summary.Add(new SummaryItem("DAILY SPENDING", Amounts.Format(d.DailySpending, c), null));
		Summary.Add(new SummaryItem("LARGEST EXPENSE", d.LargestExpense == null ? "—" : Amounts.Format(d.LargestExpense.Value, c), null));
		Summary.Add(new SummaryItem("TRANSACTIONS", d.TransactionCount.ToString("N0"), null));

		foreach (var name in new[]
		{
			nameof(Data), nameof(RangeText), nameof(HasAccounts), nameof(NoAccounts), nameof(HasTransactions),
			nameof(PeriodIndex), nameof(FirstName), nameof(HasName), nameof(NameComma), nameof(Greeting),
			nameof(NoBudgets), nameof(NoGoals), nameof(NoBills), nameof(NoRecent), nameof(NoSpending), nameof(HasHabits),
			nameof(HasCycle), nameof(CycleLeft), nameof(CycleVerdict), nameof(CycleGlyph), nameof(CycleInk), nameof(CycleNote)
		})
		{
			OnPropertyChanged(name);
		}
	}

	// ---------- Helpers ----------

	private string Date(DateOnly date) => Display.Date(date, _session.Me?.DateFormat);

	private static string Share(decimal part, decimal total) =>
		total == 0 ? string.Empty : $"{part / total * 100:0.0}%";

	/// <summary>The website's "↑ 12.5% vs previous period", coloured by whether it is good news.</summary>
	private static (string Text, bool? Good) Change(decimal? percent, bool higherIsGood)
	{
		if (percent == null)
			return (string.Empty, null);

		if (percent == 0)
			return ("— 0% vs previous period", null);

		var arrow = percent > 0 ? "↑" : "↓";
		return ($"{arrow} {Math.Abs(percent.Value):0.#}% vs previous period", percent > 0 == higherIsGood);
	}

	/// <summary>The transactions list, showing one kind over the dashboard's period.</summary>
	private static string Filtered(DashboardResponse d, TransactionType type) =>
		$"//transactions?type={type}&from={d.From:yyyy-MM-dd}&to={d.To:yyyy-MM-dd}";

	private static string Ago(DateTimeOffset? when)
	{
		if (when == null)
			return "earlier";

		var span = DateTimeOffset.UtcNow - when.Value;

		return span.TotalMinutes < 1 ? "just now"
			: span.TotalMinutes < 60 ? $"{(int)span.TotalMinutes} min ago"
			: span.TotalHours < 24 ? $"{(int)span.TotalHours} h ago"
			: $"on {when.Value.LocalDateTime:d MMM 'at' HH:mm}";
	}

	private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
	{
		if (EqualityComparer<T>.Default.Equals(field, value))
			return;

		field = value;
		OnPropertyChanged(name);
	}

	private void OnPropertyChanged([CallerMemberName] string? name = null) =>
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public enum Tone
{
	Ink,
	Green,
	Rose,
	Teal
}

/// <summary>A headline tile: its pill, title, figure and how it moved.</summary>
public sealed class Tile
{
	public Tile(string badge, string icon, string title, string value, (string Text, bool? Good) change, Tone tone, string route)
	{
		Route = route;
		Badge = badge;
		Icon = icon;
		Title = title;
		Value = value;
		Note = change.Text;

		var dark = Application.Current?.RequestedTheme == AppTheme.Dark;

		(Background, Ink, BadgeBackground, BadgeInk) = (tone, dark) switch
		{
			(Tone.Ink, _) => (Gradient("#1F2937", "#334155"), Colors.White, Color.FromArgb("#29FFFFFF"), Colors.White),
			(Tone.Green, false) => (Gradient("#F1FAF5", "#E6F6EE"), Color.FromArgb("#1E293B"), Color.FromArgb("#D8F0E4"), Color.FromArgb("#0F6B4A")),
			(Tone.Rose, false) => (Gradient("#FEF5F6", "#FDEAEC"), Color.FromArgb("#1E293B"), Color.FromArgb("#FADADD"), Color.FromArgb("#A8262F")),
			(Tone.Teal, false) => (Gradient("#F0FAFD", "#E3F3F8"), Color.FromArgb("#1E293B"), Color.FromArgb("#D5ECF4"), Color.FromArgb("#0B5F76")),
			(Tone.Green, true) => (Gradient("#162A21", "#13251C"), Color.FromArgb("#E4E7E9"), Color.FromArgb("#1F3E2E"), Color.FromArgb("#94E2C0")),
			(Tone.Rose, true) => (Gradient("#2F1D20", "#29191C"), Color.FromArgb("#E4E7E9"), Color.FromArgb("#48262B"), Color.FromArgb("#F5AAB0")),
			_ => (Gradient("#152B32", "#12252B"), Color.FromArgb("#E4E7E9"), Color.FromArgb("#1D3C46"), Color.FromArgb("#9ADCEC"))
		};

		var onInk = tone == Tone.Ink;

		NoteColor = change.Good switch
		{
			true => onInk ? Color.FromArgb("#A7F3D0") : Palette.Income,
			false => onInk ? Color.FromArgb("#FECACA") : Palette.Expense,
			null => Ink.WithAlpha(0.75f)
		};
	}

	public string Badge { get; }

	/// <summary>Where a tap on the tile leads.</summary>
	public string Route { get; }

	public string Icon { get; }

	public string Title { get; }

	public string Value { get; }

	public string Note { get; }

	public Brush Background { get; }

	public Color Ink { get; }

	public Color NoteColor { get; }

	public Color BadgeBackground { get; }

	public Color BadgeInk { get; }

	private static LinearGradientBrush Gradient(string from, string to) =>
		new(new GradientStopCollection
		{
			new GradientStop(Color.FromArgb(from), 0),
			new GradientStop(Color.FromArgb(to), 1)
		}, new Point(0, 0), new Point(1, 1));
}

/// <summary>A list row: icon, title, a line under it and an amount.</summary>
public sealed record Row(string Icon, string Title, string Subtitle, string Amount, Color? AmountColor, string? Tag, string? Route = null)
{
	public bool HasTag => Tag != null;

	public Color AmountColorOrDefault => AmountColor ?? Palette.Head;
}

/// <summary>A budget or goal with its progress bar.</summary>
public sealed record Meter(string Title, string Percent, string Detail, double Progress, Color Bar);

/// <summary>A habit on the dashboard: this month's amount (against its limit), the server's sentence, and who spent it.</summary>
public sealed record HabitRow(string Title, string Amount, bool HasLimit, double Progress, Color Bar, string? Sentence, string? ByMember)
{
	public bool HasSentence => Sentence != null;

	public bool HasByMember => ByMember != null;
}

public sealed record SummaryItem(string Label, string Value, Color? ValueColor)
{
	public Color ValueColorOrDefault => ValueColor ?? Palette.Head;
}

public sealed record SpendingRow(string Name, string Amount, string Share, Color Swatch);

/// <summary>The website's colours, picked for the current theme.</summary>
public static class Palette
{
	private static bool Dark => Application.Current?.RequestedTheme == AppTheme.Dark;

	public static Color Income => Color.FromArgb(Dark ? "#5FD1A0" : "#1F7A55");

	public static Color Expense => Color.FromArgb(Dark ? "#F39191" : "#C02B2B");

	public static Color Transfer => Color.FromArgb(Dark ? "#8FB4EC" : "#2B62B8");

	public static Color Warning => Color.FromArgb(Dark ? "#F0B860" : "#B45309");

	public static Color Head => Color.FromArgb(Dark ? "#E4E7E9" : "#1E293B");

	public static Color Muted => Color.FromArgb(Dark ? "#9CA5AB" : "#5E6267");

	public static Color Grid => Color.FromArgb(Dark ? "#2C3337" : "#E7E3DB");

	public static Color Bright => Color.FromArgb("#2A8F82");

	public static Color Other => Color.FromArgb(Dark ? "#5B6B85" : "#A3ADBB");

	/// <summary>The chart colours the website's charts use, in the same order.</summary>
	public static Color[] Series => (Dark
			? new[] { "#3987E5", "#D95926", "#199E70", "#C98500", "#D55181", "#008300", "#9085E9", "#E66767" }
			: new[] { "#2A78D6", "#EB6834", "#1BAF7A", "#EDA100", "#E87BA4", "#008300", "#6250D6", "#E34948" })
		.Select(Color.FromArgb)
		.ToArray();

	public static Color ChartIncome => Series[2];

	public static Color ChartExpense => Series[1];
}
