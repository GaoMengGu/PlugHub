using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using PlugHub.Framework.Configuration;
using PlugHub.Framework.Packages;
using PlugHub.Framework.Sources;

namespace PlugHub.Framework.Settings
{
    public sealed class SettingsConfigurationStore
    {
        private const string SourcesFileName = "sources.json";
        private const string DefaultPackageManifestName = "packages.json";

        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 128 };
        private readonly PackageManifestWriter _packageManifestWriter = new PackageManifestWriter();
        private readonly Dictionary<string, string> _originalPackages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _loadedManifestPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public SettingsConfigurationStore(string configDirectory)
        {
            ConfigDirectory = configDirectory ?? throw new ArgumentNullException(nameof(configDirectory));
        }

        public string ConfigDirectory { get; }

        public FrameworkConfiguration Load(FrameworkConfiguration current)
        {
            return current ?? throw new ArgumentNullException(nameof(current));
        }

        public FrameworkConfiguration LoadConfiguration()
        {
            return FrameworkConfigurationLoader.LoadFromDirectory(ConfigDirectory);
        }

        public List<ModuleManifestDocument> LoadModuleDocuments(FrameworkConfiguration configuration)
        {
            if (configuration == null) throw new ArgumentNullException(nameof(configuration));
            _loadedManifestPaths.Clear();
            _originalPackages.Clear();

            var documents = new List<ModuleManifestDocument>();
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddModuleDocument(documents, seenPaths, Path.Combine(ConfigDirectory, SourcesFileName), configuration.Modules);

            foreach (var entry in ModuleSourceResolver.EnumerateManifests(BaseDirectory(), configuration.Modules,
                new List<PlugHub.Contracts.Modules.DiagnosticMessage>()))
            {
                var manifest = TryReadModulesConfiguration(entry.Path);
                if (manifest == null) continue;
                AddModuleDocument(documents, seenPaths, entry.Path, manifest);
                _originalPackages[entry.Path] = _packageManifestWriter.SerializePackageManifest(manifest);
            }

            foreach (var document in documents)
            {
                _loadedManifestPaths.Add(Path.GetFullPath(document.Path));
            }

            return documents;
        }

        public void Save(FrameworkConfiguration configuration, IEnumerable<ModuleManifestDocument> moduleDocuments)
        {
            if (configuration == null) throw new ArgumentNullException(nameof(configuration));
            if (moduleDocuments == null) throw new ArgumentNullException(nameof(moduleDocuments));
            var documents = moduleDocuments.ToList();
            ValidateOwnedDocuments(documents);

            Directory.CreateDirectory(ConfigDirectory);
            foreach (var document in documents)
            {
                SaveModuleDocument(document);
            }

            SaveJson(Path.Combine(ConfigDirectory, "views.json"), configuration.Views);
            SaveJson(Path.Combine(ConfigDirectory, "feature-combinations.json"), configuration.FeatureCombinations);
        }

        public void SaveViews(ViewsConfiguration views)
        {
            if (views == null) throw new ArgumentNullException(nameof(views));
            Directory.CreateDirectory(ConfigDirectory);
            SaveJson(Path.Combine(ConfigDirectory, "views.json"), views);
        }

        public string BaseDirectory()
        {
            return Directory.GetParent(ConfigDirectory)?.FullName ?? ConfigDirectory;
        }

        private void SaveJson(string path, object value)
        {
            File.WriteAllText(path, _serializer.Serialize(value));
        }

        private void ValidateOwnedDocuments(IEnumerable<ModuleManifestDocument> documents)
        {
            foreach (var document in documents)
            {
                if (document == null)
                {
                    throw new InvalidOperationException("Settings cannot save a null module manifest document.");
                }

                var fullPath = Path.GetFullPath(document.Path);
                if (!_loadedManifestPaths.Contains(fullPath))
                {
                    throw new InvalidOperationException("Settings cannot save a module manifest that was not loaded by this store: " + fullPath);
                }
            }
        }

        private void SaveModuleDocument(ModuleManifestDocument document)
        {
            if (_originalPackages.TryGetValue(Path.GetFullPath(document.Path), out var original))
            {
                var current = _packageManifestWriter.SerializePackageManifest(document.Modules);
                if (original == current)
                {
                    // Preserve external edits and extension fields on a layout-only save.
                    var reader = new PackageManifestReader();
                    if (reader.TryReadManifest(document.Path, out var root, out _) && HasLegacyState(root)
                        && !reader.TryWriteManifest(document.Path, root, out var error))
                        throw new IOException(error);
                    return;
                }
                SavePackageManifest(document.Path, document.Modules);
                _originalPackages[Path.GetFullPath(document.Path)] = current;
                return;
            }

            SaveJson(document.Path, document.Modules);
        }

        private static bool HasLegacyState(Dictionary<string, object> root)
        {
            return PackageManifestReader.ArrayValue(root, "modules").OfType<Dictionary<string, object>>()
                .Any(module => ContainsKey(module, "enabled") || ContainsKey(module, "visible")
                    || PackageManifestReader.ArrayValue(module, "features").OfType<Dictionary<string, object>>()
                        .Any(feature => ContainsKey(feature, "defaultState")));
        }

        private void SavePackageManifest(string path, ModulesConfiguration modules)
        {
            _packageManifestWriter.WritePackageManifest(path, modules);
        }

        private ModulesConfiguration? TryReadModulesConfiguration(string path)
        {
            if (!File.Exists(path)) return null;

            Dictionary<string, object>? root;
            try
            {
                root = _serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            }
            catch (Exception)
            {
                return null;
            }

            if (root == null || !ContainsKey(root, "schemaVersion") || !ContainsKey(root, "modules")) return null;

            var modules = PackageManifestDefaults.ReadModules(root);
            NormalizePackageManifestDefaults(root, modules);
            ApplyResolvedBaseDirectory(path, modules);
            return modules;
        }

        private static void ApplyResolvedBaseDirectory(string path, ModulesConfiguration? modules)
        {
            if (modules == null) return;
            var baseDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty;
            foreach (var module in modules.Modules ?? new List<ModuleConfiguration>())
            {
                module.ResolvedBaseDirectory = baseDirectory;
            }
        }

        private static void NormalizePackageManifestDefaults(Dictionary<string, object> root, ModulesConfiguration? modules)
        {
            if (modules == null) return;

            PackageManifestDefaults.NormalizeRuntimeFields(root, modules);
        }

        private static bool ContainsKey(Dictionary<string, object> source, string key)
        {
            return source.Keys.Any(item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase));
        }

        private static void AddModuleDocument(ICollection<ModuleManifestDocument> documents, ISet<string> seenPaths, string path, ModulesConfiguration modules)
        {
            if (string.IsNullOrWhiteSpace(path) || modules == null) return;
            var fullPath = Path.GetFullPath(path);
            var fileName = Path.GetFileName(fullPath);
            if (!File.Exists(fullPath)
                && !IsModulesManifestFileName(fileName)
                && !string.Equals(fileName, SourcesFileName, StringComparison.OrdinalIgnoreCase)) return;
            if (!seenPaths.Add(fullPath)) return;
            documents.Add(new ModuleManifestDocument(fullPath, modules));
        }

        private static bool IsModulesManifestFileName(string fileName)
        {
            return string.Equals(fileName, DefaultPackageManifestName, StringComparison.OrdinalIgnoreCase)
                || fileName.EndsWith(".packages.json", StringComparison.OrdinalIgnoreCase);
        }

        public sealed class ModuleManifestDocument
        {
            public ModuleManifestDocument(string path, ModulesConfiguration modules)
            {
                Path = path ?? string.Empty;
                Modules = modules ?? new ModulesConfiguration();
            }

            public string Path { get; }
            public ModulesConfiguration Modules { get; }
        }
    }
}
