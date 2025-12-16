using MySqlConnector;
using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;

namespace MysqlCopyTool.Services
{
    public class DbObject
    {
        public string Name { get; set; }
        public string Type { get; set; } // "BASE TABLE" or "VIEW"

        public override string ToString()
        {
            string prefix = Type == "VIEW" ? "[V]" : "[T]";
            return $"{prefix} {Name}";
        }
    }

    public class MySqlMetadataService
    {
        public async Task<List<DbObject>> GetObjectsAsync(string connectionString)
        {
            var list = new List<DbObject>();

            using var conn = new MySqlConnection(connectionString);
            await conn.OpenAsync();

            string query = @"
                SELECT TABLE_NAME, TABLE_TYPE 
                FROM information_schema.TABLES 
                WHERE TABLE_SCHEMA = DATABASE() 
                AND TABLE_TYPE IN ('BASE TABLE', 'VIEW')
                ORDER BY TABLE_TYPE, TABLE_NAME;";

            using var cmd = new MySqlCommand(query, conn);
            using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                list.Add(new DbObject
                {
                    Name = reader.GetString(0),
                    Type = reader.GetString(1)
                });
            }

            return list;
        }

        public async Task<List<string>> GetColumnsAsync(string connectionString, string tableName)
        {
            var columns = new List<string>();
            using var conn = new MySqlConnection(connectionString);
            await conn.OpenAsync();

            var cmd = new MySqlCommand($"SHOW COLUMNS FROM `{tableName}`", conn);
            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                columns.Add(reader.GetString(0));
            }
            return columns;
        }
    }
}
