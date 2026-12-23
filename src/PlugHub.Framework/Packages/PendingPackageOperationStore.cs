using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace PlugHub.Framework.Packages
{
    public sealed class PendingPackageOperationStore
    {
        private const string PendingOperationsFileName = "pending-operations.json";

        // File locks are process-scoped on Unix. Serialize threads too, including nested store calls.
        private static readonly object LocalGate = new object();
        private static string? _lockedPath;

        internal T Exclusive<T>(string baseDirectory, Func<T> action)
        {
            var path = PathFor(baseDirectory) + ".lock";
            if (!Monitor.TryEnter(LocalGate, TimeSpan.FromSeconds(5)))
                throw new IOException("待重启队列正忙，请稍后重试。");
            try
            {
                if (string.Equals(_lockedPath, path, StringComparison.OrdinalIgnoreCase)) return action();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // Keep a stable lock file across atomic replacements of the JSON document.
                using var gate = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (true)
                {
                    try { gate.Lock(0, 1); break; }
                    catch (IOException) when (timer.Elapsed < TimeSpan.FromSeconds(5)) { Thread.Sleep(25); }
                }
                var previous = _lockedPath;
                _lockedPath = path;
                try { return action(); }
                finally { _lockedPath = previous; }
            }
            finally { Monitor.Exit(LocalGate); }
        }

        public IReadOnlyList<PendingPackageOperation> Read(string baseDirectory)
        {
            var path = PathFor(baseDirectory);
            string text;
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true)))
                    text = reader.ReadToEnd();
            }
            catch (FileNotFoundException) { return Array.Empty<PendingPackageOperation>(); }
            catch (DirectoryNotFoundException) { return Array.Empty<PendingPackageOperation>(); }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Text.DecoderFallbackException)
            {
                throw new IOException("无法读取待重启队列，已保留原文件。", ex);
            }

            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var root = serializer.Deserialize<Dictionary<string, object>>(text);
                if (root == null || !root.Any(pair => string.Equals(pair.Key, "operations", StringComparison.OrdinalIgnoreCase)
                        && pair.Value is System.Collections.IList))
                    throw new InvalidOperationException();
                var operations = serializer.Deserialize<PendingPackageOperationsDocument>(text).Operations;
                Validate(operations);
                return operations;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException ||
                ex is FormatException || ex is InvalidCastException || ex is OverflowException || ex is NullReferenceException ||
                ex is NotSupportedException || ex is PathTooLongException)
            {
                throw new IOException("待重启队列格式错误，已保留原文件。请检查 pending-operations.json。", ex);
            }
        }

        private static void Validate(IReadOnlyList<PendingPackageOperation> operations)
        {
            if (operations == null || operations.Any(item => item == null || string.IsNullOrWhiteSpace(item.Operation)
                || string.IsNullOrWhiteSpace(item.PackageId) || item.ManifestBackups == null
                || item.ManifestBackups.Any(backup => backup == null || string.IsNullOrWhiteSpace(backup.ManifestPath)
                    || string.IsNullOrWhiteSpace(backup.Content))))
                throw new InvalidOperationException("待重启队列缺少操作或恢复信息。");

            // Reject malformed paths before applying any record or attempting a partial restore.
            foreach (var item in operations)
            {
                var update = string.Equals(item.Operation, "update", StringComparison.OrdinalIgnoreCase);
                if (update || string.Equals(item.Operation, "delete", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(item.ModuleId) || string.IsNullOrWhiteSpace(item.InstallDirectory)
                        || (update && string.IsNullOrWhiteSpace(item.StagingDirectory)))
                        throw new InvalidOperationException("待重启队列缺少模块或目录信息。");
                    Path.GetFullPath(item.InstallDirectory);
                    if (update) Path.GetFullPath(item.StagingDirectory);
                }
                foreach (var backup in item.ManifestBackups) Path.GetFullPath(backup.ManifestPath);
            }
        }

        public PendingPackageOperation? Find(string baseDirectory, string packageId, string moduleId)
        {
            return Read(baseDirectory)
                .FirstOrDefault(operation => MatchesExact(operation, packageId, moduleId));
        }

        public void AddOrReplace(string baseDirectory, PendingPackageOperation operation)
        {
            if (operation == null) throw new ArgumentNullException(nameof(operation));

            Exclusive(baseDirectory, () =>
            {
                var operations = Read(baseDirectory)
                    .Where(item => !MatchesReplacementKey(item, operation.PackageId, operation.ModuleId)).ToList();
                operations.Add(operation);
                return Persist(baseDirectory, operations);
            });
        }

        public void Remove(string baseDirectory, string packageId, string moduleId)
        {
            Exclusive(baseDirectory, () =>
            {
                var original = Read(baseDirectory);
                var operations = original.Where(item => !MatchesExact(item, packageId, moduleId)).ToList();
                return operations.Count != original.Count && Persist(baseDirectory, operations);
            });
        }

        public void Write(string baseDirectory, IReadOnlyList<PendingPackageOperation> operations)
        {
            Exclusive(baseDirectory, () =>
            {
                Read(baseDirectory); // Never overwrite an unreadable document, even with an empty list.
                return Persist(baseDirectory, operations);
            });
        }

        private bool Persist(string baseDirectory, IReadOnlyList<PendingPackageOperation> operations)
        {
            Validate(operations);
            var path = PathFor(baseDirectory);
            if (operations.Count == 0)
            {
                if (File.Exists(path)) File.Delete(path);
            }
            else
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                AtomicTextFile.Write(path, serializer.Serialize(new PendingPackageOperationsDocument { Operations = operations.ToList() }));
            }
            return true;
        }

        public string PathFor(string baseDirectory)
        {
            if (string.IsNullOrWhiteSpace(baseDirectory)) throw new ArgumentException("Base directory is required.", nameof(baseDirectory));

            return Path.GetFullPath(Path.Combine(baseDirectory, "repository-cache", ".package-install", PendingOperationsFileName));
        }

        internal static bool MatchesExact(PendingPackageOperation operation, string packageId, string moduleId)
        {
            if (operation == null) return false;
            if (!string.Equals(operation.PackageId, packageId, StringComparison.OrdinalIgnoreCase)) return false;

            return string.Equals(operation.ModuleId, moduleId, StringComparison.OrdinalIgnoreCase);
        }

        private static bool MatchesReplacementKey(PendingPackageOperation operation, string packageId, string moduleId)
        {
            if (operation == null) return false;
            if (!string.Equals(operation.PackageId, packageId, StringComparison.OrdinalIgnoreCase)) return false;
            if (string.IsNullOrWhiteSpace(moduleId)) return true;

            return string.Equals(operation.ModuleId, moduleId, StringComparison.OrdinalIgnoreCase);
        }
    }
}
