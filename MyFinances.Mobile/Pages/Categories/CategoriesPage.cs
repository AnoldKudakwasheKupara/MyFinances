using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The website's category icons (Bootstrap Icons names, as stored)
/// drawn with the Font Awesome glyph closest to each. The order is the
/// website's icon picker's.
/// </summary>
public static class CategoryIcons
{
	public static readonly IReadOnlyList<(string Name, string Glyph)> All =
	[
		("tag", ""), ("briefcase", ""), ("shop", ""), ("laptop", ""),
		("graph-up-arrow", ""), ("percent", "%"), ("gift", ""), ("plus-circle", ""),
		("basket", ""), ("cart", ""), ("fuel-pump", ""), ("bus-front", ""),
		("car-front", ""), ("house-door", ""), ("lightning-charge", ""), ("droplet", ""),
		("wifi", ""), ("phone", ""), ("bag", ""), ("film", ""),
		("controller", ""), ("music-note", ""), ("mortarboard", ""), ("book", ""),
		("heart-pulse", ""), ("capsule", ""), ("people", ""), ("heart", ""),
		("shield-check", ""), ("bank", ""), ("arrow-repeat", ""), ("cup-hot", ""),
		("airplane", ""), ("scissors", ""), ("tools", ""), ("paw", ""),
		("three-dots", "")
	];

	private static readonly Dictionary<string, string> Glyphs = All.ToDictionary(i => i.Name, i => i.Glyph);

	/// <summary>The glyph for a stored icon name; a tag for anything unknown.</summary>
	public static string Glyph(string? name) =>
		name != null && Glyphs.TryGetValue(name, out var glyph) ? glyph : "";

	public static Color Ink(CategoryKind kind) => kind == CategoryKind.Income ? Palette.Income : Palette.Bright;
}

/// <summary>
/// Income and expense categories, kept apart as on the website. One in
/// use can be deactivated: its history stays, new entries cannot pick it.
/// </summary>
public sealed class CategoriesPage : ContentPage
{
	public const string Group = "categories";

	/// <summary>Not "categories": the transaction screens keep the plain list under that key.</summary>
	public const string CacheKey = "categories-manage";

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _pending = new() { Spacing = 10, IsVisible = false };
	private readonly VerticalStackLayout _lists = new() { Spacing = 14 };
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly Action _onSent;
	private readonly Action _onChanged;
	private bool _drawn;

	public CategoriesPage(ApiClient api, DataStore data, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;

		Title = "Categories";
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Income and expense categories are kept apart, so spending can never be filed as income. " +
			"A category in use can be deactivated: its history stays, but new transactions cannot pick it. Tap a category to change it.");

		Content = Kit.WithFab(HoldingsParts.Refresher(new VerticalStackLayout
		{
			Padding = PlanParts.FabPadding,
			Spacing = 14,
			Children =
			{
				_notice,
				_pending,
				_busy,
				_lists
			}
		}, ReloadAsync), () => Shell.Current.GoToAsync(HoldingsRoutes.CategoryForm), "Add category");

		_onSent = HoldingsParts.OnMain(LoadAsync);
		_onChanged = HoldingsParts.OnMain(() => _changes.ShowWaitingAsync(_pending, Group));
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_sync.Sent += _onSent;
		_sync.Changed += _onChanged;

		await _changes.ShowWaitingAsync(_pending, Group);

		// The last copy straight away; the grey rows only when there is none.
		if (!_drawn && await _data.CachedAsync<List<CategoryRowResponse>>(CacheKey) is { } cached)
		{
			_busy.IsVisible = false;
			Draw(cached);
		}

		await LoadAsync();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();

		_sync.Sent -= _onSent;
		_sync.Changed -= _onChanged;
	}

	private async Task ReloadAsync()
	{
		_sync.Kick();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(CacheKey, () => _api.GetAsync<List<CategoryRowResponse>>("categories/manage"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value != null)
			Draw(loaded.Value);
	}

	private void Draw(List<CategoryRowResponse> rows)
	{
		_drawn = true;
		_lists.Children.Clear();

		// The one-time check of the groups worked out from the names.
		var guessed = rows.Count(r => r.Kind == CategoryKind.Expense && !r.GroupChosen);

		if (guessed > 0)
		{
			_lists.Children.Add(HoldingsParts.Alert(
				$"Check your spending groups. {guessed} {(guessed == 1 ? "category was" : "categories were")} put in a group from the name, " +
				"marked \"suggested\". Change any that are wrong, then confirm.",
				warning: false, ConfirmGroupsAsync, "The groups are right"));
		}

		foreach (var (title, kind) in new[] { ("Expense categories", CategoryKind.Expense), ("Income categories", CategoryKind.Income) })
		{
			var mine = rows.Where(r => r.Kind == kind).OrderBy(r => r.Group).ThenBy(r => r.Name).ToList();
			var body = new VerticalStackLayout();

			if (mine.Count == 0)
			{
				body.Children.Add(new Label
				{
					Text = "None yet. Add one with the + button.",
					Style = Parts.Style("Secondary"),
					Margin = new Thickness(16, 4, 16, 16)
				});
			}
			else
			{
				HoldingsParts.AddRows(body, mine.Select(c => (View)Row(c)));
			}

			_lists.Children.Add(HoldingsParts.Panel(HoldingsParts.Tags, title, $"{mine.Count(r => r.IsActive)} active", body));
		}
	}

	private Grid Row(CategoryRowResponse c)
	{
		var sub = new HorizontalStackLayout { Spacing = 6 };
		var group = c.Group is { } g ? CategoryGroups.Text(g) + (c.GroupChosen ? "" : " (suggested)") + " · " : "";
		sub.Children.Add(new Label
		{
			Text = group + (c.TransactionCount == 0 ? "Not used yet" : $"{c.TransactionCount} transaction(s)"),
			Style = Parts.Style("Muted"),
			VerticalOptions = LayoutOptions.Center
		});

		if (c.IsHabit)
			sub.Children.Add(Parts.Pill("Habit", Palette.Warning, ("#FEF3C7", "#3A2E12")));

		if (!c.IsActive)
			sub.Children.Add(Parts.Pill("Deactivated", Palette.Muted, ("#F1F5F9", "#1E2427")));

		var main = new VerticalStackLayout
		{
			Spacing = 2,
			VerticalOptions = LayoutOptions.Center,
			Children = { new Label { Text = c.Name, Style = Parts.Style("RowTitle") }, sub }
		};

		var row = new Grid
		{
			Padding = new Thickness(16, 12),
			Opacity = c.IsActive ? 1 : 0.7,
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 12,
			Children =
			{
				Parts.IconTile(CategoryIcons.Glyph(c.Icon), CategoryIcons.Ink(c.Kind), 34),
				main.Column(1),
				new Label { Text = Icons.ChevronRight, Style = Parts.Style("Icon"), FontSize = 12, TextColor = Palette.Muted, VerticalOptions = LayoutOptions.Center }.Column(2)
			}
		};

		row.OnTap(() => ActAsync(c));
		SemanticProperties.SetDescription(row, $"{c.Name}{(c.IsActive ? "" : ", deactivated")}. Tap to edit, deactivate or delete.");
		return row;
	}

	/// <summary>The row's buttons on the website: edit, (de)activate, and delete while unused.</summary>
	private async Task ActAsync(CategoryRowResponse c)
	{
		const string edit = "Edit";
		const string delete = "Delete";
		var toggle = c.IsActive ? "Deactivate" : "Activate";

		var choices = c.TransactionCount == 0 ? new[] { edit, toggle, delete } : new[] { edit, toggle };
		var choice = await DisplayActionSheetAsync(c.Name, "Cancel", null, choices);

		try
		{
			if (choice == edit)
			{
				await Shell.Current.GoToAsync($"{HoldingsRoutes.CategoryForm}?id={c.Id}");
			}
			else if (choice == toggle)
			{
				var result = await _changes.SendAsync<CategoryResponse>(HttpMethod.Post,
					$"categories/{c.Id}/active?active={(!c.IsActive).ToString().ToLowerInvariant()}", null,
					$"{toggle} {c.Name}", Group);

				PlanParts.Saved(result.Queued, $"{c.Name} {(c.IsActive ? "deactivated" : "activated")}");
				await AfterAsync(result.Queued);
			}
			else if (choice == delete)
			{
				if (!await DisplayAlertAsync($"Delete the {c.Name} category?", "This cannot be undone.", "Delete", "Cancel"))
					return;

				var queued = await _changes.SendAsync(HttpMethod.Delete, $"categories/{c.Id}", null, $"Deleting the {c.Name} category", Group);

				PlanParts.Saved(queued, "Category deleted");
				await AfterAsync(queued);
			}
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync("Not changed", ex.Message, "OK");
		}
	}

	private async Task ConfirmGroupsAsync()
	{
		try
		{
			var queued = await _changes.SendAsync(HttpMethod.Post, "categories/groups/confirm", null, "Confirming the spending groups", Group);

			PlanParts.Saved(queued, "Groups confirmed");
			await AfterAsync(queued);
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync("Not changed", ex.Message, "OK");
		}
	}

	private async Task AfterAsync(bool queued)
	{
		if (queued)
			await _changes.ShowWaitingAsync(_pending, Group);
		else
			await LoadAsync();
	}
}
