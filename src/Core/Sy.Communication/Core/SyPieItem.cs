using System.Drawing;

namespace Sy.Communication.Core
{
	public class SyPieItem
	{
		public string Name { get; set; }

		public int Value { get; set; }

		public Color Back { get; set; }

		public SyPieItem()
		{
			Back = Color.DodgerBlue;
		}
	}
}
