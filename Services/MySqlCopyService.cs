using MySqlConnector;
using System;
using System.Collections.Generic;
using System.Data;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;

namespace MysqlCopyTool.Services
{
    public class MySqlCopyService
    {
        private readonly SimpleLogger _logger;

        public MySqlCopyService(SimpleLogger logger)
        {
            _logger = logger;
        }

        public async Task CopyObjectsAsync(
            string sourceConnStr, 
            string destConnStr, 
            List<DbObject> objects, 
            bool recreate, 
            bool copyData,
            bool noConstraints,
            Func<string, Task<bool>> confirmCallback,
            Action<string> onObjectProcessed,
            CancellationToken cancellationToken)
        {
            // Separate lists to ensure tables come first
            var tables = new List<DbObject>();
            var views = new List<DbObject>();

            foreach (var obj in objects)
            {
                if (obj.Type == "VIEW") views.Add(obj);
                else tables.Add(obj);
            }

            // Disable FK checks on destination globally for this session ideally, 
            // but since we open/close connections, we might need to do it per operation or keep one connection open.
            // For simplicity and robustness with BulkCopy, we will handle it carefully.
            
            // Actually, for bulk copy and table creation, we typically do it table by table.
            
            int total = tables.Count + views.Count;
            int current = 0;

            foreach (var table in tables)
            {
                if (cancellationToken.IsCancellationRequested) break;
                
                if (confirmCallback != null)
                {
                    bool proceed = await confirmCallback($"Process Table '{table.Name}'?");
                    if (!proceed) continue;
                }

                current++;
                _logger.Log($"Processing Table ({current}/{total}): {table.Name}...");
                await CopyTableAsync(sourceConnStr, destConnStr, table.Name, recreate, copyData, noConstraints, cancellationToken);
                onObjectProcessed?.Invoke(table.Name);
            }

            foreach (var view in views)
            {
                if (cancellationToken.IsCancellationRequested) break;
                
                if (confirmCallback != null)
                {
                    bool proceed = await confirmCallback($"Process View '{view.Name}'?");
                    if (!proceed) continue;
                }

                current++;
                _logger.Log($"Processing View ({current}/{total}): {view.Name}...");
                await CopyViewAsync(sourceConnStr, destConnStr, view.Name, recreate, cancellationToken);
                onObjectProcessed?.Invoke(view.Name);
            }
        }

        private async Task CopyTableAsync(string sourceConnStr, string destConnStr, string tableName, bool recreate, bool copyData, bool noConstraints, CancellationToken token)
        {
            try
            {
                // 1. Get Schema from Source
                string createSql = "";
                using (var srcConn = new MySqlConnection(sourceConnStr))
                {
                    await srcConn.OpenAsync(token);
                    var cmd = new MySqlCommand($"SHOW CREATE TABLE `{tableName}`", srcConn);
                    using var reader = await cmd.ExecuteReaderAsync(token);
                    if (await reader.ReadAsync(token))
                    {
                        createSql = reader.GetString(1);
                    }
                }

                // 2. Adjust Schema for Destination
                // Replace CREATE TABLE with CREATE TABLE IF NOT EXISTS if not recreating, 
                // but if recreating, we will DROP first anyway.
                
                using (var destConn = new MySqlConnection(destConnStr))
                {
                    await destConn.OpenAsync(token);
                    
                    // Disable FK checks for schema operations
                    await new MySqlCommand("SET FOREIGN_KEY_CHECKS=0;", destConn).ExecuteNonQueryAsync(token);

                    if (recreate)
                    {
                        var dropCmd = new MySqlCommand($"DROP TABLE IF EXISTS `{tableName}`", destConn);
                        await dropCmd.ExecuteNonQueryAsync(token);
                    }
                    else
                    {
                        // If we are not recreating, and table exists, we might skip or fail.
                        // We will check existence or just use IF NOT EXISTS.
                        // Simple approach: Replace "CREATE TABLE" with "CREATE TABLE IF NOT EXISTS"
                        if (!createSql.ToUpper().Contains("IF NOT EXISTS"))
                        {
                            createSql = Regex.Replace(createSql, "CREATE TABLE", "CREATE TABLE IF NOT EXISTS", RegexOptions.IgnoreCase);
                        }
                    }

                    if (noConstraints)
                    {
                        // Remove FOREIGN KEY constraints
                        // Pattern matches ", CONSTRAINT `name` FOREIGN KEY (...) REFERENCES ..."
                        // We handle potentially multi-line formatted SQL from SHOW CREATE TABLE
                        
                        // Regex to remove CONSTRAINT ... FOREIGN KEY ...
                        // We match `,\s*CONSTRAINT...` and replace with empty string.
                        // If it was the last line, we might leave a trailing comma from the previous line? 
                        // SHOW CREATE TABLE usually separates lines with commas.
                        // Valid SQL: (col1 int, col2 int) -- no trailing comma allowed before closing paren.
                        // So if we remove the last item, the previous item must lose its comma.
                        
                        // Strategy: Remove the constraint line(s). Then clean up trailing commas before closing paren.
                        
                        // 1. Remove CONSTRAINT lines
                        var fkRegex = new Regex(@",\s*CONSTRAINT\s+`?[^`\s]+`?\s+FOREIGN\s+KEY\s*\([^)]+\)\s*REFERENCES\s+`?[^`\s]+`?.*?(?=[,)])", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                        // The above regex is a bit simplistic for nested parens, but standard SHOW CREATE TABLE output is fairly regular.
                        // Better: standard output format is reliable.
                        // `  CONSTRAINT `fk` FOREIGN KEY (`c`) REFERENCES `t` (`c`)`
                        
                        createSql = Regex.Replace(createSql, @",\s*CONSTRAINT\s+`?[^`\s]+`?\s+FOREIGN\s+KEY.*?(?=(\r\n|\n|$))", "", RegexOptions.IgnoreCase);
                        
                        // Clean up potentially remaining trailing commas before the closing ')'
                        // Match comma followed by whitespace and closing paren
                        createSql = Regex.Replace(createSql, @",(\s*\))", "$1");
                    }

                    // Create Table
                    var createCmd = new MySqlCommand(createSql, destConn);
                    await createCmd.ExecuteNonQueryAsync(token);

                    // 3. Copy Data
                    if (copyData)
                    {
                        // Truncate if not recreating? Or just append?
                        // If we didn't recreate, we risk duplicates. 
                        // The prompt implies "Recreate" is default.
                        // If "Recreate" is OFF, we probably assume we just want to fill missing data or table structure.
                        // Let's assume safely: if Recreate is True, we are empty. If False, we might append or fail on PK.
                        // For this tool, let's keep it simple: BulkCopy sends data.

                        // Read from Source
                        using (var srcConn = new MySqlConnection(sourceConnStr))
                        {
                            // Important: Allow User Variables for potential complex fetches, and high timeout
                            var builder = new MySqlConnectionStringBuilder(sourceConnStr);
                            builder.DefaultCommandTimeout = 3600; // 1 hr for data read
                            
                            using (var sourceConnection = new MySqlConnection(builder.ConnectionString))
                            {
                                await sourceConnection.OpenAsync(token);
                                var selectCmd = new MySqlCommand($"SELECT * FROM `{tableName}`", sourceConnection);
                                // Using CommandBehavior.SequentialAccess for large data
                                using (var reader = await selectCmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, token))
                                {
                                    // Bulk Copy to Dest
                                    var bulkCopy = new MySqlBulkCopy(destConn);
                                    bulkCopy.DestinationTableName = $"`{tableName}`";
                                    bulkCopy.BulkCopyTimeout = 3600; 
                                    
                                    // Note: MySqlBulkCopy might need open connection
                                    await bulkCopy.WriteToServerAsync(reader, token);
                                }
                            }
                        }
                    }
                    
                    // Re-enable FK checks? Usually session scoped.
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Failed to copy table {tableName}", ex);
                _logger.Log("Continuing with next table...");
                // Do not throw, to allow continuing
            }
        }

        private async Task CopyViewAsync(string sourceConnStr, string destConnStr, string viewName, bool recreate, CancellationToken token)
        {
            try
            {
                string createSql = "";
                using (var srcConn = new MySqlConnection(sourceConnStr))
                {
                    await srcConn.OpenAsync(token);
                    var cmd = new MySqlCommand($"SHOW CREATE VIEW `{viewName}`", srcConn);
                    using var reader = await cmd.ExecuteReaderAsync(token);
                    if (await reader.ReadAsync(token))
                    {
                        createSql = reader.GetString(1);
                    }
                }

                using (var destConn = new MySqlConnection(destConnStr))
                {
                    await destConn.OpenAsync(token);
                    
                    if (recreate)
                    {
                        await new MySqlCommand($"DROP VIEW IF EXISTS `{viewName}`", destConn).ExecuteNonQueryAsync(token);
                    }
                    
                    // Views often have DEFINER=`user`@`host`. We might need to strip that so it works on dest.
                    // Pattern: CREATE ALGORITHM=UNDEFINED DEFINER=`root`@`localhost` SQL SECURITY DEFINER VIEW...
                    // We can just strip the DEFINER clause.
                    createSql = Regex.Replace(createSql, @"DEFINER=`[^`]+`@`[^`]+`", "DEFINER=CURRENT_USER");
                    
                    // If recreate is false, checking existence is harder for views. 
                    // Usually we just drop/create for views as they have no state.
                    // I will enforce Drop if Exists for views effectively by running the Create OR REPLACE if supported,
                    // or just Drop/Create if Recreate is checked. 
                    // Mysql syntax: CREATE OR REPLACE VIEW... is valid.
                    if (!createSql.ToUpper().Contains("OR REPLACE"))
                    {
                        createSql = Regex.Replace(createSql, "CREATE", "CREATE OR REPLACE", RegexOptions.IgnoreCase);
                    }

                    await new MySqlCommand(createSql, destConn).ExecuteNonQueryAsync(token);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Failed to copy view {viewName}", ex);
            }
        }
        public async Task GenerateScriptAsync(
            string sourceConnStr,
            string filePath,
            List<DbObject> objects,
            bool includeData,
            CancellationToken token)
        {
            using (var writer = new StreamWriter(filePath, false, Encoding.UTF8))
            {
                await writer.WriteLineAsync("-- MySQL Dump Generated by MysqlCopyTool");
                await writer.WriteLineAsync($"-- Generated: {DateTime.Now}");
                await writer.WriteLineAsync($"-- Host: {sourceConnStr}"); 
                await writer.WriteLineAsync("SET FOREIGN_KEY_CHECKS=0;");
                await writer.WriteLineAsync("SET SQL_MODE = \"NO_AUTO_VALUE_ON_ZERO\";");
                await writer.WriteLineAsync();

                var tables = objects.Where(o => o.Type != "VIEW").ToList();
                var views = objects.Where(o => o.Type == "VIEW").ToList();

                using (var conn = new MySqlConnection(sourceConnStr))
                {
                    await conn.OpenAsync(token);

                    // Tables
                    foreach (var table in tables)
                    {
                        if (token.IsCancellationRequested) break;
                        _logger.Log($"Scripting Table: {table.Name}...");
                        
                        // 1. Structure
                        await writer.WriteLineAsync($"-- Table structure for table `{table.Name}`");
                        await writer.WriteLineAsync($"DROP TABLE IF EXISTS `{table.Name}`;");
                        
                        try 
                        {
                            var cmd = new MySqlCommand($"SHOW CREATE TABLE `{table.Name}`", conn);
                            using (var reader = await cmd.ExecuteReaderAsync(token))
                            {
                                if (await reader.ReadAsync(token))
                                {
                                    string createSql = reader.GetString(1);
                                    await writer.WriteLineAsync(createSql + ";");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                             _logger.LogError($"Failed to get schema for {table.Name}", ex);
                             continue;
                        }
                        await writer.WriteLineAsync();

                        // 2. Data
                        if (includeData)
                        {
                            await writer.WriteLineAsync($"-- Dumping data for table `{table.Name}`");
                            await writer.WriteLineAsync($"LOCK TABLES `{table.Name}` WRITE;");
                            await writer.WriteLineAsync($"/*!40000 ALTER TABLE `{table.Name}` DISABLE KEYS */;");
                            
                            try
                            {
                                var dataCmd = new MySqlCommand($"SELECT * FROM `{table.Name}`", conn);
                                using (var dataReader = await dataCmd.ExecuteReaderAsync(token))
                                {
                                    var columnsCount = dataReader.FieldCount;
                                    var sb = new StringBuilder();
                                    bool isFirstRow = true;
                                    int batchSize = 0;
                                    
                                    while (await dataReader.ReadAsync(token))
                                    {
                                        if (isFirstRow || batchSize > 1000) 
                                        {
                                            if (!isFirstRow) 
                                            {
                                                await writer.WriteLineAsync(sb.ToString().TrimEnd(',') + ";");
                                                sb.Clear();
                                            }
                                            sb.Append($"INSERT INTO `{table.Name}` VALUES ");
                                            isFirstRow = false;
                                            batchSize = 0;
                                        }

                                        sb.Append("(");
                                        for (int i = 0; i < columnsCount; i++)
                                        {
                                            if (i > 0) sb.Append(",");
                                            
                                            if (dataReader.IsDBNull(i))
                                            {
                                                sb.Append("NULL");
                                            }
                                            else
                                            {
                                                var val = dataReader.GetValue(i);
                                                sb.Append(FormatSqlValue(val));
                                            }
                                        }
                                        sb.Append("),");
                                        batchSize++;
                                    }
                                    
                                    if (sb.Length > 0)
                                    {
                                        await writer.WriteLineAsync(sb.ToString().TrimEnd(',') + ";");
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                 _logger.LogError($"Failed to fetch data for {table.Name}", ex);
                            }

                            await writer.WriteLineAsync($"/*!40000 ALTER TABLE `{table.Name}` ENABLE KEYS */;");
                            await writer.WriteLineAsync("UNLOCK TABLES;");
                            await writer.WriteLineAsync();
                        }
                    }

                    // Views
                    foreach (var view in views)
                    {
                         if (token.IsCancellationRequested) break;
                         _logger.Log($"Scripting View: {view.Name}...");
                         
                         await writer.WriteLineAsync($"-- View structure for view `{view.Name}`");
                         await writer.WriteLineAsync($"DROP VIEW IF EXISTS `{view.Name}`;");
                         
                         try
                         {
                             var cmd = new MySqlCommand($"SHOW CREATE VIEW `{view.Name}`", conn);
                             using (var reader = await cmd.ExecuteReaderAsync(token))
                             {
                                if (await reader.ReadAsync(token))
                                {
                                    string createSql = reader.GetString(1);
                                    await writer.WriteLineAsync(createSql + ";");
                                }
                             }
                         }
                         catch(Exception ex)
                         {
                             _logger.LogError($"Failed to get schema for view {view.Name}", ex);
                         }
                         await writer.WriteLineAsync();
                    }
                }
                
                await writer.WriteLineAsync("SET FOREIGN_KEY_CHECKS=1;");
            }
        }

        private string FormatSqlValue(object value)
        {
            if (value == null) return "NULL";
            if (value is bool b) return b ? "1" : "0";
            if (value is string || value is char || value is Guid || value is TimeSpan)
            {
                 string s = value.ToString();
                 s = s.Replace("\\", "\\\\").Replace("'", "\\'"); 
                 return $"'{s}'";
            }
            if (value is DateTime dt)
            {
                return $"'{dt:yyyy-MM-dd HH:mm:ss.ffffff}'";
            }
            if (value is byte[] bytes)
            {
                return "0x" + BitConverter.ToString(bytes).Replace("-", "");
            }
            
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }
    }
}
