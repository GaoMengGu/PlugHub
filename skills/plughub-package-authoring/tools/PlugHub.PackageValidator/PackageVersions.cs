using System;
using System.Text.RegularExpressions;

namespace PlugHub.Framework.Packages
{
    public static class PackageVersions
    {
        private const string Number = @"[vV]?[0-9]+\.[0-9]+(?:\.[0-9]+)?";
        private static readonly Regex Constraint = new Regex(@"\G(>=|<=|>|<|=)?\s*(" + Number + @")(?:(?:\s*,\s*|\s+)(?=\S)|\z)");

        public static int? Compare(string candidate, string installed)
        {
            var left = Parse(candidate);
            var right = Parse(installed);
            return left == null || right == null ? (int?)null : left.CompareTo(right);
        }

        private static Version? Parse(string text)
        {
            text = (text ?? string.Empty).Trim();
            if (!Regex.IsMatch(text, "^" + Number + @"\z") ||
                !Version.TryParse(text.TrimStart('v', 'V'), out var version)) return null;
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        }

        // Adjacent bounds are ANDed. A null result denotes an unsupported or malformed range.
        public static bool? Satisfies(Version current, string range)
        {
            range = (range ?? string.Empty).Trim();
            if (range.Length == 0 || range == "*") return true;
            var version = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
            var matches = true;
            for (var offset = 0; offset < range.Length;)
            {
                var match = Constraint.Match(range, offset);
                if (!match.Success) return null;
                var bound = Parse(match.Groups[2].Value);
                if (bound == null) return null;
                matches &= match.Groups[1].Value switch
                {
                    ">=" => version >= bound,
                    "<=" => version <= bound,
                    ">" => version > bound,
                    "<" => version < bound,
                    _ => version == bound
                };
                offset += match.Length;
            }
            return matches;
        }
    }
}
