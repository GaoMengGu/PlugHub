using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using PlugHub.Framework.Diagnostics;

namespace PlugHub.Framework.Runtime
{
    // Only the Revit entry point and command dispatcher publish observations. Manager reads them.
    public sealed class HostSessionStatus
    {
        public int ProcessId { get; set; }
        public long StartUtcTicks { get; set; }
        public string RecordedUtc { get; set; } = string.Empty;
        public string FrameworkVersion { get; set; } = string.Empty;
        public bool Active { get; set; }
        public List<HostModuleStatus> Modules { get; set; } = new List<HostModuleStatus>();

        private static string FilePath(string root, int pid) =>
            Path.Combine(root, "runtime-cache", "host-" + pid + ".json");

        public static HostSessionStatus? Read(string root, int pid)
        {
            if (pid <= 0) return null;
            try
            {
                using var host = Process.GetProcessById(pid);
                var status = new JavaScriptSerializer().Deserialize<HostSessionStatus>(File.ReadAllText(FilePath(root, pid)));
                if (status == null || !status.Active || host.HasExited || status.ProcessId != pid ||
                    status.StartUtcTicks != host.StartTime.ToUniversalTime().Ticks || status.Modules == null ||
                    status.Modules.Any(module => module == null || string.IsNullOrWhiteSpace(module.Id))) return null;
                return status;
            }
            catch (Exception) { return null; } // Missing, unreadable, or stale observations are unknown.
        }

        public HostModuleStatus? Find(string id) =>
            Modules.FirstOrDefault(module => string.Equals(module.Id, id, StringComparison.OrdinalIgnoreCase));

        public void Publish(string root, FrameworkRuntimeSnapshot snapshot, IEnumerable<string> started)
        {
            var successes = new HashSet<string>(started, StringComparer.OrdinalIgnoreCase);
            Modules = snapshot.StartupModules.Select(module => new HostModuleStatus
            {
                Id = module.Id,
                Version = module.Version,
                StartupRequested = module.AutoStart || !string.IsNullOrWhiteSpace(module.StartupConfigurationError),
                Started = successes.Contains(module.Id)
            }).ToList();
            FrameworkVersion = typeof(HostSessionStatus).Assembly.GetName().Version.ToString();
            Active = true;
            Save(root);
        }

        public void RecordCommand(string root, string id, bool created)
        {
            var module = Find(id);
            if (!Active || module == null || module.CommandCreated == created) return;
            module.CommandCreated = created;
            Save(root);
        }

        public void Close(string root)
        {
            if (!Active) return;
            Active = false;
            Save(root);
        }

        private void Save(string root)
        {
            try
            {
                using var host = Process.GetCurrentProcess();
                ProcessId = host.Id;
                StartUtcTicks = host.StartTime.ToUniversalTime().Ticks;
                RecordedUtc = DateTime.UtcNow.ToString("o");
                AtomicTextFile.Write(FilePath(root, ProcessId), new JavaScriptSerializer().Serialize(this));
            }
            catch (Exception ex)
            {
                new PlugHubLogger().Error(root, "PH-HOST-STATUS", string.Empty, string.Empty, "HostSessionStatus.Save",
                    "无法记录当前 Revit 会话状态。", ex);
            }
        }
    }

    public sealed class HostModuleStatus
    {
        public string Id { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public bool StartupRequested { get; set; }
        public bool Started { get; set; }
        public bool? CommandCreated { get; set; }

        public string Describe()
        {
            var startup = Started ? "自启成功" : StartupRequested ? "自启失败" : "已注册";
            if (!CommandCreated.HasValue) return startup;
            return startup + (CommandCreated.Value ? " · 命令已加载" : " · 命令加载失败");
        }
    }
}
