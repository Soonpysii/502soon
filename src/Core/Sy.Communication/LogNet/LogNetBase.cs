using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Sy.Communication.Core;
using Sy.Communication.Reflection;

namespace Sy.Communication.LogNet
{
	public abstract class LogNetBase : IDisposable
	{
		protected SimpleHybirdLock m_fileSaveLock;

		private SyMessageDegree m_messageDegree = SyMessageDegree.DEBUG;

		private Queue<SyMessageItem> m_WaitForSave;

		private SimpleHybirdLock m_simpleHybirdLock;

		private int m_SaveStatus = 0;

		private List<string> filtrateKeyword;

		private object filtrateLock;

		private string lastLogSaveFileName = string.Empty;

		private bool disposedValue = false;

		public LogSaveMode LogSaveMode { get; protected set; }

		public LogStatistics LogNetStatistics { get; set; }

		public bool ConsoleOutput { get; set; }

		public bool LogThreadID { get; set; } = true;

		public bool LogStxAsciiCode { get; set; } = true;

		public int HourDeviation { get; set; } = 0;

		public event EventHandler<SyEventArgs> BeforeSaveToFile = null;

		public LogNetBase()
		{
			m_fileSaveLock = new SimpleHybirdLock();
			m_simpleHybirdLock = new SimpleHybirdLock();
			m_WaitForSave = new Queue<SyMessageItem>();
			filtrateKeyword = new List<string>();
			filtrateLock = new object();
		}

		private void OnBeforeSaveToFile(SyEventArgs args)
		{
			this.BeforeSaveToFile?.Invoke(this, args);
		}

		[SyMqttApi]
		public void WriteDebug(string text)
		{
			WriteDebug(string.Empty, text);
		}

		[SyMqttApi(ApiTopic = "WriteDebugKeyWord")]
		public void WriteDebug(string keyWord, string text)
		{
			RecordMessage(SyMessageDegree.DEBUG, keyWord, text);
		}

		[SyMqttApi]
		public void WriteInfo(string text)
		{
			WriteInfo(string.Empty, text);
		}

		[SyMqttApi(ApiTopic = "WriteInfoKeyWord")]
		public void WriteInfo(string keyWord, string text)
		{
			RecordMessage(SyMessageDegree.INFO, keyWord, text);
		}

		[SyMqttApi]
		public void WriteWarn(string text)
		{
			WriteWarn(string.Empty, text);
		}

		[SyMqttApi(ApiTopic = "WriteWarnKeyWord")]
		public void WriteWarn(string keyWord, string text)
		{
			RecordMessage(SyMessageDegree.WARN, keyWord, text);
		}

		[SyMqttApi]
		public void WriteError(string text)
		{
			WriteError(string.Empty, text);
		}

		[SyMqttApi(ApiTopic = "WriteErrorKeyWord")]
		public void WriteError(string keyWord, string text)
		{
			RecordMessage(SyMessageDegree.ERROR, keyWord, text);
		}

		[SyMqttApi]
		public void WriteFatal(string text)
		{
			WriteFatal(string.Empty, text);
		}

		[SyMqttApi(ApiTopic = "WriteFatalKeyWord")]
		public void WriteFatal(string keyWord, string text)
		{
			RecordMessage(SyMessageDegree.FATAL, keyWord, text);
		}

		public void WriteException(string keyWord, Exception ex)
		{
			WriteException(keyWord, string.Empty, ex);
		}

		public void WriteException(string keyWord, string text, Exception ex)
		{
			RecordMessage(SyMessageDegree.FATAL, keyWord, LogNetManagment.GetSaveStringFromException(text, ex));
		}

		public void RecordMessage(SyMessageDegree degree, string keyWord, string text)
		{
			WriteToFile(degree, keyWord, text);
		}

		[SyMqttApi]
		public void WriteDescrition(string description)
		{
			if (string.IsNullOrEmpty(description))
			{
				return;
			}
			StringBuilder stringBuilder = new StringBuilder("\u0002");
			stringBuilder.Append(Environment.NewLine);
			stringBuilder.Append("\u0002/");
			int num = 118 - CalculateStringOccupyLength(description);
			if (num >= 8)
			{
				int num2 = (num - 8) / 2;
				AppendCharToStringBuilder(stringBuilder, '*', num2);
				stringBuilder.Append("   ");
				stringBuilder.Append(description);
				stringBuilder.Append("   ");
				if (num % 2 == 0)
				{
					AppendCharToStringBuilder(stringBuilder, '*', num2);
				}
				else
				{
					AppendCharToStringBuilder(stringBuilder, '*', num2 + 1);
				}
			}
			else if (num >= 2)
			{
				int num3 = (num - 2) / 2;
				AppendCharToStringBuilder(stringBuilder, '*', num3);
				stringBuilder.Append(description);
				if (num % 2 == 0)
				{
					AppendCharToStringBuilder(stringBuilder, '*', num3);
				}
				else
				{
					AppendCharToStringBuilder(stringBuilder, '*', num3 + 1);
				}
			}
			else
			{
				stringBuilder.Append(description);
			}
			stringBuilder.Append("/");
			stringBuilder.Append(Environment.NewLine);
			RecordMessage(SyMessageDegree.None, string.Empty, stringBuilder.ToString());
		}

		[SyMqttApi]
		public void WriteAnyString(string text)
		{
			RecordMessage(SyMessageDegree.None, string.Empty, text);
		}

		[SyMqttApi]
		public void WriteNewLine()
		{
			RecordMessage(SyMessageDegree.None, string.Empty, "\u0002" + Environment.NewLine);
		}

		public void SetMessageDegree(SyMessageDegree degree)
		{
			m_messageDegree = degree;
		}

		[SyMqttApi]
		public void FiltrateKeyword(string keyword)
		{
			lock (filtrateLock)
			{
				if (!filtrateKeyword.Contains(keyword))
				{
					filtrateKeyword.Add(keyword);
				}
			}
		}

		[SyMqttApi]
		public void RemoveFiltrate(string keyword)
		{
			lock (filtrateLock)
			{
				if (filtrateKeyword.Contains(keyword))
				{
					filtrateKeyword.Remove(keyword);
				}
			}
		}

		private void WriteToFile(SyMessageDegree degree, string keyword, string text)
		{
			if (degree <= m_messageDegree)
			{
				SyMessageItem syMessageItem = GetSyMessageItem(degree, keyword, text);
				AddItemToCache(syMessageItem, start: true);
			}
		}

		private void AddItemToCache(SyMessageItem item, bool start)
		{
			m_simpleHybirdLock.Enter();
			m_WaitForSave.Enqueue(item);
			m_simpleHybirdLock.Leave();
			if (start)
			{
				StartSaveFile();
			}
		}

		private void StartSaveFile()
		{
			if (Interlocked.CompareExchange(ref m_SaveStatus, 1, 0) == 0)
			{
				ThreadPool.QueueUserWorkItem(ThreadPoolSaveFile, null);
			}
		}

		private SyMessageItem GetAndRemoveLogItem()
		{
			SyMessageItem result = null;
			m_simpleHybirdLock.Enter();
			try
			{
				result = ((m_WaitForSave.Count > 0) ? m_WaitForSave.Dequeue() : null);
			}
			catch
			{
			}
			m_simpleHybirdLock.Leave();
			return result;
		}

		private void ConsoleWriteLog(SyMessageItem log)
		{
			if (log.Degree == SyMessageDegree.DEBUG)
			{
				Console.ForegroundColor = ConsoleColor.DarkGray;
			}
			else if (log.Degree == SyMessageDegree.INFO)
			{
				Console.ForegroundColor = ConsoleColor.White;
			}
			else if (log.Degree == SyMessageDegree.WARN)
			{
				Console.ForegroundColor = ConsoleColor.Yellow;
			}
			else if (log.Degree == SyMessageDegree.ERROR)
			{
				Console.ForegroundColor = ConsoleColor.Red;
			}
			else if (log.Degree == SyMessageDegree.FATAL)
			{
				Console.ForegroundColor = ConsoleColor.DarkRed;
			}
			else
			{
				Console.ForegroundColor = ConsoleColor.White;
			}
			Console.WriteLine(SyMessageFormat(log, writeFile: false));
		}

		private void ThreadPoolSaveFile(object obj)
		{
			SyMessageItem andRemoveLogItem = GetAndRemoveLogItem();
			m_fileSaveLock.Enter();
			string fileSaveName = GetFileSaveName();
			bool createNewLogFile = false;
			if (!string.IsNullOrEmpty(fileSaveName))
			{
				if (fileSaveName != lastLogSaveFileName)
				{
					createNewLogFile = true;
					lastLogSaveFileName = fileSaveName;
				}
				StreamWriter streamWriter = null;
				try
				{
					streamWriter = new StreamWriter(fileSaveName, append: true, Encoding.UTF8);
					while (andRemoveLogItem != null)
					{
						if (!andRemoveLogItem.HasLogOutput)
						{
							andRemoveLogItem.HasLogOutput = true;
							if (ConsoleOutput)
							{
								ConsoleWriteLog(andRemoveLogItem);
							}
							OnBeforeSaveToFile(new SyEventArgs
							{
								SyMessage = andRemoveLogItem
							});
							LogNetStatistics?.StatisticsAdd(1L);
						}
						bool flag = true;
						lock (filtrateLock)
						{
							flag = !filtrateKeyword.Contains(andRemoveLogItem.KeyWord);
						}
						if (andRemoveLogItem.Cancel)
						{
							flag = false;
						}
						if (flag)
						{
							streamWriter.Write(SyMessageFormat(andRemoveLogItem, writeFile: true));
							streamWriter.Write(Environment.NewLine);
							streamWriter.Flush();
						}
						andRemoveLogItem = GetAndRemoveLogItem();
					}
				}
				catch
				{
					Interlocked.Increment(ref andRemoveLogItem.WriteRetryTimes);
					AddItemToCache(andRemoveLogItem, start: false);
				}
				finally
				{
					streamWriter?.Dispose();
				}
			}
			else
			{
				while (andRemoveLogItem != null)
				{
					if (ConsoleOutput)
					{
						ConsoleWriteLog(andRemoveLogItem);
					}
					OnBeforeSaveToFile(new SyEventArgs
					{
						SyMessage = andRemoveLogItem
					});
					andRemoveLogItem = GetAndRemoveLogItem();
				}
			}
			m_fileSaveLock.Leave();
			Interlocked.Exchange(ref m_SaveStatus, 0);
			OnWriteCompleted(createNewLogFile);
			if (m_WaitForSave.Count > 0)
			{
				SyHelper.ThreadSleep(0);
				StartSaveFile();
			}
		}

		protected virtual string SyMessageFormat(SyMessageItem syMessage, bool writeFile)
		{
			StringBuilder stringBuilder = new StringBuilder();
			if (syMessage.Degree != SyMessageDegree.None)
			{
				if (writeFile && LogStxAsciiCode)
				{
					stringBuilder.Append("\u0002");
				}
				stringBuilder.Append("[");
				stringBuilder.Append(LogNetManagment.GetDegreeDescription(syMessage.Degree));
				stringBuilder.Append("] ");
				stringBuilder.Append(syMessage.Time.ToString("yyyy-MM-dd HH:mm:ss.fff"));
				stringBuilder.Append(" ");
				if (LogThreadID)
				{
					stringBuilder.Append("Thread:[");
					stringBuilder.Append(syMessage.ThreadId.ToString("D3"));
					stringBuilder.Append("] ");
				}
				if (syMessage.WriteRetryTimes == 2)
				{
					stringBuilder.Append("[Retry] ");
				}
				else if (syMessage.WriteRetryTimes > 2)
				{
					stringBuilder.Append($"[Retry{syMessage.WriteRetryTimes}] ");
				}
				if (!string.IsNullOrEmpty(syMessage.KeyWord))
				{
					stringBuilder.Append(syMessage.KeyWord);
					stringBuilder.Append(" : ");
				}
			}
			stringBuilder.Append(syMessage.Text);
			return stringBuilder.ToString();
		}

		public override string ToString()
		{
			return $"LogNetBase[{LogSaveMode}]";
		}

		protected virtual string GetFileSaveName()
		{
			return string.Empty;
		}

		protected virtual void OnWriteCompleted(bool createNewLogFile)
		{
		}

		private SyMessageItem GetSyMessageItem(SyMessageDegree degree, string keyWord, string text)
		{
			if (HourDeviation == 0)
			{
				return new SyMessageItem
				{
					KeyWord = keyWord,
					Degree = degree,
					Text = text,
					ThreadId = Thread.CurrentThread.ManagedThreadId
				};
			}
			return new SyMessageItem
			{
				KeyWord = keyWord,
				Degree = degree,
				Text = text,
				ThreadId = Thread.CurrentThread.ManagedThreadId,
				Time = DateTime.Now.AddHours(HourDeviation)
			};
		}

		private int CalculateStringOccupyLength(string str)
		{
			if (string.IsNullOrEmpty(str))
			{
				return 0;
			}
			int num = 0;
			for (int i = 0; i < str.Length; i++)
			{
				num = ((str[i] < '一' || str[i] > '龻') ? (num + 1) : (num + 2));
			}
			return num;
		}

		private void AppendCharToStringBuilder(StringBuilder sb, char c, int count)
		{
			for (int i = 0; i < count; i++)
			{
				sb.Append(c);
			}
		}

		protected virtual void Dispose(bool disposing)
		{
			if (!disposedValue)
			{
				if (disposing)
				{
					this.BeforeSaveToFile = null;
					m_simpleHybirdLock.Enter();
					m_WaitForSave.Clear();
					m_simpleHybirdLock.Leave();
					m_simpleHybirdLock.Dispose();
					m_fileSaveLock.Dispose();
				}
				disposedValue = true;
			}
		}

		public void Dispose()
		{
			Dispose(disposing: true);
		}
	}
}
