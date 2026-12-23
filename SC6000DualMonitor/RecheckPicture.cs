using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SC6000DualMonitor
{
    internal sealed class RecheckDimension
    {
        public ConditionRange Range;
        public double Value;
        public bool? Passed;
    }

    internal sealed class RecheckResult
    {
        public string Verdict;
        public readonly List<RecheckDimension> Dimensions = new List<RecheckDimension>();
        public readonly Dictionary<uint, Dictionary<string, double>> Measurements = new Dictionary<uint, Dictionary<string, double>>();
    }

    // The SDK draws graphics on a separate layer. Copy only the photo, never
    // the composite screenshot containing the previous values and judgement.
    internal sealed class RecheckPicture
    {
        private readonly BitmapSource _photo;
        public BitmapSource Photo { get { return _photo; } }
        private readonly Rect _sensor;
        public RecheckPicture(BitmapSource photo, Rect sensor)
        {
            if (photo == null || sensor.Width <= 0 || sensor.Height <= 0)
                throw new InvalidOperationException("현재 사진을 확보하지 못했습니다.");
            _photo = new CachedBitmap(photo, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            _photo.Freeze();
            _sensor = sensor;
        }

        public BitmapSource Render(RecheckResult result)
        {
            const int width = 1280, height = 960, row = 150;
            int columns = Math.Min(4, result.Dimensions.Count);
            if (columns == 0 || result.Dimensions.Count > 32) throw new InvalidOperationException("표시할 치수 항목 수를 확인하세요.");
            int cell = width / columns;
            int bottom = height + row * ((result.Dimensions.Count + columns - 1) / columns);
            double scale = Math.Min(width / _sensor.Width, height / _sensor.Height);
            var area = new Rect((width - scale * _sensor.Width) / 2, (height - scale * _sensor.Height) / 2,
                scale * _sensor.Width, scale * _sensor.Height);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, bottom));
                dc.DrawImage(_photo, area);
                dc.PushClip(new RectangleGeometry(area));
                dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, area.X - scale * _sensor.X, area.Y - scale * _sensor.Y));
                var pen = new Pen(Brushes.GreenYellow, 3 / scale);
                foreach (var g in result.Measurements.Values)
                {
                    double x, y, radius;
                    if (g.TryGetValue("CircleCenterX", out x) && g.TryGetValue("CircleCenterY", out y) &&
                        g.TryGetValue("CircleRadius", out radius) && radius > 0)
                        dc.DrawEllipse(null, pen, new Point(x, y), radius, radius);
                    foreach (string line in new[] { "InputLine1", "InputLine2" })
                    {
                        double endX, endY;
                        if (g.TryGetValue(line + "StartPointX", out x) && g.TryGetValue(line + "StartPointY", out y) &&
                            g.TryGetValue(line + "EndPointX", out endX) && g.TryGetValue(line + "EndPointY", out endY))
                            dc.DrawLine(pen, new Point(x, y), new Point(endX, endY));
                    }
                }
                dc.Pop(); dc.Pop();
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(20, 31, 45)), null, new Rect(0, height, width, bottom - height));
                for (int i = 0; i < result.Dimensions.Count; i++)
                {
                    int left = cell * (i % columns), top = height + row * (i / columns);
                    var d = result.Dimensions[i];
                    var color = !d.Passed.HasValue ? Brushes.White : d.Passed.Value ? Brushes.LightGreen : Brushes.Salmon;
                    string status = !d.Passed.HasValue ? "" : d.Passed.Value ? "   OK" : "   NG";
                    Text(dc, d.Range.Definition.Caption + status, left, top + 8, cell, 32, color);
                    Text(dc, d.Value.ToString("0.00####", CultureInfo.InvariantCulture) + " mm", left, top + 48, cell, 40, Brushes.White);
                    Text(dc, string.Format(CultureInfo.InvariantCulture, "{0:0.00####} ~ {1:0.00####}", d.Range.Min, d.Range.Max),
                        left, top + 103, cell, 28, Brushes.LightSteelBlue);
                }
            }
            var image = new RenderTargetBitmap(width, bottom, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual); image.Freeze();
            return image;
        }

        private static void Text(DrawingContext dc, string value, int x, int y, int width, int size, Brush color)
        {
            var text = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Malgun Gothic"), size, color);
            if (text.Width > width - 12) text.SetFontSize(size * (width - 12) / text.Width);
            dc.DrawText(text, new Point(x + (width - text.Width) / 2, y));
        }
    }
}
