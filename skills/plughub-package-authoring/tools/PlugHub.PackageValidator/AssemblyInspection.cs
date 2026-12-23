using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using PlugHub.Framework.Packages;

internal static partial class PlugHubPackageValidator
{
    private static void ValidateCompatibility(JsonElement manifest, Version? framework, List<string> errors)
    {
        if (framework == null) return;
        foreach (var module in manifest.GetProperty("modules").EnumerateArray())
        {
            var range = GetPropertyText(module, "frameworkVersionRange");
            if (range.Length == 0) range = GetPropertyText(manifest, "frameworkVersionRange");
            if (PackageVersions.Satisfies(framework, range) != true)
            {
                var id = GetPropertyText(module, "id");
                errors.Add(Message($"{id} 要求 PlugHub {range}，目标为 {framework}。", $"{id} requires PlugHub {range}, target is {framework}."));
            }
        }
    }

    private static void InspectAssemblies(JsonElement manifest, string directory, List<string> errors, List<string> warnings)
    {
        foreach (var module in manifest.GetProperty("modules").EnumerateArray())
        {
            var entries = new Dictionary<string, List<(string Type, string Contract)>>(StringComparer.OrdinalIgnoreCase);
            var main = GetPropertyText(module, "assembly").Trim();
            entries[main] = [];
            if (module.TryGetProperty("autoStart", out var enabled) && enabled.ValueKind == JsonValueKind.True)
                entries[main].Add((GetPropertyText(module, "startupType"), "IExternalApplication"));
            foreach (var feature in module.GetProperty("features").EnumerateArray())
            {
                var dll = GetPropertyText(feature, "commandAssembly");
                if (dll.Length == 0) dll = main;
                if (!entries.ContainsKey(dll)) entries[dll] = [];
                entries[dll].Add((GetPropertyText(feature, "commandType"), "IExternalCommand"));
            }
            foreach (var pair in entries)
            {
                try
                {
                    var path = Path.GetFullPath(Path.Combine(directory, pair.Key));
                    using var stream = File.OpenRead(path);
                    using var pe = new PEReader(stream);
                    if (!pe.HasMetadata) throw new BadImageFormatException();
                    var reader = pe.GetMetadataReader();
                    if (!reader.IsAssembly || !TargetsNet48(reader))
                        errors.Add(Message($"{pair.Key} 必须面向 net48。", $"{pair.Key} must target net48."));
                    foreach (var (type, contract) in pair.Value)
                    {
                        if (!ValidEntry(reader, type, contract))
                            errors.Add(Message($"{pair.Key} 中缺少有效的 {contract} 入口 {type}，请核对公开类型和无参构造函数。",
                                $"{pair.Key} has no valid {contract} entry {type}. Check public type and parameterless constructor."));
                    }
                    InspectReferences(reader, path, directory, entries.Keys, errors, warnings);
                }
                catch (Exception ex) when (ex is BadImageFormatException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
                {
                    errors.Add(Message($"无法读取 {pair.Key} 的托管 DLL 元数据。", $"Cannot read managed DLL metadata for {pair.Key}."));
                }
            }
        }
    }

    private static bool TargetsNet48(MetadataReader reader)
    {
        foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
            var parent = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
            if (parent.Kind != HandleKind.TypeReference) continue;
            var type = reader.GetTypeReference((TypeReferenceHandle)parent);
            if (reader.GetString(type.Namespace) != "System.Runtime.Versioning" || reader.GetString(type.Name) != "TargetFrameworkAttribute") continue;
            var blob = reader.GetBlobReader(attribute.Value);
            return blob.ReadUInt16() == 1 && blob.ReadSerializedString() == ".NETFramework,Version=v4.8";
        }
        return false;
    }

    private static bool ValidEntry(MetadataReader reader, string name, string contract)
    {
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            if (reader.GetString(type.Namespace) + "." + reader.GetString(type.Name) != name) continue;
            if ((type.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public ||
                (type.Attributes & TypeAttributes.Abstract) != 0 || type.GetGenericParameters().Count != 0) return false;
            if (!type.GetMethods().Select(reader.GetMethodDefinition).Any(method =>
                reader.GetString(method.Name) == ".ctor" &&
                (method.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public &&
                (method.Attributes & MethodAttributes.Static) == 0 && NoParameters(reader, method))) return false;

            var seen = new HashSet<TypeDefinitionHandle>();
            var current = handle;
            while (seen.Add(current))
            {
                type = reader.GetTypeDefinition(current);
                foreach (var implementation in type.GetInterfaceImplementations())
                {
                    var reference = reader.GetInterfaceImplementation(implementation).Interface;
                    if (reference.Kind != HandleKind.TypeReference) continue;
                    var api = reader.GetTypeReference((TypeReferenceHandle)reference);
                    if (reader.GetString(api.Namespace) == "Autodesk.Revit.UI" && reader.GetString(api.Name) == contract &&
                        api.ResolutionScope.Kind == HandleKind.AssemblyReference &&
                        reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)api.ResolutionScope).Name) == "RevitAPIUI")
                        return true;
                }
                if (type.BaseType.Kind != HandleKind.TypeDefinition) break;
                current = (TypeDefinitionHandle)type.BaseType;
            }
            return false;
        }
        return false;
    }

    private static bool NoParameters(MetadataReader reader, MethodDefinition method)
    {
        var signature = reader.GetBlobReader(method.Signature);
        signature.ReadSignatureHeader();
        return signature.ReadCompressedInteger() == 0;
    }

    private static void InspectReferences(MetadataReader reader, string path, string root, IEnumerable<string> payloads,
        List<string> errors, List<string> warnings)
    {
        var file = Path.GetFileName(path);
        foreach (var handle in reader.AssemblyReferences)
        {
            var reference = reader.GetAssemblyReference(handle);
            var name = reader.GetString(reference.Name);
            if (name is "RevitAPI" or "RevitAPIUI")
            {
                if (reference.Version.Major != 20)
                    errors.Add(Message($"{file} 引用的 {name} 版本不适用于 Revit 2020。", $"{file} references a {name} version incompatible with Revit 2020."));
                continue;
            }
            if (name is "PlugHub.Contracts" or "mscorlib" or "System" or "netstandard" or "Microsoft.CSharp" or
                "PresentationCore" or "PresentationFramework" or "WindowsBase" or "WindowsFormsIntegration" or
                "Microsoft.VisualBasic" or "ReachFramework" or "UIAutomationTypes" or "UIAutomationProvider" ||
                (name.StartsWith("System.", StringComparison.Ordinal) && reference.Version.Major == 4 && reference.Version.Minor == 0))
                continue;
            if (name.Length == 0 || name.IndexOfAny(['/', '\\', ':']) >= 0) throw new BadImageFormatException();
            var dependency = Path.Combine(Path.GetDirectoryName(path)!, name + ".dll");
            if (!File.Exists(dependency) || !string.Equals(AssemblyName.GetAssemblyName(dependency).Name, name, StringComparison.OrdinalIgnoreCase))
                errors.Add(Message($"{file} 缺少同目录依赖 {name}.dll。", $"{file} requires adjacent dependency {name}.dll."));
            else if (!payloads.Any(item => string.Equals(Path.GetFullPath(Path.Combine(root, item)), dependency, StringComparison.OrdinalIgnoreCase)))
                warnings.Add(Message($"仓库安装不会复制额外依赖 {name}.dll，请完整投放。", $"Repository installation omits {name}.dll. Deliver the full package."));
        }
        foreach (var handle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference) continue;
            var type = reader.GetTypeReference((TypeReferenceHandle)member.Parent);
            var owner = reader.GetString(type.Namespace) + "." + reader.GetString(type.Name);
            var method = reader.GetString(member.Name);
            if ((owner == "PlugHub.Contracts.Modules.ModuleDescriptor" && method is "get_State" or "set_State") ||
                (owner == "PlugHub.Contracts.Features.FeatureDescriptor" && method is "get_DefaultState" or "set_DefaultState"))
                errors.Add(Message($"{file} 仍引用已移除的 {owner}.{method}。", $"{file} references removed member {owner}.{method}."));
        }
    }
}
