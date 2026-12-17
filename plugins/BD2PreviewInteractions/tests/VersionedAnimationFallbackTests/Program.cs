using BD2PreviewInteractions;

int passed = 0;

void AssertEqual<T>(T expected, T actual, string label)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"FAIL [{label}]: expected '{expected}', got '{actual}'");
    passed++;
}

// 1. Existing v3 animation is preserved.
var fullSet = new HashSet<string> { "idle1", "idle1_v2", "idle1_v3", "idle3", "idle3_v3" };
AssertEqual("idle3_v3", VersionedAnimationFallback.Resolve("idle3", "idle3_v3", fullSet.Contains), "keep existing v3");
AssertEqual(false, VersionedAnimationFallback.TryResolveMissing("idle3", "idle3_v3", fullSet.Contains, out _), "no fallback when v3 exists");

// 2. Old mod with only unversioned base animations falls back from _v3 -> base.
var legacySet = new HashSet<string> { "idle1", "idle2", "idle3", "mix1_1_1" };
AssertEqual(true, VersionedAnimationFallback.TryResolveMissing("idle3", "idle3_v3", legacySet.Contains, out var fb1), "fallback idle3_v3 -> idle3");
AssertEqual("idle3", fb1, "fallback idle3_v3 value");
AssertEqual(true, VersionedAnimationFallback.TryResolveMissing("idle1", "idle1_v3", legacySet.Contains, out var fb2), "fallback idle1_v3 -> idle1");
AssertEqual("idle1", fb2, "fallback idle1_v3 value");
AssertEqual(true, VersionedAnimationFallback.TryResolveMissing(null, "idle1_v3", legacySet.Contains, out var fb3), "strip suffix when baseName null");
AssertEqual("idle1", fb3, "strip suffix value");

// 3. Mod with _v2 but no _v3 prefers _v2 over base.
var v2Set = new HashSet<string> { "idle3", "idle3_v2" };
AssertEqual(true, VersionedAnimationFallback.TryResolveMissing("idle3", "idle3_v3", v2Set.Contains, out var fb4), "prefer v2 over base");
AssertEqual("idle3_v2", fb4, "prefer v2 value");

// 4. _v2 missing falls back to base.
AssertEqual(true, VersionedAnimationFallback.TryResolveMissing("idle1", "idle1_v2", legacySet.Contains, out var fb5), "fallback v2 -> base");
AssertEqual("idle1", fb5, "fallback v2 value");

// 5. Missing both versioned and base returns false.
AssertEqual(false, VersionedAnimationFallback.TryResolveMissing("nonexistent", "nonexistent_v3", legacySet.Contains, out _), "missing both returns false");

// 6. Point exception fallback handles Korean version-missing message.
var pointMsg = "[SpineInteractionPoint] 버전 애니 없음: interactionGroupId=1061492, anim=mix1_1_1_v3, ResourceVersion=V3, _playVersionCheck=true";
AssertEqual(true, VersionedAnimationFallback.TryResolvePointException("mix1_1_1", pointMsg, legacySet.Contains, out var pfb1), "point v3 -> base");
AssertEqual("mix1_1_1", pfb1, "point v3 -> base value");

var pointV2Set = new HashSet<string> { "mix1_1_1", "mix1_1_1_v2" };
AssertEqual(true, VersionedAnimationFallback.TryResolvePointException("mix1_1_1", pointMsg, pointV2Set.Contains, out var pfb2), "point v3 -> v2");
AssertEqual("mix1_1_1_v2", pfb2, "point v3 -> v2 value");

// 7. Unrelated exception is never swallowed.
AssertEqual(false, VersionedAnimationFallback.TryResolvePointException("mix1_1_1", "Object reference not set to an instance of an object", legacySet.Contains, out _), "ignore unrelated exception");

Console.WriteLine($"All {passed} VersionedAnimationFallback checks passed.");
