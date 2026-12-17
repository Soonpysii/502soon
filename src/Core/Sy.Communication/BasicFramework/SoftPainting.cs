using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;

namespace Sy.Communication.BasicFramework
{
	public static class SoftPainting
	{
		public static Bitmap GetGraphicFromArray(int[] array, int width, int height, int degree, Color lineColor)
		{
			if (width < 10 && height < 10)
			{
				throw new ArgumentException("长宽不能小于等于10");
			}
			int max = array.Max();
			int min = 0;
			int num = array.Length;
			StringFormat stringFormat = new StringFormat();
			stringFormat.Alignment = StringAlignment.Far;
			Pen pen = new Pen(Color.LightGray, 1f);
			pen.DashStyle = DashStyle.Custom;
			pen.DashPattern = new float[2] { 5f, 5f };
			Font font = new Font("宋体", 9f);
			Bitmap bitmap = new Bitmap(width, height);
			Graphics graphics = Graphics.FromImage(bitmap);
			graphics.SmoothingMode = SmoothingMode.AntiAlias;
			graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
			graphics.Clear(Color.White);
			int num2 = 60;
			int num3 = 8;
			int num4 = 8;
			int num5 = 8;
			int num6 = width - num2 - num3;
			int num7 = height - num4 - num5;
			Rectangle rectangle = new Rectangle(num2 - 1, num4 - 1, num6 + 1, num7 + 1);
			graphics.DrawLine(Pens.Gray, num2 - 1, num4, num2 + num6 + 1, num4);
			graphics.DrawLine(Pens.Gray, num2 - 1, num4 + num7 + 1, num2 + num6 + 1, num4 + num7 + 1);
			graphics.DrawLine(Pens.Gray, num2 - 1, num4 - 1, num2 - 1, num4 + num7 + 1);
			PaintCoordinateDivide(graphics, Pens.DimGray, pen, font, Brushes.DimGray, stringFormat, degree, max, min, width, height, num2, num3, num4, num5);
			PointF[] array2 = new PointF[array.Length];
			for (int i = 0; i < array.Length; i++)
			{
				array2[i].X = (float)num6 * 1f / (float)(array.Length - 1) * (float)i + (float)num2;
				array2[i].Y = ComputePaintLocationY(max, min, num7, array[i]) + (float)num4 + 1f;
			}
			Pen pen2 = new Pen(lineColor);
			graphics.DrawLines(pen2, array2);
			pen2.Dispose();
			pen.Dispose();
			font.Dispose();
			stringFormat.Dispose();
			graphics.Dispose();
			return bitmap;
		}

		public static float ComputePaintLocationY(int max, int min, int height, int value)
		{
			return (float)height - (float)(value - min) * 1f / (float)(max - min) * (float)height;
		}

		public static float ComputePaintLocationY(float max, float min, int height, float value)
		{
			return (float)height - (value - min) / (max - min) * (float)height;
		}

		public static void PaintCoordinateDivide(Graphics g, Pen penLine, Pen penDash, Font font, Brush brush, StringFormat sf, int degree, int max, int min, int width, int height, int left = 60, int right = 8, int up = 8, int down = 8)
		{
			for (int i = 0; i <= degree; i++)
			{
				int value = (max - min) * i / degree + min;
				int num = (int)ComputePaintLocationY(max, min, height - up - down, value) + up + 1;
				g.DrawLine(penLine, left - 1, num, left - 4, num);
				if (i != 0)
				{
					g.DrawLine(penDash, left, num, width - right, num);
				}
				g.DrawString(value.ToString(), font, brush, new Rectangle(-5, num - font.Height / 2, left, font.Height), sf);
			}
		}

		public static void PaintTriangle(Graphics g, Brush brush, Point point, int size, GraphDirection direction)
		{
			Point[] array = new Point[4];
			switch (direction)
			{
			case GraphDirection.Ledtward:
				array[0] = new Point(point.X, point.Y - size);
				array[1] = new Point(point.X, point.Y + size);
				array[2] = new Point(point.X - 2 * size, point.Y);
				break;
			case GraphDirection.Rightward:
				array[0] = new Point(point.X, point.Y - size);
				array[1] = new Point(point.X, point.Y + size);
				array[2] = new Point(point.X + 2 * size, point.Y);
				break;
			case GraphDirection.Upward:
				array[0] = new Point(point.X - size, point.Y);
				array[1] = new Point(point.X + size, point.Y);
				array[2] = new Point(point.X, point.Y - 2 * size);
				break;
			default:
				array[0] = new Point(point.X - size, point.Y);
				array[1] = new Point(point.X + size, point.Y);
				array[2] = new Point(point.X, point.Y + 2 * size);
				break;
			}
			array[3] = array[0];
			g.FillPolygon(brush, array);
		}

		public static Bitmap GetGraphicFromArray(Paintdata[] array, int width, int height, GraphicRender graphic)
		{
			if (width < 10 && height < 10)
			{
				throw new ArgumentException("长宽不能小于等于10");
			}
			array.Max((Paintdata m) => m.Count);
			Action<Paintdata[], GraphicRender, Graphics> action = delegate
			{
			};
			return null;
		}
	}
}
