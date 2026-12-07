using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace LineSimulator.App;

internal enum AnalysisView { Histogram, EmpiricalCdf, TimeSeries, CategoryFrequency, DistributionFit }

internal sealed class AnalysisPlot : FrameworkElement
{
    internal AnalysisValues? Values;
    internal AnalysisView View;
    internal AnalysisFit? Fit;
    internal IReadOnlyList<AnalysisFit> Fits = [];
    internal string XLabel = "", YLabel = "";
    internal static double Fraction(double value, double low, double high)
    {
        if (low == high) return .5;
        return double.IsFinite(high - low) ? (value - low) / (high - low) :
            (value / 2 - low / 2) / (high / 2 - low / 2);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Ui.White, null, new Rect(RenderSize));
        if (Values is not { Sorted.Length: > 0 } data || ActualWidth < 200 || ActualHeight < 140) return;
        var points = data.Points;
        var sorted = data.Sorted;
        var rect = new Rect(82, 34, ActualWidth - 122, ActualHeight - 105);
        double left = View == AnalysisView.TimeSeries ? points.Min(p => p.X) : sorted[0];
        double right = View == AnalysisView.TimeSeries ? points.Max(p => p.X) : sorted[^1];
        bool histogram = View is AnalysisView.Histogram or AnalysisView.DistributionFit;
        int[] bins = histogram ? data.Histogram() : [];
        var curves = new List<(AnalysisFit Fit, Point[] Points)>();
        if (View == AnalysisView.DistributionFit)
        {
            double binWidth = (right - left) / bins.Length;
            foreach (var fit in Fits.OrderBy(f => f == Fit))
            {
                var pointsOnCurve = new Point[257];
                for (int i = 0; i < pointsOnCurve.Length; i++)
                {
                    double x = left + (right - left) * (i / 256.0);
                    pointsOnCurve[i] = new Point(x, fit.ExpectedCount(x, binWidth, sorted.Length));
                }
                curves.Add((fit, pointsOnCurve));
            }
        }
        double bottom = View == AnalysisView.TimeSeries ? sorted[0] : 0;
        double top = View switch { AnalysisView.Histogram or AnalysisView.DistributionFit => Math.Max(bins.Max(), Math.Ceiling(curves.SelectMany(c => c.Points).Select(p => p.Y).DefaultIfEmpty().Max())), AnalysisView.EmpiricalCdf => 1, _ => sorted[^1] };
        var pen = new Pen(Ui.Simulated, 1.8);
        double X(double x) => rect.Left + Fraction(x, left, right) * rect.Width;
        double Y(double y) => rect.Bottom - Fraction(y, bottom, top) * rect.Height;
        void Label(string label, double x, double y, TextAlignment align = TextAlignment.Left)
        {
            var t = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(Ui.Text, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 13,
                Ui.Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip) { TextAlignment = align };
            dc.DrawText(t, new(x, y));
        }
        void Tick(double t)
        {
            double yy = rect.Bottom - rect.Height * t;
            dc.DrawLine(new Pen(Ui.Line, 1), new(rect.Left, yy), new(rect.Right, yy));
            Label((bottom * (1-t) + top * t).ToString("G5"), rect.Left - 8, yy - 9, TextAlignment.Right);
        }
        if (top == bottom) Tick(.5);
        else
        {
            Tick(0);
            if (!histogram || top % 2 == 0) Tick(.5);
            Tick(1);
        }
        if (left != right)
        {
            Label(left.ToString("G5"), rect.Left, rect.Bottom + 5, TextAlignment.Center);
            Label(right.ToString("G5"), rect.Right, rect.Bottom + 5, TextAlignment.Center);
            if (rect.Width >= 320)
                Label((left / 2 + right / 2).ToString("G5"), rect.Left + rect.Width / 2, rect.Bottom + 5, TextAlignment.Center);
        }
        else Label(left.ToString("G5"), X(left), rect.Bottom + 5, TextAlignment.Center);
        Label(View == AnalysisView.DistributionFit ? "Count per bin" : YLabel, rect.Left, 6);
        Label(XLabel, rect.Left + rect.Width / 2, rect.Bottom + 32, TextAlignment.Center);
        if (histogram)
        {
            double width = rect.Width / bins.Length;
            for (int i = 0; i < bins.Length; i++)
                dc.DrawRectangle(Ui.Simulated, null, new Rect(rect.Left + i * width, Y(bins[i]),
                    Math.Max(.5, width - 1), rect.Bottom - Y(bins[i])));
            double legendRight = rect.Right;
            foreach (var (fit, line) in curves)
            {
                var color = fit.Family switch { "Uniform" => Brushes.Teal, "Exponential" => Brushes.DarkOrange, _ => Brushes.DeepPink };
                var stroke = new Pen(color, fit == Fit ? 3 : 1.8)
                {
                    DashStyle = fit == Fit ? DashStyles.Solid : fit.Family == "Uniform" ? DashStyles.Dash : DashStyles.Dot
                };
                if (left == right) dc.DrawEllipse(color, null, new(X(left), Y(line[0].Y)), 4, 4);
                else
                {
                    var geometry = new StreamGeometry();
                    using (var g = geometry.Open())
                    {
                        g.BeginFigure(new(X(line[0].X), Y(line[0].Y)), false, false);
                        foreach (var pt in line.AsSpan(1)) g.LineTo(new(X(pt.X), Y(pt.Y)), true, false);
                    }
                    dc.DrawGeometry(null, stroke, geometry);
                }
                Label(fit.Family, legendRight, 6, TextAlignment.Right);
                double labelWidth = fit.Family.Length * 7 + 2;
                dc.DrawLine(stroke, new(legendRight - labelWidth - 19, 15), new(legendRight - labelWidth, 15));
                legendRight -= labelWidth + 30;
            }
            return;
        }

        var path = new StreamGeometry();
        using (var g = path.Open())
        {
            if (View == AnalysisView.EmpiricalCdf)
            {
                g.BeginFigure(new(X(sorted[0]), Y(0)), false, false);
                for (int i = 0; i < sorted.Length;)
                {
                    double value = sorted[i];
                    g.LineTo(new(X(value), Y((double)i / sorted.Length)), true, false);
                    do { i++; } while (i < sorted.Length && sorted[i] == value);
                    g.LineTo(new(X(value), Y((double)i / sorted.Length)), true, false);
                }
            }
            else
            {
                for (int i = 0; i < points.Count; i++)
                {
                    var p = new Point(X(points[i].X), Y(points[i].Y));
                    if (i == 0 || data.Breaks.Contains(i)) g.BeginFigure(p, false, false);
                    else g.LineTo(p, true, false);
                    if (points.Count <= 500 || (i == 0 || data.Breaks.Contains(i)) && (i + 1 == points.Count || data.Breaks.Contains(i + 1)))
                        dc.DrawEllipse(Ui.Simulated, null, p, 2.5, 2.5);
                }
            }
        }
        path.Freeze();
        dc.DrawGeometry(null, pen, path);
    }
}
