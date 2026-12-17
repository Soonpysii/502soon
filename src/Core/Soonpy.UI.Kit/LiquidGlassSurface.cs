using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Soonpy.UI.Kit
{
    public sealed class LiquidGlassSurface : Border
    {
        public LiquidGlassSurface()
        {
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(10);
            SetResourceReference(BackgroundProperty, "Soonpy.Brush.Surface");
            SetResourceReference(BorderBrushProperty, "Soonpy.Brush.Border");
        }
    }
}
