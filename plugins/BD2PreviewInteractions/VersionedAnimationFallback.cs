using System;

namespace BD2PreviewInteractions;

internal static class VersionedAnimationFallback
{
    internal static string Resolve(string? baseName, string? requestedName, Func<string, bool> hasAnimation)
    {
        if (string.IsNullOrEmpty(requestedName)) return requestedName ?? string.Empty;
        if (hasAnimation(requestedName)) return requestedName;

        var stripped = StripVersionSuffix(requestedName);
        var fallbackBase = !string.IsNullOrEmpty(baseName) ? baseName! : stripped;
        if (string.Equals(fallbackBase, requestedName, StringComparison.Ordinal))
            return requestedName;

        // Try downgrading _v3 -> _v2 before falling back to the unversioned base name.
        if (requestedName.EndsWith("_v3", StringComparison.OrdinalIgnoreCase))
        {
            var v2Name = fallbackBase + "_v2";
            if (hasAnimation(v2Name)) return v2Name;
        }

        if (!string.IsNullOrEmpty(fallbackBase) && hasAnimation(fallbackBase))
            return fallbackBase;

        return requestedName;
    }

    internal static bool TryResolveMissing(
        string? baseName,
        string? requestedName,
        Func<string, bool> hasAnimation,
        out string fallbackName)
    {
        fallbackName = Resolve(baseName, requestedName, hasAnimation);
        return !string.IsNullOrEmpty(fallbackName) &&
            !string.Equals(fallbackName, requestedName, StringComparison.Ordinal);
    }

    internal static bool TryResolvePointException(
        string? baseName,
        string? exceptionMessage,
        Func<string, bool> hasAnimation,
        out string fallbackName)
    {
        fallbackName = string.Empty;
        if (string.IsNullOrEmpty(baseName) || string.IsNullOrEmpty(exceptionMessage))
            return false;
        if (exceptionMessage.IndexOf("버전 애니 없음", StringComparison.Ordinal) < 0)
            return false;

        if (exceptionMessage.IndexOf("_v3", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            var v2Name = baseName + "_v2";
            if (hasAnimation(v2Name))
            {
                fallbackName = v2Name;
                return true;
            }
        }

        if (hasAnimation(baseName))
        {
            fallbackName = baseName;
            return true;
        }

        return false;
    }

    internal static string StripVersionSuffix(string name)
    {
        if (string.IsNullOrEmpty(name)) return string.Empty;
        if (name.Length > 3 && name[name.Length - 3] == '_' &&
            (name[name.Length - 2] == 'v' || name[name.Length - 2] == 'V') &&
            char.IsDigit(name[name.Length - 1]))
        {
            return name.Substring(0, name.Length - 3);
        }
        return name;
    }
}
