using System.Windows;
using System.Windows.Media;

namespace BarcodeLOC
{
    /// <summary>WPF rendering for Code 128 barcodes (Windows app only).</summary>
    public static partial class Code128
    {
        /// <summary>Builds a vector image of the barcode, including quiet zones on both sides.</summary>
        public static DrawingImage CreateImage(string text, double height = 60)
        {
            var widths = Encode(text);
            int totalModules = widths.Sum() + QuietZoneModules * 2;

            var bars = new GeometryGroup();
            int x = QuietZoneModules;
            for (int i = 0; i < widths.Count; i++)
            {
                if (i % 2 == 0) // even index = bar, odd = space
                    bars.Children.Add(new RectangleGeometry(new Rect(x, 0, widths[i], height)));
                x += widths[i];
            }

            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(Brushes.White, null,
                new RectangleGeometry(new Rect(0, 0, totalModules, height))));
            group.Children.Add(new GeometryDrawing(Brushes.Black, null, bars));

            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }
    }
}
