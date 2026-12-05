using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>Routes, outbox group, cache keys and shared pieces for the Projects screens.</summary>
public static class ProjectsRoutes
{
	public const string Projects = "projects";
	public const string Project = "project";
	public const string ProjectForm = "project-form";

	/// <summary>Where new projects and their changes wait to be sent.</summary>
	public const string Group = "projects";

	/// <summary>Every project, as the list and the pickers use it.</summary>
	public const string ListKey = "projects";

	/// <summary>Active projects, for the quick-add chips.</summary>
	public const string ActiveKey = "projects-active";

	public static string CacheKeyOf(int id) => $"project-{id}";

	// Font Awesome Free solid.
	public const string Hammer = "";

	public static string Words(ProjectStatus status) => status.ToString();

	public static Color Ink(ProjectStatus status) => status switch
	{
		ProjectStatus.Active => Palette.Income,
		ProjectStatus.Paused => Palette.Warning,
		ProjectStatus.Planning => Palette.Transfer,
		_ => Palette.Muted
	};

	public static (string Light, string Dark) Tint(ProjectStatus status) => status switch
	{
		ProjectStatus.Active => ("#E3F4EC", "#15302A"),
		ProjectStatus.Paused => ("#FFF4E0", "#3A2E1A"),
		ProjectStatus.Planning => ("#EEF4FC", "#18222F"),
		_ => ("#F1EFEA", "#262C30")
	};

	/// <summary>Spent against budget: a meter that turns red past the budget, with the word.</summary>
	public static View Meter(ProjectResponse p)
	{
		var c = p.Currency;
		var over = p.Budget > 0 && p.Left < 0;
		var stack = new VerticalStackLayout { Spacing = 4 };

		if (p.Budget > 0)
		{
			stack.Children.Add(PlanParts.Meter(Math.Min(100, p.Percent ?? 0), over ? Palette.Expense : Palette.Income, 6));
			stack.Children.Add(new Grid
			{
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
				Children =
				{
					PlanParts.Detail($"{Amounts.Format(p.Spent, c)} of {Amounts.Format(p.Budget, c)}"),
					PlanParts.Detail(over ? $"{Amounts.Format(-p.Left, c)} over" : $"{Amounts.Format(p.Left, c)} left", over ? Palette.Expense : null).Column(1)
				}
			});
		}
		else
		{
			stack.Children.Add(PlanParts.Detail($"{Amounts.Format(p.Spent, c)} spent · no budget set"));
		}

		return stack;
	}

	/// <summary>One project as a list row: name, status, meter, and a business's result.</summary>
	public static View Row(ProjectResponse p, Func<Task> open)
	{
		var sub = Words(p.Status)
			+ (p.Kind == ProjectKind.Business ? " · business" : "")
			+ (p.HoldingName != null ? " · builds " + p.HoldingName : "")
			+ (p.ItemCount > 0 ? $" · {p.ItemsDone} of {p.ItemCount} items bought" : "");

		var head = new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 8,
			Children =
			{
				new VerticalStackLayout
				{
					Spacing = 2,
					Children =
					{
						new Label { Text = p.Name, Style = Parts.Style("RowTitle"), LineBreakMode = LineBreakMode.TailTruncation },
						new Label { Text = sub, Style = Parts.Style("Muted") }
					}
				}
			}
		};

		if (p.Result is { } result)
		{
			head.Children.Add(new Label
			{
				Text = (result >= 0 ? "+" : "−") + Amounts.Format(Math.Abs(result), p.Currency),
				Style = Parts.Style("Amount"),
				TextColor = result < 0 ? Palette.Expense : Palette.Income,
				VerticalOptions = LayoutOptions.Center
			}.Column(1));
		}

		var row = new VerticalStackLayout
		{
			Padding = new Thickness(16, 12),
			Spacing = 8,
			Opacity = p.Status == ProjectStatus.Done ? 0.75 : 1,
			Children = { head, Meter(p) }
		};

		SemanticProperties.SetDescription(row, $"{p.Name}, {sub}");
		return row.OnTap(open);
	}
}

/// <summary>
/// Projects, as the website's Projects page under Plan, Invest: each
/// with its budget, what is spent and left, and a business's result.
/// </summary>
public sealed class ProjectsPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _pending = new() { Spacing = 10, IsVisible = false };
	private readonly VerticalStackLayout _list = new() { Spacing = 14 };
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly Action _onSent;
	private readonly Action _onChanged;

	public ProjectsPage(ApiClient api, DataStore data, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;

		Title = "Projects";
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Something with its own budget: building, a wedding, a small business. Tag spending to it in quick add, " +
			"and it shows what is spent, what is left and what is still to buy. A project that builds an asset adds its spending to that asset's cost.");

		Content = Kit.WithFab(HoldingsParts.Refresher(new VerticalStackLayout
		{
			Padding = PlanParts.FabPadding,
			Spacing = 14,
			Children = { _notice, _pending, _busy, _list }
		}, ReloadAsync), () => Shell.Current.GoToAsync(ProjectsRoutes.ProjectForm), "New project");

		_onSent = HoldingsParts.OnMain(LoadAsync);
		_onChanged = HoldingsParts.OnMain(() => _changes.ShowWaitingAsync(_pending, ProjectsRoutes.Group));
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_sync.Sent += _onSent;
		_sync.Changed += _onChanged;

		await _changes.ShowWaitingAsync(_pending, ProjectsRoutes.Group);

		if (await _data.CachedAsync<List<ProjectResponse>>(ProjectsRoutes.ListKey) is { } cached)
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
		var loaded = await _data.LoadAsync(ProjectsRoutes.ListKey, () => _api.GetAsync<List<ProjectResponse>>("projects"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value != null)
			Draw(loaded.Value);
	}

	private void Draw(List<ProjectResponse> projects)
	{
		_list.Children.Clear();

		if (projects.Count == 0)
		{
			_list.Children.Add(new Border
			{
				Style = Parts.Style("Card"),
				Padding = 0,
				Content = HoldingsParts.Empty(ProjectsRoutes.Hammer, "No projects yet",
					"Add one with a budget, then tag its spending. A business project also takes its sales, so it can show the result.")
			});
			return;
		}

		foreach (var group in projects.GroupBy(p => p.Status == ProjectStatus.Done).OrderBy(g => g.Key))
		{
			var rows = new VerticalStackLayout();
			HoldingsParts.AddRows(rows, group.Select(p => ProjectsRoutes.Row(p, () => Shell.Current.GoToAsync($"{ProjectsRoutes.Project}?id={p.Id}"))));

			_list.Children.Add(HoldingsParts.Panel(ProjectsRoutes.Hammer, group.Key ? "Done" : "Running and planned",
				group.Count() == 1 ? "1 project" : $"{group.Count()} projects", rows));
		}
	}
}
