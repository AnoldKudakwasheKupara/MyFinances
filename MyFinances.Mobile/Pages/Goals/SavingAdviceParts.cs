using System.Globalization;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Saving advice on the Save view (4.20), as the website shows it: the
/// saving rate against a starting point and aim for the person's
/// situation, "What if I saved more?" and the suggested split of extra
/// money. All figures come from the server; nothing is worked out here.
/// </summary>
public static class SavingAdviceParts
{
	/// <summary>The benchmark meter: the rate as a bar, the starting point and aim as marks.</summary>
	public static Border AdviceCard(SavingAdvice advice)
	{
		var sit = advice.Situation;
		var stack = new VerticalStackLayout
		{
			Spacing = 8,
			Children =
			{
				new Label { Text = "How your saving compares", Style = Parts.Style("PanelTitle") },
				PlanParts.Detail(sit.Name)
			}
		};

		if (sit.StartPercent is { } start && sit.AimPercent is { } aim)
		{
			var scale = Math.Max(30m, Math.Max(aim * 1.5m, advice.Rate ?? 0));
			double At(decimal v) => (double)(Math.Clamp(v, 0, scale) / scale);

			var bench = new AbsoluteLayout { HeightRequest = 22 };
			var meter = PlanParts.Meter((decimal)At(advice.Rate ?? 0) * 100, Palette.Bright, 10);
			AbsoluteLayout.SetLayoutBounds(meter, new Rect(0, 6, 1, 10));
			AbsoluteLayout.SetLayoutFlags(meter, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.WidthProportional);
			bench.Children.Add(meter);

			var labels = new AbsoluteLayout { HeightRequest = 18 };

			foreach (var (value, text) in new[] { (start, $"Start {start:0.#}%"), (aim, $"Aim {aim:0.#}%") })
			{
				var mark = new BoxView { WidthRequest = 2, Color = Palette.Head };
				AbsoluteLayout.SetLayoutBounds(mark, new Rect(At(value), 0, 2, 22));
				AbsoluteLayout.SetLayoutFlags(mark, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.XProportional);
				bench.Children.Add(mark);

				var label = new Label { Text = text, FontFamily = "MontserratBold", FontSize = 11, TextColor = Palette.Muted };
				AbsoluteLayout.SetLayoutBounds(label, new Rect(At(value), 0, -1, -1));
				AbsoluteLayout.SetLayoutFlags(label, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.XProportional);
				labels.Children.Add(label);
			}

			SemanticProperties.SetDescription(bench,
				$"Saving rate {(advice.Rate is { } r ? r.ToString("0.#") + "%" : "not known")} against a starting point of {sit.Start} and an aim of {sit.Aim}");
			stack.Children.Add(bench);
			stack.Children.Add(labels);
		}

		stack.Children.Add(PlanParts.Detail(Amounts.Text(advice.Text)));
		stack.Children.Add(PlanParts.Muted($"Emergency fund: {sit.EmergencyFund}. {sit.Note}"));
		stack.Children.Add(PlanParts.Muted(Amounts.Text(advice.Guidance)));

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	/// <summary>
	/// "What if I saved more?": a slider that asks the server for the
	/// effect on each goal's plan date. Nothing changes until Apply.
	/// </summary>
	public static Border WhatIfCard(Currency currency, ApiClient api, Func<decimal, Task> apply)
	{
		var step = currency == Currency.ZWG ? 50 : 5;
		var amount = new Label { Text = Amounts.Format(0, currency), FontFamily = "MontserratBold", FontSize = 15 };
		var slider = new Slider { Minimum = 0, Maximum = step * 40, Value = 0, MinimumHeightRequest = 44 };
		slider.SetAppThemeColor(Slider.MinimumTrackColorProperty, Color.FromArgb("#10675D"), Color.FromArgb("#4FC3B0"));
		SemanticProperties.SetDescription(slider, "How much more to save each month");

		var effect = new VerticalStackLayout { Spacing = 6 };
		effect.Children.Add(PlanParts.Muted("Move the slider to see when each goal would be reached. Nothing changes until you apply it."));

		var applyButton = new Button { Text = "Apply from next cycle", IsVisible = false };
		decimal chosen = 0;
		var asked = 0;

		applyButton.Clicked += async (_, _) =>
		{
			if (chosen > 0)
				await apply(chosen);
		};

		slider.ValueChanged += async (_, e) =>
		{
			var value = Math.Round((decimal)e.NewValue / step) * step;
			chosen = value;
			amount.Text = Amounts.Format(value, currency);
			var mine = ++asked;

			// Wait for the finger to settle before asking.
			await Task.Delay(300);

			if (mine != asked)
				return;

			try
			{
				var r = await api.GetAsync<WhatIfResponse>($"savings/what-if?extra={value.ToString(CultureInfo.InvariantCulture)}");

				if (mine == asked)
				{
					Show(effect, r);
					applyButton.IsVisible = r.Extra > 0 && r.Trims.Count > 0;
				}
			}
			catch (Exception ex) when (ex is OfflineException or ApiException)
			{
				effect.Children.Clear();
				effect.Children.Add(PlanParts.Muted(PlanParts.Problem(ex), Palette.Warning));
				applyButton.IsVisible = false;
			}
		};

		return new Border
		{
			Style = Parts.Style("Card"),
			Content = new VerticalStackLayout
			{
				Spacing = 8,
				Children =
				{
					new Label { Text = "What if I saved more?", Style = Parts.Style("PanelTitle") },
					new Grid
					{
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
						Children = { PlanParts.Detail("Save more each month"), amount.Column(1) }
					},
					slider,
					effect,
					applyButton,
					PlanParts.Muted($"Estimates from your plan. {Tips.Guidance}")
				}
			}
		};
	}

	private static void Show(VerticalStackLayout effect, WhatIfResponse r)
	{
		var c = r.Currency;
		effect.Children.Clear();
		effect.Children.Add(PlanParts.Detail(Amounts.Text(r.Text)));

		View Row(string key, string now, string? was, string change) => new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 8,
			Children =
			{
				new VerticalStackLayout
				{
					Children =
					{
						new Label { Text = key, FontFamily = "MontserratSemiBold", FontSize = 13 },
						PlanParts.Muted(was == null ? now : $"{now} (was {was})")
					}
				},
				new Label { Text = change, FontFamily = "MontserratBold", FontSize = 13, TextColor = Palette.Income, VerticalOptions = LayoutOptions.Center }.Column(1)
			}
		};

		if (r.NewSaving is { } saving)
			effect.Children.Add(Row("Saving", $"{Amounts.Format(saving, c)} a month",
				r.PlannedSaving is { } planned ? Amounts.Format(planned, c) : null,
				r.NewRate is { } rate ? $"{rate:0.#}%" : ""));

		foreach (var g in r.Goals)
			effect.Children.Add(Row(g.Name, g.NowText, g.WasText != g.NowText ? g.WasText : null,
				g.DaysSooner is > 0 and var days ? $"{days} days sooner" : ""));

		foreach (var t in r.Trims)
			effect.Children.Add(Row(t.Name, Amounts.Format(t.Planned - t.Trim, c), Amounts.Format(t.Planned, c), "−" + Amounts.Format(t.Trim, c)));
	}

	/// <summary>
	/// The suggested split of extra money, every part editable: a goal,
	/// the buffer, and what is left to spend (left unplaced).
	/// </summary>
	public static View SplitSection(ExtraIncomeOffer extra, Func<SplitRequest, Task> place)
	{
		var c = extra.Currency;
		var stack = new VerticalStackLayout
		{
			Spacing = 8,
			Children =
			{
				new Label { Text = "A suggested split", FontFamily = "MontserratBold", FontSize = 14 },
				PlanParts.Muted("A common rule of thumb: some to your first goal, some to the buffer, the rest to enjoy. Change any amount.")
			}
		};

		var entries = new List<(SplitPart Part, Entry Entry)>();

		foreach (var part in extra.Suggested ?? [])
		{
			if (part.Key == "spend")
			{
				stack.Children.Add(PlanParts.Detail($"{part.Name} ({part.Percent:0}%): {Amounts.Format(part.Amount, c)}, left unplaced"));
				continue;
			}

			var entry = new Entry { Keyboard = Keyboard.Numeric, Text = Parts.AmountText(part.Amount) };
			entries.Add((part, entry));
			stack.Children.Add(Parts.Field($"{part.Name} ({part.Percent:0}%)", entry));
		}

		var error = Parts.ErrorLabel();
		var button = new Button { Text = "Place the split" };

		button.Clicked += async (_, _) =>
		{
			var request = new SplitRequest();

			foreach (var (part, entry) in entries)
			{
				if (string.IsNullOrWhiteSpace(entry.Text))
					continue;

				if (!Parts.TryAmount(entry.Text, out var value) || value < 0)
				{
					error.Show("Enter amounts of zero or more.");
					return;
				}

				request.Parts.Add(new SplitPartRequest { GoalId = part.GoalId, Buffer = part.GoalId == null, Amount = value });
			}

			if (request.Parts.Sum(p => p.Amount) > extra.Available)
			{
				error.Show($"That is more than the {Amounts.Format(extra.Available, c)} still to place.");
				return;
			}

			error.Show(null);
			await place(request);
		};

		stack.Children.Add(error);
		stack.Children.Add(button);
		stack.Children.Add(PlanParts.Muted(Tips.Guidance));
		stack.Children.Add(new Label { Text = "Or place one amount", FontFamily = "MontserratBold", FontSize = 14, Margin = new Thickness(0, 6, 0, 0) });

		return stack;
	}
}
