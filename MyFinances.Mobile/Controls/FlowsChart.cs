using MyFinances.Mobile.Services;
using MyFinances.Contracts;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Controls;

/// <summary>
/// Income and expenses side by side for each month (or quarter or
/// year), as the website's dashboard chart: green for in, orange for
/// out, rounded tops, a few grid lines with short amounts.
/// </summary>
public sealed class FlowsChart : IDrawable
{
	public IReadOnlyList<SeriesPointResponse> Points { get; set; } = [];

	public MyFinances.Entities.Currency Currency { get; set; }

	public void Draw(ICanvas canvas, RectF rect)
	{
		if (Points.Count == 0)
			return;

		const float axis = 48;
		const float labels = 22;

		var plot = new RectF(rect.Left + axis, rect.Top + 6, rect.Width - axis, rect.Height - labels - 6);
		var max = Points.Max(p => Math.Max(p.Income, p.Expenses));
		var top = NiceCeiling(max);

		canvas.FontSize = 10;
		canvas.Font = new Microsoft.Maui.Graphics.Font("Montserrat");

		// Three grid lines with their amounts.
		for (var i = 0; i <= 3; i++)
		{
			var value = top * i / 3;
			var y = plot.Bottom - (float)(value / top) * plot.Height;

			canvas.StrokeColor = Palette.Grid;
			canvas.StrokeSize = 1;
			canvas.DrawLine(plot.Left, y, plot.Right, y);

			canvas.FontColor = Palette.Muted;
			canvas.DrawString(Amounts.Compact(value, Currency), rect.Left, y - 8, axis - 6, 16,
				HorizontalAlignment.Right, VerticalAlignment.Center);
		}

		var slot = plot.Width / Points.Count;
		var bar = Math.Min(22, slot * 0.32f);

		for (var i = 0; i < Points.Count; i++)
		{
			var p = Points[i];
			var centre = plot.Left + slot * (i + 0.5f);

			Bar(canvas, centre - bar - 1, bar, p.Income, top, plot, Palette.ChartIncome);
			Bar(canvas, centre + 1, bar, p.Expenses, top, plot, Palette.ChartExpense);

			// Every label when they fit, otherwise every other one.
			if (Points.Count <= 6 || i % 2 == 0)
			{
				canvas.FontColor = Palette.Muted;
				canvas.DrawString(p.Label, centre - slot, plot.Bottom + 4, slot * 2, labels - 4,
					HorizontalAlignment.Center, VerticalAlignment.Top);
			}
		}
	}

	private static void Bar(ICanvas canvas, float x, float width, decimal value, decimal top, RectF plot, Color color)
	{
		if (value <= 0 || top <= 0)
			return;

		var height = Math.Max(2, (float)(value / top) * plot.Height);

		canvas.FillColor = color;
		canvas.FillRoundedRectangle(x, plot.Bottom - height, width, height, 4, 4, 0, 0);
	}

	/// <summary>A round number just above the tallest bar, so the lines fall on round amounts.</summary>
	private static decimal NiceCeiling(decimal max)
	{
		if (max <= 0)
			return 1;

		var magnitude = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)max)));

		foreach (var step in new[] { 1m, 1.5m, 2m, 3m, 5m, 10m })
		{
			if (step * magnitude >= max)
				return step * magnitude;
		}

		return 10 * magnitude;
	}
}
