using MySqlConnector;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MysqlCopyTool.Services
{
    public class MySqlVerifyService
    {
        private readonly SimpleLogger _logger;

        public MySqlVerifyService(SimpleLogger logger)
        {
            _logger = logger;
        }

        public async Task VerifyObjectsAsync(
            string sourceConnStr, 
            string destConnStr, 
            List<DbObject> objects, 
            CancellationToken token)
        {
            foreach (var obj in objects)
            {
                if (obj.Type == "VIEW") continue; // We usually verify data only for tables

                if (token.IsCancellationRequested) break;

                await VerifyTableAsync(sourceConnStr, destConnStr, obj.Name, token);
            }
        }

        private async Task VerifyTableAsync(string sourceConnStr, string destConnStr, string tableName, CancellationToken token)
        {
            try
            {
                long srcCount = await GetRowCountAsync(sourceConnStr, tableName, token);
                long destCount = await GetRowCountAsync(destConnStr, tableName, token);

                if (srcCount != destCount)
                {
                    _logger.Log($"FAIL: Table {tableName} row count mismatch. Source: {srcCount}, Dest: {destCount}");
                    return;
                }

                // If counts match, try checksum
                // Signature: BIT_XOR(CRC32(CONCAT_WS('#', ...all columns...)))
                // We need column names first
                var metadata = new MySqlMetadataService();
                var columns = await metadata.GetColumnsAsync(sourceConnStr, tableName);
                
                string columnConcat = string.Join(",", columns); // Just for logging if needed
                
                // Construct dynamic SQL for checksum
                // IFNULL is important because CONCAT_WS skips nulls, but if all are null? 
                // CONCAT_WS handles nulls by skipping them. 
                // To be safe and deterministic, let's treat NULLs effectively by maybe not worrying too much about it 
                // for this 'best effort' verify unless strictly required.
                // The prompt asked for: BIT_XOR(CRC32(CONCAT_WS('#', ...all columns...)))
                
                // We need to quote columns
                var quotedCols = new List<string>();
                foreach(var c in columns) quotedCols.Add($"`{c}`");
                
                string concatExpression = $"CONCAT_WS('#', {string.Join(", ", quotedCols)})";
                string sql = $"SELECT BIT_XOR(CAST(CRC32({concatExpression}) AS UNSIGNED)) as ChecksumVal FROM `{tableName}`";

                long srcChecksum = await GetChecksumAsync(sourceConnStr, sql, token);
                long destChecksum = await GetChecksumAsync(destConnStr, sql, token);

                if (srcChecksum == destChecksum)
                {
                    _logger.Log($"VERIFY OK: Table {tableName} (Rows: {srcCount}, Checksum match)");
                }
                else
                {
                    _logger.Log($"FAIL: Table {tableName} checksum mismatch. Source: {srcChecksum}, Dest: {destChecksum}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Verify Error on {tableName}", ex);
            }
        }

        private async Task<long> GetRowCountAsync(string connStr, string tableName, CancellationToken token)
        {
            using var conn = new MySqlConnection(connStr);
            await conn.OpenAsync(token);
            var cmd = new MySqlCommand($"SELECT COUNT(*) FROM `{tableName}`", conn);
            object val = await cmd.ExecuteScalarAsync(token);
            return Convert.ToInt64(val);
        }

        private async Task<long> GetChecksumAsync(string connStr, string sql, CancellationToken token)
        {
            using var conn = new MySqlConnection(connStr);
            await conn.OpenAsync(token);
            var cmd = new MySqlCommand(sql, conn);
            cmd.CommandTimeout = 300; // Increase timeout for heavy aggregates
            object val = await cmd.ExecuteScalarAsync(token);
            if (val == DBNull.Value || val == null) return 0;
            return Convert.ToInt64(val);
        }
    }
}
