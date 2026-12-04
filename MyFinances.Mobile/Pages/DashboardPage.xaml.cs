using System.ComponentModel;
using MyFinances.Contracts;
using MyFinances.Mobile.Core;
using MyFinances.Mobile.Controls;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

public partial class DashboardPage : ContentPage
{
	private readonly DashboardViewModel _model;
	private readonly FlowsChart _chart = new();
	private readonly Updater _updater;
	private readonly Changes _changes;
	private bool _loaded;

	public DashboardPage(DashboardViewModel model, Updater updater, SyncService sync, Changes changes)
	{
		InitializeComponent();
		_changes = changes;

		// The round "+" over everything: quick add.
		Content = Kit.WithFab((View)Content, Kit.OpenQuickAdd, "Add a transaction");
		Kit.AddSyncSign(this, sync);

		ShowEye();
		Amounts.Changed += () => MainThread.BeginInvokeOnMainThread(() =>
		{
			ShowEye();
			_model.Redraw();
		});

		_updater = updater;
		_updater.Changed += ShowUpdate;
		ShowUpdate();

		BindingContext = _model = model;
		Chart.Drawable = _chart;

		_model.PropertyChanged += OnModelChanged;

		if (Application.Current != null)
			Application.Current.RequestedThemeChanged += (_, _) => { _model.ThemeChanged(); Chart.Invalidate(); };
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		await _model.CountPendingAsync();

		if (_loaded)
			return;

		_loaded = true;

		// The last copy first, so the page fills at once; then the server.
		await _model.LoadAsync(fromCache: true);
	}

	private async void OnPlanTapped(object? sender, TappedEventArgs e) =>
		await Shell.Current.GoToAsync(MonthPlanRoutes.Month);

	private async void OnTileTapped(object? sender, TappedEventArgs e)
	{
		if ((sender as BindableObject)?.BindingContext is Tile tile)
			await Shell.Current.GoToAsync(tile.Route);
	}

	/// <summary>A row with somewhere to go opens it when tapped.</summary>
	private void OnRowBound(object? sender, EventArgs e)
	{
		if (sender is not Grid grid || grid.BindingContext is not Row { Route: { } route } || grid.GestureRecognizers.Count > 0)
			return;

		var tap = new TapGestureRecognizer();
		tap.Tapped += async (_, _) => await Shell.Current.GoToAsync(route);
		grid.GestureRecognizers.Add(tap);
	}

	/// <summary>The banner at the top when a new version has been downloaded.</summary>
	private void ShowUpdate()
	{
		UpdateBanner.IsVisible = _updater.Ready != null;

		if (_updater.Ready is { } update)
			UpdateTitle.Text = $"MyFinances {update.Version} is ready";
	}

	private async void OnInstallUpdate(object? sender, TappedEventArgs e) => await _updater.InstallAsync();

	private void OnToggleAmounts(object? sender, EventArgs e) => Amounts.Toggle();

	/// <summary>An open eye while amounts show; a crossed one while they're hidden.</summary>
	private void ShowEye()
	{
		EyeItem.Text = Amounts.Hidden ? "Show amounts" : "Hide amounts";
		EyeItem.IconImageSource = new FontImageSource
		{
			FontFamily = "FA",
			Glyph = Amounts.Hidden ? Icons.EyeSlash : Icons.Eye,
			Size = 18,
			Color = MyFinances.Mobile.ViewModels.Palette.Muted
		};
	}

	private async void OnPendingTapped(object? sender, TappedEventArgs e) =>
		await Shell.Current.GoToAsync("//transactions");

	private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName != nameof(DashboardViewModel.Data) || _model.Data == null)
			return;

		_chart.Points = _model.Data.Series;
		_chart.Currency = _model.Data.Currency;
		Chart.Invalidate();

		DrawAttention(_model.Data.Tip, _model.Data.Watch);
	}

	// ---------- Tip and watch list ----------

	/// <summary>At most one tip a week, then the watch list; both from the server.</summary>
	private void DrawAttention(TipResponse? tip, WatchListResponse? watch)
	{
		AttentionSlot.Children.Clear();

		// Regular entries waiting on their date: a badge that opens the pending list.
		if (_model.Data is { PendingCount: > 0 } data)
			AttentionSlot.Children.Add(RecurringParts.PendingCard(data.PendingCount));

		if (tip != null)
			AttentionSlot.Children.Add(WatchParts.TipCard(tip,
				() => AnswerTipAsync(tip, "snooze", "Hidden for a month"),
				() => AnswerTipAsync(tip, "mute", "You won't see tips like this again")));

		if (watch != null)
			AttentionSlot.Children.Add(WatchParts.ListCard(watch, MuteAsync));

		AttentionSlot.IsVisible = AttentionSlot.Children.Count > 0;
	}

	private async Task AnswerTipAsync(TipResponse tip, string answer, string done)
	{
		try
		{
			var queued = await _changes.SendAsync(HttpMethod.Post, $"tips/{Uri.EscapeDataString(tip.Kind)}/{answer}", null,
				$"Tip: {tip.Title}", ReviewRoutes.Group);

			PlanParts.Saved(queued, done);
			DrawAttention(null, _model.Data?.Watch);
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync("Not saved", ex.Message, "OK");
		}
	}

	private async Task MuteAsync(WatchItemResponse item)
	{
		try
		{
			var result = await _changes.SendAsync<WatchListResponse>(HttpMethod.Post, $"watch/{Uri.EscapeDataString(item.Rule)}/mute", null,
				$"Muting: {item.Title}", ReviewRoutes.Group);

			PlanParts.Saved(result.Queued, "Muted. Switch it back on in Watch settings.");

			var current = _model.Data?.Watch;
			var shown = result.Value
				?? (current == null ? null : current with { Items = current.Items.Where(i => i.Rule != item.Rule).ToList(), Muted = current.Muted + 1 });

			DrawAttention(null, shown);
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync("Not muted", ex.Message, "OK");
		}
	}
}
