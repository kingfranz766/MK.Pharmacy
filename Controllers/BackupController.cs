using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace MK.Pharmacy.Controllers
{
    public class BackupController : Controller
    {
        private readonly IConfiguration _configuration;
        private readonly string _connectionString;
        private readonly string _backupPath;
        private readonly string _backupHistoryFile;

        // Custom BackupInfo class to replace FileInfo
        public class BackupInfo
        {
            public string FullName { get; set; }
            public string Name { get; set; }
            public DateTime LastWriteTime { get; set; }
            public long Length { get; set; }
            public bool IsLocalFile { get; set; }
            public string BackupType { get; set; } // "SQL Server" or "Local Upload"
        }

        public BackupController(IConfiguration configuration)
        {
            _configuration = configuration;
            _connectionString = _configuration.GetConnectionString("DefaultConnectionString");

            // We'll store uploaded/downloaded files in App_Data
            _backupPath = Path.Combine(Directory.GetCurrentDirectory(), "App_Data", "Backups");
            _backupHistoryFile = Path.Combine(_backupPath, "backup_history.txt");

            // Ensure backup directory exists for uploads/downloads
            EnsureBackupDirectoryExists();
        }

        public IActionResult Index()
        {
            try
            {
                // Get list of available backups (both SQL Server and local)
                var allBackups = GetAllBackups();

                // Get SQL Server backup path for display
                var sqlBackupPath = GetSqlServerBackupPath();
                ViewBag.SqlBackupPath = sqlBackupPath;
                ViewBag.LocalBackupPath = _backupPath;

                return View(allBackups);
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = $"Could not access backup information. Error: {ex.Message.Split('.')[0]}";
                return View(new List<BackupInfo>());
            }
        }

        [HttpPost]
        public async Task<IActionResult> CreateBackup()
        {
            try
            {
                var databaseName = GetDatabaseName();
                var timestamp = DateTime.Now.ToString("MMM_dd_yyyy_HHmm");
                var backupFileName = $"{databaseName}_Backup_{timestamp}.bak";

                using (var connection = new SqlConnection(_connectionString))
                {
                    await connection.OpenAsync();

                    // Use just the filename - SQL Server will use its default location
                    var query = $"BACKUP DATABASE [{databaseName}] TO DISK = '{backupFileName}'";

                    using var command = new SqlCommand(query, connection);
                    command.CommandTimeout = 300;

                    await command.ExecuteNonQueryAsync();
                }

                // Record this backup in our history file
                RecordBackupInHistory(backupFileName, DateTime.Now);

                TempData["SuccessMessage"] = $"Pharmacy data has been successfully backed up. File: {backupFileName}";
                return RedirectToAction("Index");
            }
            catch (SqlException ex)
            {
                TempData["ErrorMessage"] = $"Could not create backup. Error: {ex.Message}";
                return RedirectToAction("Index");
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = $"Backup process failed. Error: {ex.Message.Split('.')[0]}";
                return RedirectToAction("Index");
            }
        }

        [HttpPost]
        public async Task<IActionResult> RestoreBackup(string fileName)
        {
            try
            {
                if (string.IsNullOrEmpty(fileName))
                {
                    TempData["ErrorMessage"] = "Please select a backup file to restore from";
                    return RedirectToAction("Index");
                }

                string backupFilePath;

                // Check if it's a local uploaded file
                var localFilePath = Path.Combine(_backupPath, fileName);
                if (System.IO.File.Exists(localFilePath))
                {
                    // It's a local uploaded file
                    backupFilePath = localFilePath;
                }
                else
                {
                    // It's a SQL Server backup file - use just the filename
                    backupFilePath = fileName;
                }

                var databaseName = GetDatabaseName();

                // Switch to master database for restore operation
                var masterConnectionString = GetMasterConnectionString();

                using (var connection = new SqlConnection(masterConnectionString))
                {
                    await connection.OpenAsync();

                    // Set database to single user mode
                    await SetDatabaseSingleUserMode(connection, databaseName);

                    try
                    {
                        // Restore database
                        var restoreQuery = $@"
                            RESTORE DATABASE [{databaseName}] 
                            FROM DISK = @backupPath
                            WITH REPLACE, RECOVERY";

                        using var command = new SqlCommand(restoreQuery, connection);
                        command.Parameters.AddWithValue("@backupPath", backupFilePath);
                        command.CommandTimeout = 600;

                        await command.ExecuteNonQueryAsync();

                        TempData["SuccessMessage"] = $"Pharmacy data has been successfully restored from backup: {fileName}";
                    }
                    finally
                    {
                        // Always try to set back to multi-user mode
                        await SetDatabaseMultiUserMode(connection, databaseName);
                    }
                }

                return RedirectToAction("Index");
            }
            catch (SqlException ex)
            {
                TempData["ErrorMessage"] = $"Could not restore data. Error: {ex.Message}";
                return RedirectToAction("Index");
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = $"Restore process failed. Error: {ex.Message.Split('.')[0]}";
                return RedirectToAction("Index");
            }
        }

        [HttpPost]
        public IActionResult DeleteBackup(string fileName)
        {
            try
            {
                // First check if it's a local file
                var localFilePath = Path.Combine(_backupPath, fileName);

                if (System.IO.File.Exists(localFilePath))
                {
                    // Delete local file
                    System.IO.File.Delete(localFilePath);

                    // Remove from history file
                    RemoveBackupFromHistory(fileName);

                    TempData["SuccessMessage"] = $"Local backup file has been deleted: {fileName}";
                }
                else
                {
                    // Try to delete from SQL Server backup location
                    TempData["ErrorMessage"] = "Note: SQL Server backups cannot be deleted from this interface. Please contact your database administrator.";
                }

                return RedirectToAction("Index");
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = $"Could not delete backup. Error: {ex.Message.Split('.')[0]}";
                return RedirectToAction("Index");
            }
        }

        private string GetDatabaseName()
        {
            var builder = new SqlConnectionStringBuilder(_connectionString);
            return builder.InitialCatalog;
        }

        private string GetMasterConnectionString()
        {
            var builder = new SqlConnectionStringBuilder(_connectionString);
            builder.InitialCatalog = "master";
            return builder.ConnectionString;
        }

        private async Task SetDatabaseSingleUserMode(SqlConnection connection, string databaseName)
        {
            var setSingleUserQuery = $@"
                IF EXISTS (SELECT * FROM sys.databases WHERE name = '{databaseName}' AND state = 0)
                BEGIN
                    ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                END";

            using var command = new SqlCommand(setSingleUserQuery, connection);
            command.CommandTimeout = 30;
            await command.ExecuteNonQueryAsync();
        }

        private async Task SetDatabaseMultiUserMode(SqlConnection connection, string databaseName)
        {
            var setMultiUserQuery = $@"
                IF EXISTS (SELECT * FROM sys.databases WHERE name = '{databaseName}')
                BEGIN
                    ALTER DATABASE [{databaseName}] SET MULTI_USER;
                END";

            using var command = new SqlCommand(setMultiUserQuery, connection);
            command.CommandTimeout = 30;
            await command.ExecuteNonQueryAsync();
        }

        [HttpPost]
        public IActionResult DownloadBackup(string fileName)
        {
            try
            {
                // First check if it's a local uploaded file
                var localFilePath = Path.Combine(_backupPath, fileName);

                if (System.IO.File.Exists(localFilePath))
                {
                    // Download local file
                    var fileBytes = System.IO.File.ReadAllBytes(localFilePath);
                    return File(fileBytes, "application/octet-stream", fileName);
                }
                else
                {
                    TempData["ErrorMessage"] = "Note: SQL Server backups cannot be downloaded from this interface. They are stored in the SQL Server backup directory.";
                    return RedirectToAction("Index");
                }
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = $"Could not download backup. Error: {ex.Message.Split('.')[0]}";
                return RedirectToAction("Index");
            }
        }

        [HttpPost]
        public IActionResult UploadBackup(IFormFile backupFile)
        {
            try
            {
                // Ensure backup directory exists
                EnsureBackupDirectoryExists();

                if (backupFile == null || backupFile.Length == 0)
                {
                    TempData["ErrorMessage"] = "Please select a file to upload";
                    return RedirectToAction("Index");
                }

                if (Path.GetExtension(backupFile.FileName).ToLower() != ".bak")
                {
                    TempData["ErrorMessage"] = "Only backup files (.bak) are allowed";
                    return RedirectToAction("Index");
                }

                var filePath = Path.Combine(_backupPath, backupFile.FileName);

                // Ensure unique filename if already exists
                if (System.IO.File.Exists(filePath))
                {
                    var timestamp = DateTime.Now.ToString("MMM_dd_yyyy_HHmm");
                    var fileNameWithoutExt = Path.GetFileNameWithoutExtension(backupFile.FileName);
                    var extension = Path.GetExtension(backupFile.FileName);
                    var newFileName = $"{fileNameWithoutExt}_{timestamp}{extension}";
                    filePath = Path.Combine(_backupPath, newFileName);
                }

                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    backupFile.CopyTo(stream);
                }

                TempData["SuccessMessage"] = $"Backup uploaded successfully: {Path.GetFileName(filePath)}";
                return RedirectToAction("Index");
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = $"Upload failed. Error: {ex.Message.Split('.')[0]}";
                return RedirectToAction("Index");
            }
        }

        private void EnsureBackupDirectoryExists()
        {
            try
            {
                if (!Directory.Exists(_backupPath))
                {
                    Directory.CreateDirectory(_backupPath);
                }
            }
            catch (Exception ex)
            {
                throw new Exception($"Cannot create backup folder at {_backupPath}. Error: {ex.Message}");
            }
        }

        private string GetSqlServerBackupPath()
        {
            try
            {
                using (var connection = new SqlConnection(_connectionString))
                {
                    connection.Open();
                    var query = @"SELECT SERVERPROPERTY('InstanceDefaultBackupPath') as BackupPath";

                    using var command = new SqlCommand(query, connection);
                    var result = command.ExecuteScalar();

                    return result?.ToString() ?? @"C:\Program Files\Microsoft SQL Server\MSSQL\Backup";
                }
            }
            catch
            {
                return "SQL Server default backup location";
            }
        }

        private List<BackupInfo> GetAllBackups()
        {
            var allBackups = new List<BackupInfo>();

            try
            {
                // 1. Get SQL Server backups from history file (not from msdb)
                var sqlBackups = GetSqlServerBackupsFromHistory();
                allBackups.AddRange(sqlBackups);

                // 2. Get local uploaded files
                EnsureBackupDirectoryExists();
                var localFiles = Directory.GetFiles(_backupPath, "*.bak")
                                         .Where(f => !f.EndsWith("backup_history.txt")) // Exclude history file
                                         .Select(f => new FileInfo(f))
                                         .Select(f => new BackupInfo
                                         {
                                             FullName = f.FullName,
                                             Name = f.Name,
                                             LastWriteTime = f.LastWriteTime,
                                             Length = f.Length,
                                             IsLocalFile = true,
                                             BackupType = "Local Upload"
                                         })
                                         .OrderByDescending(f => f.LastWriteTime)
                                         .ToList();

                allBackups.AddRange(localFiles);
            }
            catch (Exception ex)
            {
                // Log error but continue
                Console.WriteLine($"Error getting backups: {ex.Message}");
            }

            return allBackups.OrderByDescending(b => b.LastWriteTime).ToList();
        }

        private List<BackupInfo> GetSqlServerBackupsFromHistory()
        {
            var backups = new List<BackupInfo>();

            try
            {
                if (System.IO.File.Exists(_backupHistoryFile))
                {
                    var lines = System.IO.File.ReadAllLines(_backupHistoryFile);
                    foreach (var line in lines)
                    {
                        var parts = line.Split('|');
                        if (parts.Length >= 2)
                        {
                            var fileName = parts[0].Trim();
                            var backupDate = DateTime.Parse(parts[1].Trim());

                            // Use a default size for SQL Server backups
                            backups.Add(new BackupInfo
                            {
                                FullName = fileName,
                                Name = fileName,
                                LastWriteTime = backupDate,
                                Length = 10485760, // 10MB default size
                                IsLocalFile = false,
                                BackupType = "SQL Server"
                            });
                        }
                    }
                }
            }
            catch
            {
                // If we can't read history, return empty list
            }

            return backups;
        }

        private void RecordBackupInHistory(string fileName, DateTime backupDate)
        {
            try
            {
                EnsureBackupDirectoryExists();

                var historyEntry = $"{fileName}|{backupDate:yyyy-MM-dd HH:mm:ss}";

                if (!System.IO.File.Exists(_backupHistoryFile))
                {
                    System.IO.File.WriteAllText(_backupHistoryFile, historyEntry);
                }
                else
                {
                    // Read existing entries
                    var existingEntries = System.IO.File.ReadAllLines(_backupHistoryFile).ToList();

                    // Check if this backup already exists
                    if (!existingEntries.Any(e => e.StartsWith(fileName + "|")))
                    {
                        // Add new entry at the beginning
                        existingEntries.Insert(0, historyEntry);

                        // Keep only last 50 entries to avoid file getting too large
                        if (existingEntries.Count > 50)
                        {
                            existingEntries = existingEntries.Take(50).ToList();
                        }

                        System.IO.File.WriteAllLines(_backupHistoryFile, existingEntries);
                    }
                }
            }
            catch
            {
                // Silently fail - history tracking is not critical
            }
        }

        private void RemoveBackupFromHistory(string fileName)
        {
            try
            {
                if (System.IO.File.Exists(_backupHistoryFile))
                {
                    var entries = System.IO.File.ReadAllLines(_backupHistoryFile)
                                               .Where(e => !e.StartsWith(fileName + "|"))
                                               .ToArray();

                    System.IO.File.WriteAllLines(_backupHistoryFile, entries);
                }
            }
            catch
            {
                // Silently fail
            }
        }
    }
}