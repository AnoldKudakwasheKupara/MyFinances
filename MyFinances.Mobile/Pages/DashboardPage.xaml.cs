using System.ComponentModel;
using MyFinances.Mobile.Controls;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

public partial class DashboardPage : ContentPage
{
	private readonly DashboardViewModel _model;
	private readonly FlowsChart _chart = new();
	private readonly Updater _updater;
	private bool _loaded;

	public DashboardPage(DashboardViewModel model, Updater updater, SyncService sync)
	{
		InitializeComponent();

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
	}
}
