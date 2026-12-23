using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using PlugHub.Contracts.Modules;
using PlugHub.Framework.Configuration;

namespace PlugHub.Framework.Sources
{
    public sealed class ModuleSourceResolver
    {
        private const string DefaultPackageManifestName = "packages.json";
        private const string AdjacentPackageManifestPattern = "*.packages.json";

        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer();

        public ModuleSourceResolutionResult Resolve(string baseDirectory, ModulesConfiguration modules)
        {
            if (string.IsNullOrWhiteSpace(baseDirectory)) throw new ArgumentException("Base directory is required.", nameof(baseDirectory));
            if (modules == null) throw new ArgumentNullException(nameof(modules));

            var diagnostics = new List<DiagnosticMessage>();
            var resolved = CloneModules(modules);

            foreach (var entry in EnumerateManifests(baseDirectory, modules, diagnostics))
            {
                try
                {
                    if (!TryReadPlugHubManifest(entry.Path, out var manifest, out var error))
                    {
                        if (entry.Explicit) AddSourceDiagnostic(diagnostics, entry.Id, "PH-SOURCE-MANIFEST", error);
                        continue;
                    }

                    foreach (var module in manifest.Modules ?? new List<ModuleConfiguration>())
                    {
                        if (string.IsNullOrWhiteSpace(module.SourceId)) module.SourceId = entry.Id;
                        module.ResolvedBaseDirectory = Path.GetDirectoryName(entry.Path) ?? baseDirectory;
                        resolved.Modules.Add(module);
                    }
                }
                catch (Exception ex)
                {
                    AddSourceDiagnostic(diagnostics, entry.Id, "PH-SOURCE-MANIFEST", ex.Message);
                }
            }
            return new ModuleSourceResolutionResult(resolved, diagnostics);
        }

        internal static IEnumerable<(string Path, string Id, bool Explicit)> EnumerateManifests(
            string baseDirectory, ModulesConfiguration modules, ICollection<DiagnosticMessage> diagnostics)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var directories = (modules.PackageDirectories ?? new List<string>())
                .Select(path => new ModuleSourceConfiguration { Path = path, Id = path });
            var local = (modules.ModuleSources ?? new List<ModuleSourceConfiguration>())
                .Where(source => source.Enabled && string.Equals(source.Type, "localFolder", StringComparison.OrdinalIgnoreCase));
            foreach (var item in directories.Select(source => (Source: source, Local: false))
                .Concat(local.Select(source => (Source: source, Local: true))))
            {
                var source = item.Source;
                var named = (source.ManifestPath ?? string.Empty).Trim();
                var single = named.Length > 0 && !string.Equals(named, DefaultPackageManifestName, StringComparison.OrdinalIgnoreCase);
                string[] files;
                string directory;
                try
                {
                    directory = Path.GetFullPath(ResolvePath(baseDirectory, source.Path));
                    if (!Directory.Exists(directory))
                    {
                        AddSourceDiagnostic(diagnostics, source.Id, "PH-SOURCE-MISSING", "Package directory was not found: " + directory);
                        continue;
                    }
                    files = single ? new[] { ResolveManifestPath(directory, named) } : FindModuleManifests(directory).ToArray();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
                {
                    AddSourceDiagnostic(diagnostics, source.Id, "PH-SOURCE-MANIFEST", ex.Message);
                    continue;
                }
                if (files.Length == 0 && item.Local)
                    AddSourceDiagnostic(diagnostics, source.Id, "PH-SOURCE-MANIFEST", "No package manifest in " + directory);

                foreach (var file in files)
                {
                    if (string.IsNullOrEmpty(file) || !IsOutsideGitDirectory(file) || !File.Exists(file))
                    {
                        AddSourceDiagnostic(diagnostics, source.Id, "PH-SOURCE-MANIFEST", "Invalid or missing manifest: " + named);
                        continue;
                    }
                    if (!seen.Add(file)) continue;
                    var id = item.Local ? source.Id : "directory:" + Path.GetFileName(Path.GetDirectoryName(file));
                    yield return (file, id, single);
                }
            }
        }

        private static IEnumerable<string> FindModuleManifests(string sourceDirectory)
        {
            var rootManifest = Path.Combine(sourceDirectory, DefaultPackageManifestName);
            if (File.Exists(rootManifest) && IsOutsideGitDirectory(rootManifest))
            {
                yield return rootManifest;
            }

            var manifests = Directory.GetFiles(sourceDirectory, DefaultPackageManifestName, SearchOption.AllDirectories)
                .Concat(Directory.GetFiles(sourceDirectory, AdjacentPackageManifestPattern, SearchOption.AllDirectories))
                .Where(path => !string.Equals(path, rootManifest, StringComparison.OrdinalIgnoreCase))
                .Where(IsOutsideGitDirectory)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase);

            foreach (var manifest in manifests)
            {
                yield return manifest;
            }
        }

        private static bool IsOutsideGitDirectory(string path)
        {
            return path.IndexOf(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) < 0;
        }

        private bool TryReadPlugHubManifest(string manifestPath, out ModulesConfiguration modules, out string error)
        {
            modules = new ModulesConfiguration();
            error = string.Empty;

            var text = File.ReadAllText(manifestPath);
            var root = _serializer.Deserialize<Dictionary<string, object>>(text);
            if (root == null || !ContainsKey(root, "schemaVersion") || !ContainsKey(root, "modules"))
            {
                error = "Manifest is not a PlugHub packages manifest: " + manifestPath;
                return false;
            }

            modules = PackageManifestDefaults.ReadModules(root);
            NormalizeRepositoryModuleDefaults(root, modules);
            PushRootCompatibilityToModules(modules);
            return true;
        }

        private static void NormalizeRepositoryModuleDefaults(Dictionary<string, object> root, ModulesConfiguration modules)
        {
            PackageManifestDefaults.NormalizeRuntimeFields(root, modules);
        }

        private static void PushRootCompatibilityToModules(ModulesConfiguration modules)
        {
            foreach (var module in modules.Modules ?? new List<ModuleConfiguration>())
            {
                if ((module.RevitVersions == null || module.RevitVersions.Count == 0) && modules.RevitVersions != null)
                {
                    module.RevitVersions = new List<string>(modules.RevitVersions);
                }

                if (string.IsNullOrWhiteSpace(module.FrameworkVersionRange))
                {
                    module.FrameworkVersionRange = modules.FrameworkVersionRange ?? string.Empty;
                }
            }
        }

        private static ModulesConfiguration CloneModules(ModulesConfiguration modules)
        {
            return new ModulesConfiguration
            {
                SchemaVersion = modules.SchemaVersion,
                IndexVersion = modules.IndexVersion,
                RevitVersions = new List<string>(modules.RevitVersions ?? new List<string>()),
                FrameworkVersionRange = modules.FrameworkVersionRange,
                PackageDirectories = new List<string>(modules.PackageDirectories ?? new List<string>()),
                ModuleSources = (modules.ModuleSources ?? new List<ModuleSourceConfiguration>())
                    .Select(source => new ModuleSourceConfiguration
                    {
                        Id = source.Id,
                        Type = source.Type,
                        Path = source.Path,
                        Repository = source.Repository,
                        Ref = source.Ref,
                        ManifestPath = source.ManifestPath,
                        Enabled = source.Enabled
                    })
                    .ToList(),
                Repositories = (modules.Repositories ?? new List<PackageRepositoryConfiguration>())
                    .Select(repository => new PackageRepositoryConfiguration
                    {
                        Id = repository.Id,
                        DisplayName = repository.DisplayName,
                        Provider = repository.Provider,
                        Visibility = repository.Visibility,
                        Repository = repository.Repository,
                        Ref = repository.Ref,
                        ManifestPath = repository.ManifestPath,
                        ApiKey = repository.ApiKey,
                        EncryptedApiKey = repository.EncryptedApiKey,
                        ApiKeyProtection = repository.ApiKeyProtection,
                        Enabled = repository.Enabled
                    })
                    .ToList(),
                ConflictPolicy = modules.ConflictPolicy ?? new ConflictPolicyConfiguration(),
                Modules = new List<ModuleConfiguration>(modules.Modules ?? new List<ModuleConfiguration>())
            };
        }

        private static string ResolvePath(string baseDirectory, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return baseDirectory;
            return Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(baseDirectory, path));
        }

        private static string ResolveManifestPath(string sourceDirectory, string manifestPath)
        {
            var fullSourceDirectory = Path.GetFullPath(sourceDirectory);
            var fullManifestPath = Path.GetFullPath(Path.Combine(fullSourceDirectory, manifestPath ?? string.Empty));
            return IsUnderDirectory(fullSourceDirectory, fullManifestPath) ? fullManifestPath : string.Empty;
        }

        private static bool IsUnderDirectory(string parentDirectory, string childPath)
        {
            var parent = Path.GetFullPath(parentDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var child = Path.GetFullPath(childPath);
            return child.StartsWith(parent, StringComparison.OrdinalIgnoreCase);
        }

        private static void AddSourceDiagnostic(ICollection<DiagnosticMessage> diagnostics, string sourceId, string code, string message)
        {
            diagnostics.Add(new DiagnosticMessage
            {
                ModuleId = sourceId ?? string.Empty,
                Severity = DiagnosticSeverity.Warning,
                Code = code ?? string.Empty,
                Message = message ?? string.Empty
            });
        }

        private static bool ContainsKey(Dictionary<string, object> source, string key)
        {
            return source.Keys.Any(item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase));
        }

    }

    public sealed class ModuleSourceResolutionResult
    {
        public ModuleSourceResolutionResult(ModulesConfiguration modules, IReadOnlyList<DiagnosticMessage> diagnostics)
        {
            Modules = modules ?? throw new ArgumentNullException(nameof(modules));
            Diagnostics = diagnostics ?? new List<DiagnosticMessage>();
        }

        public ModulesConfiguration Modules { get; }
        public IReadOnlyList<DiagnosticMessage> Diagnostics { get; }
    }
}
