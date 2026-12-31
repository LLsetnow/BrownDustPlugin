using System;
using System.Linq;
using BD2CostumeSkins;

var count = 0;
void Check(bool ok, string message) { if (!ok) throw new Exception(message); count++; }
void Reject(SkinSettings s) { try { s.Validate(); } catch (ArgumentException) { count++; return; } throw new Exception("Invalid settings accepted"); }
SkinSettings SampleSettings() => new SkinSettings
{
    Mappings = { new SkinMapping { SourceId = "001207", TargetId = "001297" } },
    SelectedSkins = { ["001207"] = "001207" }
};

var defaults = SkinSettings.Defaults();
Check(defaults.Enabled && defaults.Mappings.Count == 22, "Bundled settings should enable all 22 mappings");
Check(defaults.ResolveLobbyAnimationTarget(1207) == "001297", "Mapped lobby skill animation should use target design");
Check(defaults.Resolve(3303, 3303) == 3303 && defaults.Next(3303, 3303) == "003393",
    "New Hire should keep its original appearance and offer Wistful Heart");
Check(defaults.ResolveLobbyAnimationTarget(3303, id => id == 3393) == null,
    "Wistful Heart must not duplicate the native entry");
Check(defaults.ResolveLobbyAnimationTarget(4001) == "004091", "Darian's new mapping should provide its lobby skill animation");
Check(defaults.ResolveLobbyAnimationTarget(3802, id => id == 3892) == null,
    "Owned target must not remap a source row and create a duplicate lobby entry");
Check(defaults.ResolveLobbyAnimationTarget(3802, _ => false) == "003892",
    "Unowned target should keep its lobby animation mapping");
Check(defaults.Mappings.All(m => defaults.ResolveLobbyAnimationTarget(int.Parse(m.SourceId), id => id == int.Parse(m.TargetId)) == null),
    "Every bundled mapping must defer to an already-owned native target");
Check(defaults.ResolveInventorySlot(1207, 0, 1297, false, _ => false, id => id == 1297, id => id == 1207) == (45, 1297),
    "Mapped prestige design in inventory slot must use itemType 45 so ItemIconBase resolves PrestigeSkinTable");
Check(defaults.ResolveInventorySlot(1107, 0, 1107, false, _ => false, id => id == 1197, id => id == 1107) == (11, 1107),
    "Mapped costume set back to base appearance in inventory slot must stay itemType 11");
Check(defaults.ResolveInventorySlot(1207, 1297, 1297, true, id => id == 1297, id => id == 1297, id => id == 1207) == (45, 1297),
    "Native equipped prestige skin must preserve itemType 45");
Check(defaults.ResolveInventorySlot(1207, 0, 1207, false, id => id == 1297, id => id == 1297, id => id == 1207) == (11, 1207),
    "Owned but unequipped prestige skin must stay native itemType 11");
Check(defaults.ResolveInventorySlot(202, 0, 202, false, _ => false, _ => false, id => id == 202) == (11, 202),
    "Unmapped costume must stay itemType 11");
Check(defaults.ResolveInventorySlot(1207, 0, 1288, false, _ => false, _ => false, id => id == 1207) == (11, 1207),
    "Custom non-table design must fall back to base costume id for itemType 11");
Check(defaults.ResolveLobbyAnimationTarget(1207) == "001297" && defaults.SelectedSkins["001107"] == "001107",
    "Lobby animation switch should be independent from the Skin-button selection");
Check(defaults.Resolve(1002, 1002) == 1002 && defaults.Next(1002, 1002) == "001092", "Sword Queen should offer Crimson Lotus");
defaults.SelectedSkins["001002"] = "001092";
Check(defaults.Resolve(1002, 1002) == 1092 && defaults.Next(1002, 1092) == "001002", "Crimson Lotus should cycle back to Sword Queen");
defaults.SelectedSkins["001002"] = "001002";
Check(defaults.SelectedSkins.Count(pair => pair.Key != pair.Value) == 12, "Bundled settings should select 12 alternate skins");
Check(defaults.Resolve(306, 306) == 396, "Bundled settings should use the current game selection");
Check(defaults.Resolve(1107, 1107) == 1107, "Bundled settings should preserve an original skin selection");
Check(defaults.Resolve(3604, 3604) == 3604 && defaults.Next(3604, 3604) == "003694", "Bundled settings should include 003604 -> 003694");
Check(defaults.Resolve(67502, 67502) == 67502 && defaults.Next(67502, 67502) == "067592", "Bundled settings should include 067502 -> 067592");

foreach (var pair in new[] { (3802, 3892), (3604, 3694), (1002, 1092) }) {
    var (source, target) = pair;
    Check(!defaults.UseLocal(source, 0, id => id == target), "Owned but unequipped must remain native");
    Check(!defaults.UseLocal(source, source, id => id == target), "Owned base design must remain native");
    Check(!defaults.UseLocal(source, target, _ => false), "Equipped design must remain native before inventory loads");
    Check(defaults.UseLocal(source, 0, _ => false), "Unowned mapping should remain available");
}

var settings = SampleSettings();
settings.Validate();
Check(settings.Resolve(1207, 1207) == 1207, "Selecting the base skin should preserve its design ID");
Check(settings.Next(1207, 1207) == "001297", "First click should choose target");
settings.SelectedSkins["001207"] = "001297";
Check(settings.Resolve(1207, 1207) == 1297, "Selected target must change design ID");
settings.Enabled = false;
Check(!settings.HasSource(1207), "Master switch must disable the local Skin button");
Check(settings.Resolve(1207, 1207) == 1207, "Master switch must restore native appearance");
Check(settings.Resolve(1207, 1298) == 1298, "Master switch must preserve a native server skin");
Check(settings.Mappings[0].Enabled && settings.SelectedSkins["001207"] == "001297", "Master switch cannot discard per-costume settings");
settings.Enabled = true;
Check(settings.Resolve(1207, 1207) == 1297, "Re-enabling must restore the selected skin");
Check(settings.ResolveLobbyAnimationTarget(1207) == "001297", "Animation mapping is enabled by default");
settings.SelectedSkins["001207"] = "001207";
Check(settings.Resolve(1207, 1207) == 1207, "Skin selection can return to the original appearance");
Check(settings.ResolveLobbyAnimationTarget(1207) == "001297", "Animation mapping remains independent from skin selection");
settings.Mappings[0].AnimationEnabled = false;
Check(settings.ResolveLobbyAnimationTarget(1207) == null, "Per-mapping animation switch must disable the animation mapping");
Check(settings.Resolve(1207, 1207) == 1207, "Disabling animation must not alter skin selection behavior");
settings.SelectedSkins["001207"] = "001297";
Check(settings.Resolve(1207, 1207) == 1297, "Skin mapping remains active while animation switch is off");
settings.Mappings[0].AnimationEnabled = true;
Check(settings.ResolveLobbyAnimationTarget(1207) == "001297", "Re-enabling animation mapping must restore it");
settings.Enabled = false;
Check(settings.ResolveLobbyAnimationTarget(1207) == null, "Master switch must disable lobby animation mapping too");
settings.Enabled = true;
Check(settings.Next(1207, 1297) == "001207", "Second click should restore base");
Check(settings.Resolve(202, 299) == 299, "Unmapped costumes must preserve native appearance");
settings.Mappings[0].Enabled = false;
Check(settings.Resolve(1207, 1207) == 1207, "Disabled mapping should restore native ID");
settings.Validate();
settings.Mappings[0].Enabled = true;
Check(settings.Resolve(1207, 1207) == 1297, "Re-enabling preserves preference");
settings.Mappings.Add(new SkinMapping { SourceId = "001207", TargetId = "001206" });
Check(settings.Next(1207, 1297) == "001206", "Multiple skins should cycle in order");
Check(settings.Next(1207, 1206) == "001207", "Cycle should include base");
settings.Mappings[0].Enabled = false;
Check(settings.Resolve(1207, 1297) == 1207, "Disabled target falls back to base when other skins are enabled");
Check(settings.SelectedSkins["001207"] == "001297", "Resolving cannot mutate saved selection");
settings.Mappings.Add(new SkinMapping { SourceId = "001206", TargetId = "001207" }); Reject(settings);
settings.Mappings.RemoveAt(2);
settings.Mappings.Add(new SkinMapping { SourceId = "001207", TargetId = "001206" }); Reject(settings);
settings.Mappings.RemoveAt(2);
settings.SelectedSkins["001207"] = "001201"; Reject(settings);
settings = SampleSettings(); settings.Mappings[0].SourceId = "1207"; Reject(settings);
Check(!SkinSettings.ValidId("００１２０７") && !SkinSettings.ValidId("000000"), "IDs must use six ASCII digits");
Console.WriteLine($"Skin policy: {count} checks passed");
