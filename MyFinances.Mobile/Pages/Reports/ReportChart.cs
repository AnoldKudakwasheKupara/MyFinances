using MyFinances.Mobile.Services;
using MyFinances.Contracts;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// A report's "share" chart (a doughnut, as the website's) or "line"
/// chart (one series over time). "flows" is drawn by the dashboard's
/// <see cref="Controls.FlowsChart"/>.
/// </summary>
public sealed class ReportChart : IDrawable
{
	public ReportChartResponse? Chart { get; set; }

	public void Draw(ICanvas canvas, RectF rect)
	{
		if (Chart == null || Chart.Series.Count == 0 || Chart.Series[0].Values.Count == 0)
			return;

		if (Chart.Kind == "line")
			Line(canvas, rect, Chart);
		else
			Doughnut(canvas, rect, Chart.Series[0].Values);
	}

	private static void Doughnut(ICanvas canvas, RectF rect, IReadOnlyList<decimal> values)
	{
		var total = values.Where(v => v > 0).Sum();

		if (total <= 0)
			return;

		var outer = Math.Min(rect.Width, rect.Height) / 2 - 4;
		var inner = outer * 0.6f;
		var cx = rect.Center.X;
		var cy = rect.Center.Y;
		var colors = Palette.Series;

		// Clockwise from the top, as Chart.js draws it.
		var start = -Math.PI / 2;

		for (var i = 0; i < values.Count; i++)
		{
			if (values[i] <= 0)
				continue;

			var sweep = (double)(values[i] / total) * Math.PI * 2;
			var steps = Math.Max(2, (int)(sweep / (Math.PI / 90)));
			var path = new PathF();

			for (var s = 0; s <= steps; s++)
			{
				var a = start + sweep * s / steps;
				var p = new PointF(cx + outer * (float)Math.Cos(a), cy + outer * (float)Math.Sin(a));

				if (s == 0)
					path.MoveTo(p);
				else
					path.LineTo(p);
			}

			for (var s = steps; s >= 0; s--)
				path.LineTo(cx + inner * (float)Math.Cos(start + sweep * s / steps), cy + inner * (float)Math.Sin(start + sweep * s / steps));

			path.Close();

			canvas.FillColor = Colour(colors, i, values.Count);
			canvas.FillPath(path);

			start += sweep;
		}
	}

	/// <summary>The website shows the eighth slice, "Other", in grey.</summary>
	public static Color Colour(Color[] colors, int index, int count) =>
		index == 7 && count == 8 ? Palette.Other : colors[index % colors.Length];

	private static void Line(ICanvas canvas, RectF rect, ReportChartResponse chart)
	{
		var values = chart.Series[0].Values;
		var labels = chart.Labels;

		const float axis = 52;
		const float bottom = 22;

		var plot = new RectF(rect.Left + axis, rect.Top + 8, rect.Width - axis - 8, rect.Height - bottom - 8);

		var min = Math.Min(0, values.Min());
		var max = Math.Max(0, values.Max());

		if (max == min)
			max = min + 1;

		canvas.FontSize = 10;
		canvas.Font = new Microsoft.Maui.Graphics.Font("Montserrat");

		float Y(decimal v) => plot.Bottom - (float)((v - min) / (max - min)) * plot.Height;

		for (var i = 0; i <= 3; i++)
		{
			var value = min + (max - min) * i / 3;
			var y = Y(value);

			canvas.StrokeColor = Palette.Grid;
			canvas.StrokeSize = 1;
			canvas.DrawLine(plot.Left, y, plot.Right, y);

			canvas.FontColor = Palette.Muted;
			canvas.DrawString(Amounts.Compact(value, chart.Currency), rect.Left, y - 8, axis - 6, 16,
				HorizontalAlignment.Right, VerticalAlignment.Center);
		}

		float X(int i) => values.Count == 1 ? plot.Center.X : plot.Left + plot.Width * i / (values.Count - 1);

		var line = new PathF();

		for (var i = 0; i < values.Count; i++)
		{
			if (i == 0)
				line.MoveTo(X(i), Y(values[i]));
			else
				line.LineTo(X(i), Y(values[i]));
		}

		canvas.StrokeColor = Palette.Bright;
		canvas.StrokeSize = 2.5f;
		canvas.StrokeLineJoin = LineJoin.Round;
		canvas.DrawPath(line);

		canvas.FillColor = Palette.Bright;

		var every = Math.Max(1, (int)Math.Ceiling(values.Count / 4.0));

		for (var i = 0; i < values.Count; i++)
		{
			canvas.FillCircle(X(i), Y(values[i]), 3);

			// A few labels, counted back from the latest month so it always shows.
			if (i < labels.Count && (values.Count - 1 - i) % every == 0)
			{
				canvas.FontColor = Palette.Muted;
				canvas.DrawString(labels[i], X(i) - 40, plot.Bottom + 4, 80, bottom - 4,
					HorizontalAlignment.Center, VerticalAlignment.Top);
			}
		}
	}
}
