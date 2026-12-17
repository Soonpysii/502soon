using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;

namespace Sy.Communication.BasicFramework
{
	public static class SoftSqlOperate
	{
		public static int ExecuteSql(string conStr, string cmdStr)
		{
			using SqlConnection sqlConnection = new SqlConnection(conStr);
			sqlConnection.Open();
			return ExecuteSql(sqlConnection, cmdStr);
		}

		public static int ExecuteSql(SqlConnection conn, string cmdStr)
		{
			using SqlCommand sqlCommand = new SqlCommand(cmdStr, conn);
			return sqlCommand.ExecuteNonQuery();
		}

		public static DataTable ExecuteSelectTable(string conStr, string cmdStr)
		{
			using SqlConnection sqlConnection = new SqlConnection(conStr);
			sqlConnection.Open();
			return ExecuteSelectTable(sqlConnection, cmdStr);
		}

		public static DataTable ExecuteSelectTable(SqlConnection conn, string cmdStr)
		{
			using SqlDataAdapter sqlDataAdapter = new SqlDataAdapter(cmdStr, conn);
			using DataSet dataSet = new DataSet();
			sqlDataAdapter.Fill(dataSet);
			return dataSet.Tables[0];
		}

		public static List<T> ExecuteSelectEnumerable<T>(string conStr, string cmdStr) where T : ISqlDataType, new()
		{
			using SqlConnection sqlConnection = new SqlConnection(conStr);
			sqlConnection.Open();
			return ExecuteSelectEnumerable<T>(sqlConnection, cmdStr);
		}

		public static List<T> ExecuteSelectEnumerable<T>(SqlConnection conn, string cmdStr) where T : ISqlDataType, new()
		{
			using SqlCommand sqlCommand = new SqlCommand(cmdStr, conn);
			using SqlDataReader sqlDataReader = sqlCommand.ExecuteReader();
			List<T> list = new List<T>();
			while (sqlDataReader.Read())
			{
				T item = new T();
				item.LoadBySqlDataReader(sqlDataReader);
				list.Add(item);
			}
			return list;
		}

		public static T ExecuteSelectObject<T>(string conStr, string cmdStr) where T : ISqlDataType, new()
		{
			using SqlConnection sqlConnection = new SqlConnection(conStr);
			sqlConnection.Open();
			return ExecuteSelectObject<T>(sqlConnection, cmdStr);
		}

		public static T ExecuteSelectObject<T>(SqlConnection conn, string cmdStr) where T : ISqlDataType, new()
		{
			using SqlCommand sqlCommand = new SqlCommand(cmdStr, conn);
			using SqlDataReader sqlDataReader = sqlCommand.ExecuteReader();
			if (sqlDataReader.Read())
			{
				T result = new T();
				result.LoadBySqlDataReader(sqlDataReader);
				return result;
			}
			return default(T);
		}

		public static int ExecuteSelectCount(string conStr, string cmdStr)
		{
			using SqlConnection sqlConnection = new SqlConnection(conStr);
			sqlConnection.Open();
			return ExecuteSelectCount(sqlConnection, cmdStr);
		}

		public static int ExecuteSelectCount(SqlConnection conn, string cmdStr)
		{
			using SqlCommand sqlCommand = new SqlCommand(cmdStr, conn);
			int result = 0;
			SqlDataReader sqlDataReader = sqlCommand.ExecuteReader();
			if (sqlDataReader.Read())
			{
				result = Convert.ToInt32(sqlDataReader[0]);
			}
			sqlDataReader.Close();
			return result;
		}
	}
}
