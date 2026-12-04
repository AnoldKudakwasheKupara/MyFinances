using Microsoft.Maui.Controls.Shapes;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>A new category or changes to one: name, kind and an icon from the website's set.</summary>
public sealed class CategoryFormPage : ContentPage, IQueryAttributable
{
	private static readonly CategoryKind[] Kinds = [CategoryKind.Expense, CategoryKind.Income];

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;

	private readonly Entry _name = new() { Placeholder = "e.g. Groceries" };
	private readonly Picker _kind = new() { Title = "Kind" };
	private readonly Picker _group = new() { Title = "Group" };
	private readonly VerticalStackLayout _groupField;
	private readonly Switch _habit = new();
	private readonly Entry _limit = new() { Keyboard = Keyboard.Numeric, Placeholder = "Optional" };
	private readonly Label _limitError = Parts.ErrorLabel();
	private readonly VerticalStackLayout _habitField;
	private readonly VerticalStackLayout _limitField;
	private readonly FlexLayout _icons = new() { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, Margin = new Thickness(0, 4, 0, 0) };
	private readonly Dictionary<string, Border> _tiles = new();
	private readonly Label _nameError = Parts.ErrorLabel();
	private readonly Notice _notice = new();
	private readonly Button _save = new() { Text = "Add category" };

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;
	private int? _id;
	private string _icon = "tag";

	public CategoryFormPage(ApiClient api, DataStore data, Changes changes)
	{
		_api = api;
		_data = data;
		_changes = changes;

		Title = "New category";

		foreach (var k in Kinds)
			_kind.Items.Add(k.ToString());

		_kind.SelectedIndex = 0;
		_kind.SelectedIndexChanged += (_, _) =>
		{
			PaintIcons();
			_groupField!.IsVisible = Kinds[Math.Max(0, _kind.SelectedIndex)] == CategoryKind.Expense;
			_habitField!.IsVisible = _groupField.IsVisible;
			_limitField!.IsVisible = _groupField.IsVisible && _habit.IsToggled;
		};

		// First: worked out from the name. Then the groups in order.
		_group.Items.Add("Work it out from the name");

		foreach (var g in CategoryGroups.All)
			_group.Items.Add(CategoryGroups.Text(g));

		_group.SelectedIndex = 0;
		_groupField = Parts.Field("Group", _group, "Where it counts in reports: Needs, Family support, Giving and so on.");

		// A habit: kept in view on the home screen, with a monthly limit if wanted.
		_habitField = new VerticalStackLayout
		{
			Margin = new Thickness(0, 10, 0, 0),
			Children =
			{
				new Grid
				{
					ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
					Children =
					{
						new Label { Text = "A habit", Style = Parts.Style("FieldLabel"), VerticalOptions = LayoutOptions.Center },
						_habit.Column(1)
					}
				},
				new Label { Text = "Alcohol, betting, takeaways… kept in view on the home screen and in the habit spending report.", Style = Parts.Style("Muted") }
			}
		};
		_limitField = Parts.Field("Monthly limit", _limit, "In your reporting currency. Leave it empty for no limit.", _limitError);
		_limitField.IsVisible = false;
		_habit.Toggled += (_, _) => _limitField.IsVisible = _habit.IsToggled && _groupField.IsVisible;

		foreach (var (name, glyph) in CategoryIcons.All)
		{
			var label = new Label
			{
				Text = glyph,
				FontFamily = "FA",
				FontSize = 15,
				HorizontalOptions = LayoutOptions.Center,
				VerticalOptions = LayoutOptions.Center
			};

			var tile = new Border
			{
				WidthRequest = 48,
				HeightRequest = 48,
				Margin = new Thickness(0, 0, 4, 4),
				StrokeShape = new RoundRectangle { CornerRadius = 8 },
				Content = label
			};

			SemanticProperties.SetDescription(tile, $"{name.Replace('-', ' ')} icon");
			tile.OnTap(() =>
			{
				_icon = name;
				PaintIcons();
				return Task.CompletedTask;
			});

			_tiles[name] = tile;
			_icons.Children.Add(tile);
		}

		PaintIcons();

		_save.Clicked += async (_, _) => await SaveAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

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
								Parts.Field("Name", _name, error: _nameError),
								Parts.Field("Kind", _kind),
								_groupField,
								_habitField,
								_limitField,
								new Label { Text = "Icon", Style = Parts.Style("FieldLabel") },
								_icons
							}
						}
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

	/// <summary>The chosen icon in the kind's colour, the rest plain.</summary>
	private void PaintIcons()
	{
		var ink = CategoryIcons.Ink(Kinds[Math.Max(0, _kind.SelectedIndex)]);

		foreach (var (name, tile) in _tiles)
		{
			var chosen = name == _icon;
			var label = (Label)tile.Content!;

			tile.StrokeThickness = chosen ? 2 : 1;

			if (chosen)
			{
				tile.SetAppThemeColor(Border.StrokeProperty, ink, ink);
				label.TextColor = ink;
				tile.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#E6F2EF"), Color.FromArgb("#17302B"));
			}
			else
			{
				tile.SetAppThemeColor(Border.StrokeProperty, Color.FromArgb("#E7E3DB"), Color.FromArgb("#2C3337"));
				tile.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FFFFFF"), Color.FromArgb("#1A1F22"));
				label.TextColor = Palette.Muted;
			}
		}
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		_query = new Dictionary<string, object>(query);
		query.Clear();
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (_started)
			return;

		_started = true;

		if (_query.TryGetValue("id", out var id))
			await LoadAsync(int.Parse(id.ToString()!));
	}

	private async Task LoadAsync(int id)
	{
		_id = id;
		Title = "Edit category";
		_save.Text = "Save";

		var loaded = await _data.LoadAsync($"category-{id}", () => _api.GetAsync<CategoryResponse>($"categories/{id}"));
		var c = loaded.Value;

		if (c == null && (await _data.CachedAsync<List<CategoryRowResponse>>(CategoriesPage.CacheKey))?.FirstOrDefault(r => r.Id == id) is { } row)
			c = new CategoryResponse(row.Id, row.Name, row.Kind, row.Icon, row.IsActive, row.Group, row.IsHabit, row.MonthlyLimit);

		_notice.Show(loaded.Problem);

		if (c == null)
		{
			_save.IsEnabled = false;
			return;
		}

		_name.Text = c.Name;
		_kind.SelectedIndex = Array.IndexOf(Kinds, c.Kind);
		_icon = c.Icon;
		_group.SelectedIndex = c.Group is { } g ? CategoryGroups.All.ToList().IndexOf(g) + 1 : 0;
		_habit.IsToggled = c.IsHabit;
		_limit.Text = c.MonthlyLimit is { } limit ? Parts.AmountText(limit) : null;
		PaintIcons();
	}

	private async Task SaveAsync()
	{
		var name = _name.Text?.Trim() ?? string.Empty;

		_nameError.Show(name.Length == 0 ? "The Name field is required."
			: name.Length > 60 ? "Keep the name to 60 characters." : null);

		decimal limit = 0;
		var hasLimit = _habit.IsToggled && !string.IsNullOrWhiteSpace(_limit.Text);

		_limitError.Show(hasLimit && (!Parts.TryAmount(_limit.Text, out limit) || limit < 0) ? "Enter a limit of zero or more, or leave it empty." : null);

		if (_nameError.IsVisible || _limitError.IsVisible)
			return;

		var request = new CategoryRequest
		{
			Name = name,
			Kind = Kinds[Math.Max(0, _kind.SelectedIndex)],
			Icon = _icon,
			Group = _group.SelectedIndex > 0 ? CategoryGroups.All[_group.SelectedIndex - 1] : null,
			IsHabit = _habit.IsToggled,
			MonthlyLimit = hasLimit ? limit : null
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			var result = _id == null
				? await _changes.SendAsync<CategoryResponse>(HttpMethod.Post, "categories", request, $"New category: {name}", CategoriesPage.Group)
				: await _changes.SendAsync<CategoryResponse>(HttpMethod.Put, $"categories/{_id}", request, $"Changes to {name}", CategoriesPage.Group);

			PlanParts.Saved(result.Queued, "Category saved");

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
}
