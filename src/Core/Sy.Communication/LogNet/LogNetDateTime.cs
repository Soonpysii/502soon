using System;
using System.Globalization;
using System.IO;

namespace Sy.Communication.LogNet
{
	public class LogNetDateTime : LogPathBase, ILogNet, IDisposable
	{
		private GenerateMode generateMode = GenerateMode.ByEveryYear;

		public LogNetDateTime(string filePath, GenerateMode generateMode = GenerateMode.ByEveryYear, int fileQuantity = -1)
		{
			base.filePath = filePath;
			this.generateMode = generateMode;
			base.LogSaveMode = LogSaveMode.Time;
			controlFileQuantity = fileQuantity;
			if (!string.IsNullOrEmpty(filePath) && !Directory.Exists(filePath))
			{
				Directory.CreateDirectory(filePath);
			}
		}

		protected override string GetFileSaveName()
		{
			if (string.IsNullOrEmpty(filePath))
			{
				return string.Empty;
			}
			switch (generateMode)
			{
			case GenerateMode.ByEveryMinute:
				return Path.Combine(filePath, "Logs_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".txt");
			case GenerateMode.ByEveryHour:
				return Path.Combine(filePath, "Logs_" + DateTime.Now.ToString("yyyyMMdd_HH") + ".txt");
			case GenerateMode.ByEveryDay:
				return Path.Combine(filePath, "Logs_" + DateTime.Now.ToString("yyyyMMdd") + ".txt");
			case GenerateMode.ByEveryWeek:
			{
				GregorianCalendar gregorianCalendar = new GregorianCalendar();
				int weekOfYear = gregorianCalendar.GetWeekOfYear(DateTime.Now, CalendarWeekRule.FirstDay, DayOfWeek.Monday);
				return Path.Combine(filePath, "Logs_" + DateTime.Now.Year + "_W" + weekOfYear + ".txt");
			}
			case GenerateMode.ByEveryMonth:
				return Path.Combine(filePath, "Logs_" + DateTime.Now.ToString("yyyy_MM") + ".txt");
			case GenerateMode.ByEverySeason:
				return Path.Combine(filePath, "Logs_" + DateTime.Now.Year + "_Q" + (DateTime.Now.Month / 3 + 1) + ".txt");
			case GenerateMode.ByEveryYear:
				return Path.Combine(filePath, "Logs_" + DateTime.Now.Year + ".txt");
			default:
				return string.Empty;
			}
		}

		public override string ToString()
		{
			return $"LogNetDateTime[{generateMode}]";
		}
	}
}
