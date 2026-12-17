using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Soon502.UI.Kit
{
    public sealed class LiquidGlassSurface : Border
    {
        public LiquidGlassSurface()
        {
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(10);
            SetResourceReference(BackgroundProperty, "Soon502.Brush.Surface");
            SetResourceReference(BorderBrushProperty, "Soon502.Brush.Border");
        }
    }
}
