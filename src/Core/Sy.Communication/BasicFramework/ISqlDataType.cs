using System.Data.SqlClient;

namespace Sy.Communication.BasicFramework
{
	public interface ISqlDataType
	{
		void LoadBySqlDataReader(SqlDataReader sdr);
	}
}
