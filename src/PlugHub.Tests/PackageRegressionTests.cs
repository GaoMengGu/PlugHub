using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using PlugHub.Framework.Configuration;
using PlugHub.Framework.Discovery;
using PlugHub.Framework.Packages;
using PlugHub.Framework.Runtime;
using PlugHub.Framework.Settings;
using PlugHub.Framework.Sources;
using PlugHub.Manager.Settings.Rows;

namespace PlugHub.Tests
{
    internal static partial class Program
    {
        private static void QueuePreservesUnreadableData()
        {
            using var temp = TempDirectory.Create();
            var store = new PendingPackageOperationStore();
            var service = new PackageRepositoryService();
            var path = store.PathFor(temp.Path);
            var source = Path.Combine(temp.Path, "source");
            var package = PackageDescriptor(WriteRepositoryPackage(source, "V2.0.0", "new"), source, "module.repo");
            var installed = WriteRepositoryPackage(Path.Combine(temp.Path, "packages", "module.repo"), "V1.0.0", "old");
            var before = File.ReadAllText(installed);
            var invalidPath = PendingPackageOperation.Delete("module.repo", "module.repo", "bad\0path");
            var missingStaging = PendingPackageOperation.Update("module.repo", "module.repo", temp.Path, "");
            string Queue(PendingPackageOperation item) => new JavaScriptSerializer().Serialize(new { Operations = new[] { item } });
            foreach (var broken in new[] { "", "{", "{\"Operations\":[", "{}", "null", "{\"Operations\":null}", "{\"Operations\":[null]}",
                "{\"Operations\":[{}]}", Queue(invalidPath), Queue(missingStaging) })
            {
                WriteText(path, broken);
                Require(service.ApplyPendingOperations(temp.Path).Any(d => d.Code == "PH-PACKAGE-PENDING-QUEUE"), "queue error missing for " + broken);
                Require(!service.Update(temp.Path, package).Success && !service.Uninstall(temp.Path, package).Success,
                    "changes must stop before modifying installed data.");
                Require(File.ReadAllText(path) == broken && File.ReadAllText(installed) == before, "invalid queue and old manifest must survive.");
                Require(service.RefreshInstallState(temp.Path, package).PendingOperation == "unavailable", "unknown queue state must not look empty.");
            }
            WriteText(path, "{\"Operations\":[]}");
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Require(service.ApplyPendingOperations(temp.Path).Any(d => d.Code == "PH-PACKAGE-PENDING-QUEUE"), "a locked queue must be reported.");
            Require(!service.ApplyPendingOperations(temp.Path).Any() && File.Exists(path), "a valid empty queue needs no repair.");
        }

        private static void QueueConcurrentChanges()
        {
            using var temp = TempDirectory.Create();
            Parallel.For(0, 12, i => new PendingPackageOperationStore().AddOrReplace(temp.Path,
                PendingPackageOperation.Restart("p", "m" + i, temp.Path)));
            var store = new PendingPackageOperationStore();
            Require(store.Read(temp.Path).Select(item => item.ModuleId).Distinct().Count() == 12, "concurrent writes lost records.");
            Parallel.For(0, 6, i => new PendingPackageOperationStore().Remove(temp.Path, "p", "m" + i));
            Require(store.Read(temp.Path).Count == 6 && !Directory.EnumerateFiles(temp.Path, "*.tmp", SearchOption.AllDirectories).Any(), "removals must be atomic.");
        }

        private static void ConcurrentProcesses()
        {
            using var temp = TempDirectory.Create();
            var exe = typeof(Program).Assembly.Location;
            var mono = Type.GetType("Mono.Runtime") != null;
            var workers = Enumerable.Range(0, 4).Select(i => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = mono ? "mono" : exe,
                Arguments = (mono ? "\"" + exe + "\" " : string.Empty) + "--test-queue-worker " + i,
                WorkingDirectory = temp.Path,
                UseShellExecute = false
            })).ToArray();
            foreach (var worker in workers)
            {
                using (worker)
                    Require(worker.WaitForExit(30000) && worker.ExitCode == 0, "queue worker failed.");
            }
            Require(new PendingPackageOperationStore().Read(temp.Path).Select(item => item.ModuleId).Distinct().Count() == 20,
                "a second process overwrote pending recovery data.");
        }

        private static void LocalSourcesAgree()
        {
            using var temp = TempDirectory.Create();
            var folder = Path.Combine(temp.Path, "source", "sub");
            WritePackageManifest(Path.Combine(folder, "packages.json"), "nested");
            WritePackageManifest(Path.Combine(folder, "extra.packages.json"), "adjacent");
            var src = new ModuleSourceConfiguration { Type = "localFolder", Enabled = true, Path = "source", Id = "local" };
            var config = new FrameworkConfiguration { Modules = new ModulesConfiguration { ModuleSources = new List<ModuleSourceConfiguration> { src } } };
            var settings = new SettingsConfigurationStore(Path.Combine(temp.Path, "config"));
            foreach (var path in new[] { "", "packages.json", "sub/packages.json", "sub/extra.packages.json" })
            {
                src.ManifestPath = path;
                var ui = settings.LoadModuleDocuments(config).SelectMany(d => d.Modules.Modules).ToList();
                var runtime = new ModuleSourceResolver().Resolve(temp.Path, config.Modules);
                Require(ui.Count == (path.Contains("/") ? 1 : 2) && ui.Select(m => m.Id).SequenceEqual(runtime.Modules.Modules.Select(m => m.Id)),
                    "Manager and runtime disagree for " + path);
                Require(ui.Concat(runtime.Modules.Modules).All(m => SamePath(m.ResolvedBaseDirectory, folder)), "payloads must resolve beside their manifest.");
            }
            config.Modules.PackageDirectories.Add("source");
            Require(new ModuleSourceResolver().Resolve(temp.Path, config.Modules).Modules.Modules.Count == 2, "do not scan the same file twice.");
        }

        private static void SplitAssemblyRoundTrip()
        {
            using var temp = TempDirectory.Create();
            var source = Path.Combine(temp.Path, "source");
            var manifest = WriteRepositoryPackage(source, "V1.0.0", "module");
            var reader = new PackageManifestReader();
            Require(reader.TryReadManifest(manifest, out _, out var input), "read split fixture");
            input.Modules.Single().Features.Single().CommandAssembly = "bin/Commands.dll";
            new PackageManifestWriter().WritePackageManifest(manifest, input);
            WriteText(Path.Combine(source, "bin", "Commands.dll"), "commands");
            var result = new PackageRepositoryService().Install(temp.Path, PackageDescriptor(manifest, source, "module.repo"));
            Require(result.Success, result.Message);
            var store = new SettingsConfigurationStore(Path.Combine(temp.Path, "config"));
            var cfg = store.LoadConfiguration();
            var docs = store.LoadModuleDocuments(cfg);
            var doc = docs.Single(d => d.Modules.Modules.Any());
            var original = File.ReadAllText(doc.Path) + "\n";
            File.WriteAllText(doc.Path, original);
            store.Save(cfg, docs);
            Require(File.ReadAllText(doc.Path) == original, "unmodified packages must not be rewritten by layout saves.");
            doc.Modules.Modules.Single().Description = "edited";
            store.Save(cfg, docs);
            var resolved = new ModuleSourceResolver().Resolve(temp.Path, cfg.Modules);
            var feature = new ModuleDiscoveryService().Discover(temp.Path, resolved.Modules).Modules.Single().Features.Single();
            Require(File.ReadAllText(feature.CommandAssembly) == "commands", "install and Manager save must preserve the command DLL.");
        }

        private static void VersionOrdering()
        {
            string State(string version) => RepositoryPackageInstallState.Resolve(true, version, "V1.9.0", "", false, false);
            Require(State("1.9.0") == "已安装" && State("V1.10.0") == "可更新" && State("V1.8.0") == "本地版本较新", "version comparison must be numeric.");
            Require(State("broken") == "版本未知" && State("") == "版本未知", "unknown versions must not suggest updates.");
            using var temp = TempDirectory.Create();
            var service = new PackageRepositoryService();
            var source = Path.Combine(temp.Path, "source");
            var package = PackageDescriptor(WriteRepositoryPackage(source, "V2.0.0", "new"), source, "module.repo");
            Require(service.Install(temp.Path, package).Success, "install version fixture");
            WriteRepositoryPackage(source, "V1.0.0", "old");
            package.Version = "V3.0.0";
            package.InstalledVersion = "V2.0.0";
            Require(!service.Update(temp.Path, package).Success && !service.Downgrade(temp.Path, package).Success, "stale cache must not authorize downgrade.");
            package.Version = "V1.0.0";
            Require(service.Downgrade(temp.Path, package).Success && service.IsInstalled(temp.Path, package, out var version) && version == "V1.0.0",
                "confirmed version pair must install.");
        }

        private static void CompatibilityBounds()
        {
            var version = new Version(1, 5, 7, 0);
            Require(PackageVersions.Satisfies(version, ">=1.2 <2.0") == true && PackageVersions.Satisfies(version, ">1.5.7") == false, "boundary comparison");
            Require(PackageVersions.Satisfies(version, ">=1.5.7, <=V1.5.7") == true && PackageVersions.Satisfies(version, "n/a") == null, "malformed range");
            var cfg = new ModulesConfiguration { FrameworkVersionRange = ">=99.0.0" };
            cfg.Modules.Add(new ModuleConfiguration { Id = "future", AutoStart = true });
            cfg.Modules.Add(new ModuleConfiguration { Id = "bad", FrameworkVersionRange = ">=xyz" });
            cfg.Modules.Add(new ModuleConfiguration { Id = "override", FrameworkVersionRange = ">=1.0" });
            var discovered = new ModuleDiscoveryService().Discover(".", cfg);
            Require(discovered.Modules.Single().Id == "override" && discovered.Diagnostics.Count == 2, "incompatible modules cannot reach startup or command registration.");
        }

        private static void ManagerSessionStatus()
        {
            var row = new RepositoryPackageRow { ModuleId = "p", IsInstalled = true, InstalledVersion = "V1.0.0", Version = "1.0.0" };
            var observed = new HostModuleStatus { Id = "p", StartupRequested = true, Version = "unknown" };
            var session = new HostSessionStatus { Modules = { observed } };
            row.RefreshStatus(false, session);
            Require(row.RuntimeState == "宿主状态未知" && row.InstallState == "已安装", "an exited host cannot report a live module.");
            row.RefreshStatus(true, null);
            Require(row.RuntimeState == "宿主状态未知" && row.InstallState == "已安装", "missing status cannot imply a restart.");
            row.RefreshStatus(true, session);
            Require(row.RuntimeState.Contains("自启失败") && row.RuntimeState.Contains("无法比较") && row.InstallState == "已安装",
                "an unparseable version cannot establish that the host is out of date.");
            observed.Version = "V0.9.0";
            row.RefreshStatus(true, session);
            Require(row.InstallState == "已安装待重启" && row.RuntimeState.Contains(observed.Version), "a known older host version requires restart.");
        }

        private static void HostSessionIdentity()
        {
            using var temp = TempDirectory.Create();
            var pid = System.Diagnostics.Process.GetCurrentProcess().Id;
            var path = Path.Combine(temp.Path, "runtime-cache", "host-" + pid + ".json");
            Require(HostSessionStatus.Read(temp.Path, pid) == null, "missing session must be unknown.");
            WriteText(path, new JavaScriptSerializer().Serialize(new HostSessionStatus { ProcessId = pid, StartUtcTicks = 1, Active = true }));
            Require(HostSessionStatus.Read(temp.Path, pid) == null, "a reused PID must not identify a previous session.");
            WriteText(path, "{");
            Require(HostSessionStatus.Read(temp.Path, pid) == null, "unreadable session must be unknown.");
        }
    }
}
