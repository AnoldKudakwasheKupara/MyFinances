using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The rows settings screens are made of, drawn the way phones draw
/// their own settings: what it is on the left, what it is set to on the
/// right, the whole row tappable. Grouped under a small heading in a card.
/// </summary>
public static class SettingsParts
{
	/// <summary>A small heading and a card holding rows, with thin lines between them.</summary>
	public static VerticalStackLayout Group(string? title, params View[] rows)
	{
		var list = new VerticalStackLayout();

		for (var i = 0; i < rows.Length; i++)
		{
			if (i > 0)
				list.Children.Add(Rule());

			list.Children.Add(rows[i]);
		}

		var group = new VerticalStackLayout { Spacing = 8 };

		if (!string.IsNullOrEmpty(title))
			group.Children.Add(new Label { Text = title.ToUpperInvariant(), Style = Parts.Style("Eyebrow"), FontSize = 11, Margin = new Thickness(4, 0) });

		group.Children.Add(new Border { Style = Parts.Style("Card"), Padding = new Thickness(14, 2), Content = list });
		return group;
	}

	/// <summary>A line of explanation under a group.</summary>
	public static Label Hint(string text) =>
		new() { Text = text, Style = Parts.Style("Muted"), FontSize = 12, Margin = new Thickness(4, -2, 4, 0) };

	/// <summary>The screen's frame: a padded column in a scroll view.</summary>
	public static ScrollView Screen(params View[] children)
	{
		var column = new VerticalStackLayout { Padding = new Thickness(16, 16, 16, 40), Spacing = 18 };

		foreach (var child in children)
			column.Children.Add(child);

		return new ScrollView { Content = column };
	}

	private static BoxView Rule() =>
		new BoxView { HeightRequest = 1 }.Let(b =>
			b.SetAppThemeColor(BoxView.ColorProperty, Color.FromArgb("#EFEBE4"), Color.FromArgb("#262C30")));

	internal static Label Chevron() =>
		new() { Text = Icons.ChevronRight, FontFamily = "FA", FontSize = 12, TextColor = Palette.Muted, VerticalOptions = LayoutOptions.Center };

	/// <summary>
	/// Lets a person pick one of a few things from Android's own list.
	/// The current choice is ticked. Returns its index, or -1 when they
	/// backed out.
	/// </summary>
	public static async Task<int> ChooseAsync(Page page, string title, IReadOnlyList<string> options, int current)
	{
		var shown = options.Select((o, i) => i == current ? "✓  " + o : o).ToArray();
		var picked = await page.DisplayActionSheetAsync(title, "Cancel", null, shown);

		return picked == null ? -1 : Array.IndexOf(shown, picked);
	}
}

/// <summary>
/// A settings row: an optional icon, the setting's name (and a line
/// under it), its current value on the right, and a chevron when tapping
/// it opens something. Rows without an action are read-only.
/// </summary>
public sealed class SettingRow : Grid
{
	private readonly Label _title = new() { LineBreakMode = LineBreakMode.TailTruncation };
	private readonly Label _detail = new() { FontSize = 12, IsVisible = false };
	private readonly Label _value = new()
	{
		FontSize = 14,
		HorizontalTextAlignment = TextAlignment.End,
		VerticalOptions = LayoutOptions.Center,
		LineBreakMode = LineBreakMode.TailTruncation,
		MaximumWidthRequest = 170
	};
	private bool _busy;

	/// <param name="oneLine">Cut the line under the name to one line, as a menu's summary.</param>
	public SettingRow(string title, Func<Task>? open = null, string? icon = null, string? detail = null, Color? ink = null, bool oneLine = false)
	{
		MinimumHeightRequest = 56;
		Padding = new Thickness(0, 10);
		ColumnSpacing = 12;

		_title.Style = Parts.Style("RowTitle");
		_detail.Style = Parts.Style("Muted");

		if (oneLine)
		{
			_detail.MaxLines = 1;
			_detail.LineBreakMode = LineBreakMode.TailTruncation;
		}

		_value.Style = Parts.Style("Muted");
		_title.Text = title;
		Detail = detail;

		if (ink != null)
			_title.TextColor = ink;

		// Only the columns this row uses, so no gap is left where there is no icon.
		void Add(View view, GridLength width)
		{
			ColumnDefinitions.Add(new ColumnDefinition(width));
			Children.Add(view.Column(ColumnDefinitions.Count - 1));
		}

		if (icon != null)
			Add(Parts.IconTile(icon, ink, 36), GridLength.Auto);

		Add(new VerticalStackLayout
		{
			Spacing = 2,
			VerticalOptions = LayoutOptions.Center,
			Children = { _title, _detail }
		}, GridLength.Star);

		Add(_value, GridLength.Auto);

		if (open != null)
		{
			Add(SettingsParts.Chevron(), GridLength.Auto);

			// One tap at a time: a second tap while a list is open does nothing.
			this.OnTap(async () =>
			{
				if (_busy)
					return;

				_busy = true;

				try
				{
					await open();
				}
				finally
				{
					_busy = false;
				}
			});
		}

		Describe();
	}

	/// <summary>What it is set to, on the right.</summary>
	public string? Value
	{
		get => _value.Text;
		set
		{
			_value.Text = value;
			Describe();
		}
	}

	/// <summary>The line under the name.</summary>
	public string? Detail
	{
		get => _detail.Text;
		set
		{
			_detail.Text = value;
			_detail.IsVisible = !string.IsNullOrEmpty(value);
			Describe();
		}
	}

	private void Describe() =>
		SemanticProperties.SetDescription(this, string.Join(". ", new[] { _title.Text, _value.Text, _detail.Text }.Where(t => !string.IsNullOrEmpty(t))));
}

/// <summary>A settings row with an on/off switch on the right.</summary>
public sealed class SwitchRow : Grid
{
	private readonly Label _detail = new() { FontSize = 12, IsVisible = false };

	public Switch Switch { get; } = new() { VerticalOptions = LayoutOptions.Center };

	public SwitchRow(string title, string? detail = null, string? icon = null)
	{
		MinimumHeightRequest = 56;
		Padding = new Thickness(0, 8);
		ColumnSpacing = 12;

		_detail.Style = Parts.Style("Muted");
		Detail = detail;

		var column = 0;

		if (icon != null)
		{
			ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
			Children.Add(Parts.IconTile(icon, size: 36));
			column = 1;
		}

		ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

		Children.Add(new VerticalStackLayout
		{
			Spacing = 2,
			VerticalOptions = LayoutOptions.Center,
			Children = { new Label { Text = title, Style = Parts.Style("RowTitle") }, _detail }
		}.Column(column));

		Children.Add(Switch.Column(column + 1));
		SemanticProperties.SetDescription(Switch, title);

		// The whole row flips the switch, not only the small thumb.
		this.OnTap(() =>
		{
			if (Switch.IsEnabled)
				Switch.IsToggled = !Switch.IsToggled;

			return Task.CompletedTask;
		});
	}

	public string? Detail
	{
		get => _detail.Text;
		set
		{
			_detail.Text = value;
			_detail.IsVisible = !string.IsNullOrEmpty(value);
		}
	}

	/// <summary>Sets the switch without running what happens when the person flips it.</summary>
	public void Set(bool on, EventHandler<ToggledEventArgs> handler)
	{
		Switch.Toggled -= handler;
		Switch.IsToggled = on;
		Switch.Toggled += handler;
	}
}
