// Edit the Chinese skill's copy and run scripts/test-skills.ps1 -SyncValidator.
// Both installable directories carry the same source, with the language selected by the project.
using PlugHub.Framework.Packages;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

Console.OutputEncoding = Encoding.UTF8;
return PlugHubPackageValidator.Run(args);

internal static partial class PlugHubPackageValidator
{
    private static string Message(string chinese, string english)
    {
#if ENGLISH
        return english;
#else
        return chinese;
#endif
    }

    private static readonly Regex VersionPattern = new("^V\\d+\\.\\d+\\.\\d+$", RegexOptions.Compiled);
    private static readonly string[] DisallowedRootKeys = ["packageDirectories", "moduleSources", "repositories", "conflictPolicy"];
    private static readonly string[] DisallowedModuleKeys = ["enabled", "visible", "order"];
    private static readonly string[] DisallowedFeatureKeys = ["defaultState", "buttonSize", "order"];

    public static int Run(string[] args)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var options = ParseOptions(args, errors);
        if (errors.Count > 0)
        {
            return Finish(errors, warnings);
        }

        var packageRoot = Path.GetFullPath(options.PackageRoot);
        if (!Directory.Exists(packageRoot))
        {
            errors.Add(Message(
                $"插件包根目录不存在：{packageRoot}",
                $"Package root does not exist: {packageRoot}"));
        }

        if (!IsRelativePathInsideRoot(options.Manifest))
        {
            errors.Add(Message(
                $"清单路径必须是插件包根目录内的相对路径：{options.Manifest}",
                $"Manifest path must be relative to the package root: {options.Manifest}"));
        }

        var manifestPath = Path.GetFullPath(Path.Combine(packageRoot, options.Manifest));
        if (!File.Exists(manifestPath))
        {
            errors.Add(Message(
                $"清单文件不存在：{manifestPath}",
                $"Manifest does not exist: {manifestPath}"));
        }

        if (errors.Count > 0)
        {
            return Finish(errors, warnings);
        }

        using var document = ReadManifest(manifestPath, errors);
        if (document is null)
        {
            return Finish(errors, warnings);
        }

        var manifest = document.RootElement;
        if (manifest.ValueKind != JsonValueKind.Object)
        {
            errors.Add(Message(
                "清单根节点必须是 JSON 对象。",
                "Manifest root must be a JSON object."));
            return Finish(errors, warnings);
        }

        var directory = Path.GetDirectoryName(manifestPath)!;
        ValidateManifest(manifest, directory, errors, warnings);
        if (errors.Count == 0)
        {
            ValidateCompatibility(manifest, options.Framework, errors);
            if (options.ManifestOnly)
                warnings.Add(Message("仅检查清单和文件路径，未验证 DLL。", "Only manifest and file paths checked. DLL inspection skipped."));
            else
                InspectAssemblies(manifest, directory, errors, warnings);
        }
        return Finish(errors, warnings);
    }

    private static ValidatorOptions ParseOptions(string[] args, List<string> errors)
    {
        var packageRoot = ".";
        var manifest = "packages.json";
        var packageRootSet = false;
        var manifestOnly = false;
        Version? framework = null;

        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            if (arg == "--manifest-only")
            {
                manifestOnly = true;
                continue;
            }
            if (arg == "--framework-version")
            {
                if (++index >= args.Length || !Version.TryParse(args[index].TrimStart('v', 'V'), out framework))
                    errors.Add(Message("--framework-version 需要目标框架版本。", "--framework-version requires the target framework version."));
                continue;
            }
            if (arg == "--manifest")
            {
                if (index + 1 >= args.Length)
                {
                    errors.Add(Message(
                        "--manifest 需要一个相对清单路径。",
                        "--manifest requires a relative manifest path."));
                    break;
                }

                manifest = args[++index];
                continue;
            }

            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                errors.Add(Message(
                    $"未知参数：{arg}",
                    $"Unknown argument: {arg}"));
                continue;
            }

            if (packageRootSet)
            {
                errors.Add(Message(
                    $"只能提供一个插件包根目录，额外参数为：{arg}",
                    $"Only one package root can be supplied. Extra argument: {arg}"));
                continue;
            }

            packageRoot = arg;
            packageRootSet = true;
        }

        return new ValidatorOptions(packageRoot, manifest, manifestOnly, framework);
    }

    private static JsonDocument? ReadManifest(string manifestPath, List<string> errors)
    {
        try
        {
            var json = File.ReadAllText(manifestPath, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true));
            return JsonDocument.Parse(json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or DecoderFallbackException)
        {
            errors.Add(Message(
                $"清单 JSON 无法解析：{ex.Message}",
                $"Manifest JSON could not be parsed: {ex.Message}"));
            return null;
        }
    }

    private static void ValidateManifest(JsonElement manifest, string manifestDirectory, List<string> errors, List<string> warnings)
    {
        if (!HasNonEmptyProperty(manifest, "schemaVersion"))
        {
            errors.Add(Message(
                "缺少必需根字段：schemaVersion",
                "Missing required root field: schemaVersion"));
        }

        if (!TryGetArray(manifest, "modules", out var modules) || modules.GetArrayLength() == 0)
        {
            errors.Add(Message(
                "缺少必需根字段 modules，或 modules 为空。",
                "Missing or empty required root field: modules"));
        }

        if (manifest.TryGetProperty("indexVersion", out var indexVersion) &&
            !VersionPattern.IsMatch(ElementToText(indexVersion)))
        {
            errors.Add(Message(
                "根字段 indexVersion 必须匹配 V<major>.<minor>.<patch>，或省略。",
                "Root indexVersion must match V<major>.<minor>.<patch>, or be omitted."));
        }

        var rootRevitVersions = GetStringArray(manifest, "revitVersions");
        if (!rootRevitVersions.Contains("2020", StringComparer.OrdinalIgnoreCase))
        {
            errors.Add(Message(
                "根字段 revitVersions 必须包含 \"2020\"。",
                "Root revitVersions must include \"2020\"."));
        }

        var range = GetPropertyText(manifest, "frameworkVersionRange");
        if (string.IsNullOrWhiteSpace(range) || PackageVersions.Satisfies(new Version(0, 0), range) == null)
            errors.Add(Message("根字段 frameworkVersionRange 缺失或无效。", "Missing or invalid root frameworkVersionRange."));

        foreach (var key in DisallowedRootKeys.Where(key => manifest.TryGetProperty(key, out _)).Order(StringComparer.Ordinal))
        {
            errors.Add(Message(
                $"外部插件包清单不应定义根配置键：{key}",
                $"External package manifest should not define root config key: {key}"));
        }

        if (!TryGetArray(manifest, "modules", out modules))
        {
            return;
        }

        var moduleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var featureIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var moduleIndex = 0;

        foreach (var module in modules.EnumerateArray())
        {
            ValidateModule(module, moduleIndex, manifestDirectory, moduleIds, featureIds, errors, warnings);
            moduleIndex++;
        }
    }

    private static void ValidateModule(
        JsonElement module,
        int moduleIndex,
        string manifestDirectory,
        HashSet<string> moduleIds,
        HashSet<string> featureIds,
        List<string> errors,
        List<string> warnings)
    {
        var location = $"modules[{moduleIndex}]";
        if (module.ValueKind != JsonValueKind.Object)
        {
            errors.Add(Message(
                $"{location} 必须是对象。",
                $"{location} must be an object."));
            return;
        }

        var moduleId = GetPropertyText(module, "id").Trim();
        if (moduleId.Length == 0)
        {
            errors.Add(Message(
                $"{location}.id 为必填。",
                $"{location}.id is required."));
        }
        else if (!moduleIds.Add(moduleId))
        {
            errors.Add(Message(
                $"重复的 module id：{moduleId}",
                $"Duplicate module id: {moduleId}"));
        }

        var moduleVersion = GetPropertyText(module, "version").Trim();
        if (!VersionPattern.IsMatch(moduleVersion))
        {
            errors.Add(Message(
                $"{location}.version 必须匹配 V<major>.<minor>.<patch>。",
                $"{location}.version must match V<major>.<minor>.<patch>."));
        }

        foreach (var key in DisallowedModuleKeys.Where(key => module.TryGetProperty(key, out _)).Order(StringComparer.Ordinal))
        {
            errors.Add(Message(
                $"外部插件包清单不应主动定义运行时状态或布局字段：{location}.{key}",
                $"External package manifests should not actively define runtime state or layout field: {location}.{key}"));
        }

        if (module.TryGetProperty("frameworkVersionRange", out var overrideRange) &&
            (string.IsNullOrWhiteSpace(ElementToText(overrideRange)) ||
             PackageVersions.Satisfies(new Version(0, 0), ElementToText(overrideRange)) == null))
            errors.Add(Message($"{location}.frameworkVersionRange 无效。", $"Invalid {location}.frameworkVersionRange."));

        var moduleRevitVersions = GetStringArray(module, "revitVersions");
        if (moduleRevitVersions.Count > 0 && !moduleRevitVersions.Contains("2020", StringComparer.OrdinalIgnoreCase))
        {
            errors.Add(Message(
                $"{location}.revitVersions 声明了版本，但未包含 2020。",
                $"{location}.revitVersions declares versions but does not include 2020."));
        }

        var assembly = GetPropertyText(module, "assembly").Trim();
        if (assembly.Length > 0)
        {
            ValidatePayloadPath(manifestDirectory, assembly, $"{location}.assembly", errors);
        }
        else
        {
            errors.Add(Message(
                $"{location}.assembly 为必填，feature 默认继承它作为命令程序集。",
                $"{location}.assembly is required; features inherit it as their command assembly by default."));
        }

        var autoStart = false;
        if (module.TryGetProperty("autoStart", out var autoStartValue))
        {
            if (autoStartValue.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                autoStart = autoStartValue.GetBoolean();
            }
            else
            {
                errors.Add(Message(
                    $"{location}.autoStart 必须是 JSON boolean。",
                    $"{location}.autoStart must be a JSON boolean."));
            }
        }

        var startupType = string.Empty;
        if (module.TryGetProperty("startupType", out var startupTypeValue))
        {
            if (startupTypeValue.ValueKind == JsonValueKind.String)
            {
                startupType = startupTypeValue.GetString() ?? string.Empty;
                if (startupType.Length > 0 && (!startupType.Contains('.', StringComparison.Ordinal) || startupType.Any(char.IsWhiteSpace)))
                {
                    errors.Add(Message(
                        $"{location}.startupType 必须是完整 CLR 类型名。",
                        $"{location}.startupType must be a full CLR type name."));
                }
            }
            else
            {
                errors.Add(Message(
                    $"{location}.startupType 必须是 JSON string。",
                    $"{location}.startupType must be a JSON string."));
            }
        }

        if (autoStart && string.IsNullOrWhiteSpace(startupType))
        {
            errors.Add(Message(
                $"{location}.startupType 在 autoStart 为 true 时为必填。",
                $"{location}.startupType is required when autoStart is true."));
        }

        if (!TryGetArray(module, "features", out var features))
        {
            errors.Add(Message(
                $"{location}.features 必须是数组；纯自启模块可使用空数组。",
                $"{location}.features must be an array; startup-only modules may use an empty array."));
            return;
        }

        if (features.GetArrayLength() == 0 && !autoStart)
        {
            errors.Add(Message(
                $"{location}.features 在非自启模块中必须是非空数组。",
                $"{location}.features must be non-empty for modules without startup."));
        }

        var featureIndex = 0;
        foreach (var feature in features.EnumerateArray())
        {
            ValidateFeature(feature, featureIndex, location, manifestDirectory, featureIds, errors, warnings);
            featureIndex++;
        }
    }

    private static void ValidateFeature(
        JsonElement feature,
        int featureIndex,
        string moduleLocation,
        string manifestDirectory,
        HashSet<string> featureIds,
        List<string> errors,
        List<string> warnings)
    {
        var location = $"{moduleLocation}.features[{featureIndex}]";
        if (feature.ValueKind != JsonValueKind.Object)
        {
            errors.Add(Message(
                $"{location} 必须是对象。",
                $"{location} must be an object."));
            return;
        }

        var featureId = GetPropertyText(feature, "id").Trim();
        if (featureId.Length == 0)
        {
            errors.Add(Message(
                $"{location}.id 为必填。",
                $"{location}.id is required."));
        }
        else if (!featureIds.Add(featureId))
        {
            errors.Add(Message(
                $"重复的 feature id：{featureId}",
                $"Duplicate feature id: {featureId}"));
        }

        foreach (var key in DisallowedFeatureKeys.Where(key => feature.TryGetProperty(key, out _)).Order(StringComparer.Ordinal))
        {
            errors.Add(Message(
                $"外部插件包清单不应主动定义运行时状态或布局字段：{location}.{key}",
                $"External package manifests should not actively define runtime state or layout field: {location}.{key}"));
        }

        if (!HasNonEmptyProperty(feature, "displayName"))
        {
            errors.Add(Message(
                $"{location}.displayName 为必填。",
                $"{location}.displayName is required."));
        }

        if (feature.TryGetProperty("commandAssembly", out var commandAssembly))
            ValidatePayloadPath(manifestDirectory, ElementToText(commandAssembly), $"{location}.commandAssembly", errors);

        var commandType = GetPropertyText(feature, "commandType").Trim();
        if (commandType.Length == 0)
        {
            errors.Add(Message(
                $"{location}.commandType 为必填。",
                $"{location}.commandType is required."));
        }
        else if (!commandType.Contains('.', StringComparison.Ordinal) || commandType.Any(char.IsWhiteSpace))
        {
            errors.Add(Message(
                $"{location}.commandType 必须是完整 CLR 类型名。",
                $"{location}.commandType must be a full CLR type name."));
        }

        var iconPath = GetPropertyText(feature, "iconPath").Trim();
        if (iconPath.Length == 0)
        {
            warnings.Add(Message(
                $"{location}.iconPath 为空；PlugHub 将使用默认图标。",
                $"{location}.iconPath is empty; PlugHub will use its default icon."));
        }
        else
        {
            ValidatePayloadPath(manifestDirectory, iconPath, $"{location}.iconPath", errors);
            if (!string.Equals(Path.GetExtension(iconPath), ".png", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(Message(
                    $"{location}.iconPath 应指向 PNG 文件。",
                    $"{location}.iconPath should point to a PNG file."));
            }
        }
    }

    private static void ValidatePayloadPath(string manifestDirectory, string relativePath, string label, List<string> errors)
    {
        if (!IsRelativePathInsideRoot(relativePath))
        {
            errors.Add(Message(
                $"{label} 必须是清单目录内的包相对路径：{relativePath}",
                $"{label} must be a package-relative path inside the manifest directory: {relativePath}"));
            return;
        }

        if (!label.EndsWith(".iconPath", StringComparison.Ordinal) && !relativePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            errors.Add(Message($"{label} 应指向 DLL。", $"{label} must point to a DLL."));
        var resolved = Path.GetFullPath(Path.Combine(manifestDirectory, relativePath));
        if (!File.Exists(resolved))
        {
            errors.Add(Message(
                $"{label} 指向缺失的包文件：{relativePath}",
                $"{label} points to a missing package file: {relativePath}"));
        }
    }

    private static bool IsRelativePathInsideRoot(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || Path.IsPathRooted(value))
        {
            return false;
        }

        var parts = value.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return parts.All(part => part != "." && part != "..");
    }

    private static bool HasNonEmptyProperty(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var value) && ElementToText(value).Trim().Length > 0;
    }

    private static bool TryGetArray(JsonElement element, string propertyName, out JsonElement array)
    {
        if (element.TryGetProperty(propertyName, out array) && array.ValueKind == JsonValueKind.Array)
        {
            return true;
        }

        array = default;
        return false;
    }

    private static List<string> GetStringArray(JsonElement element, string propertyName)
    {
        if (!TryGetArray(element, propertyName, out var array))
        {
            return [];
        }

        return array.EnumerateArray().Select(ElementToText).Where(item => item.Length > 0).ToList();
    }

    private static string GetPropertyText(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var value) ? ElementToText(value) : string.Empty;
    }

    private static string ElementToText(JsonElement value)
    {
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
    }

    private static int Finish(List<string> errors, List<string> warnings)
    {
        foreach (var warning in warnings)
        {
            Console.WriteLine(Message(
                $"警告：{warning}",
                $"WARNING: {warning}"));
        }

        if (errors.Count > 0)
        {
            foreach (var error in errors)
            {
                Console.WriteLine(Message(
                    $"错误：{error}",
                    $"ERROR: {error}"));
            }

            Console.WriteLine(Message(
                $"PlugHub 插件包验证失败，共 {errors.Count} 个错误。",
                $"PlugHub package validation failed with {errors.Count} error(s)."));
            return 1;
        }

        Console.WriteLine(Message(
            "PlugHub 插件包验证通过。",
            "PlugHub package validation passed."));
        return 0;
    }

    private sealed record ValidatorOptions(string PackageRoot, string Manifest, bool ManifestOnly, Version? Framework);
}
