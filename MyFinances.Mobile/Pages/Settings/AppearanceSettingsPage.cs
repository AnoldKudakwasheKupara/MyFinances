using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>Light, dark or the phone's own setting. Changes the moment it is tapped.</summary>
public sealed class AppearanceSettingsPage : SettingsFormPage
{
	private static readonly ThemePreference[] Themes = [ThemePreference.Light, ThemePreference.Dark, ThemePreference.System];

	private readonly Dictionary<ThemePreference, Label> _ticks = [];

	public AppearanceSettingsPage(ApiClient api, DataStore data, Session session, Changes changes, SyncService sync, Cache cache)
		: base(api, data, session, changes, sync, cache, "Appearance")
	{
		Kit.AddInfo(this, "The theme is the website's setting too, so the website follows what you pick here.");

		Build(SettingsParts.Group("Theme", Themes.Select(Choice).ToArray()));
	}

	public static string Name(ThemePreference theme) => theme switch
	{
		ThemePreference.Dark => "Dark",
		ThemePreference.System => "Follow the phone",
		_ => "Light"
	};

	private View Choice(ThemePreference theme)
	{
		var tick = new Label
		{
			Text = "",
			FontFamily = "FA",
			FontSize = 16,
			TextColor = Palette.Bright,
			VerticalOptions = LayoutOptions.Center,
			IsVisible = false
		};
		_ticks[theme] = tick;

		var icon = theme switch
		{
			ThemePreference.Dark => "",
			ThemePreference.System => Icons.Phone,
			_ => ""
		};

		var row = new Grid
		{
			MinimumHeightRequest = 56,
			Padding = new Thickness(0, 10),
			ColumnSpacing = 12,
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			Children =
			{
				Parts.IconTile(icon, size: 36),
				new Label { Text = Name(theme), Style = Parts.Style("RowTitle"), VerticalOptions = LayoutOptions.Center }.Column(1),
				tick.Column(2)
			}
		};

		SemanticProperties.SetDescription(row, Name(theme));
		return row.OnTap(() => PickAsync(theme));
	}

	protected override void Fill(SettingsResponse s)
	{
		foreach (var (theme, tick) in _ticks)
			tick.IsVisible = theme == s.Theme;

		((App)Application.Current!).ApplyTheme(s.Theme);
	}

	private async Task PickAsync(ThemePreference theme)
	{
		if (Current == null || theme == Current.Theme)
			return;

		// At once, before the website hears of it; put back if it says no.
		foreach (var (t, tick) in _ticks)
			tick.IsVisible = t == theme;

		((App)Application.Current!).ApplyTheme(theme);

		await SaveAsync(r => r.Theme = theme);
	}
}
