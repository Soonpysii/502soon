namespace Sy.Communication.Secs.Types
{
	public class OnlineData
	{
		public string ModelType { get; set; }

		public string SoftVersion { get; set; }

		public OnlineData()
		{
		}

		public OnlineData(string model, string version)
		{
			ModelType = model;
			SoftVersion = version;
		}

		public static implicit operator OnlineData(SecsValue value)
		{
			TypeHelper.TypeListCheck(value);
			SecsValue[] array = value.Value as SecsValue[];
			if (array != null)
			{
				return new OnlineData(array[0].Value.ToString(), array[1].Value.ToString());
			}
			return null;
		}

		public static implicit operator SecsValue(OnlineData value)
		{
			return new SecsValue(new object[2] { value.ModelType, value.SoftVersion });
		}
	}
}
