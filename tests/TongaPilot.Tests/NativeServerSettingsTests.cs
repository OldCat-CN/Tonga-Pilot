using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static Task ServerRulesEditorSurfaces()
    {
        var full = ServerSettingsCatalog.Groups.SelectMany(g => ServerSettingsCatalog.PanelInGroup(g.Group)).ToArray();
        var setup = ServerSettingsCatalog.Groups.SelectMany(g => ServerSettingsCatalog.PanelInGroup(g.Group, true)).ToArray();
        Check(full.Length == 47 && full.Select(d => d.RawKey).Distinct().Count() == 47,
            "server settings editor must expose 47 visible native fields");
        Check(setup.Length == 47 && !setup.Any(d => d.Key is
            ServerSettingsCatalog.TicketCountScaleKey or ServerSettingsCatalog.RoundTimeLimitKey),
            "both rule panels leave tickets and round time to room settings");
        Check(full.Count(d => d.RuntimeField == "Generic_EnableHandGranades") == 1,
            "grenades must have one control");
        Check(full.Count(d => d.RuntimeField.StartsWith("Vehicle_AllowTransport", StringComparison.Ordinal)) == 2,
            "land and sea transport must be independent");
        var carbine = ServerSettingsCatalog.ByKey["GameSettings.Generic_EnableBoltActionCarbines"];
        Check(carbine.Label == "手动枪机卡宾枪" && carbine.RuntimeField == "Generic_EnableBoltActionCarbines",
            "carbine wording must preserve its native field");
        var originalLanguage = LauncherLocalization.CurrentLanguage;
        try
        {
            LauncherLocalization.SetLanguage(LauncherLocalization.English);
            foreach (var pair in new[]
            {
                ("开始下一回合", "Start Next Round"),
                ("载入当前配置", "Load Current Configuration"),
                ("手动枪机卡宾枪", "Bolt Action Carbines"),
                ("已启用", "Enabled"),
                ("已停用", "Disabled"),
                ("没有未保存的修改", "No unsaved changes")
            })
                Check(LauncherLocalization.T(pair.Item1) == pair.Item2, "updated English caption " + pair.Item1);
            Check(LauncherLocalization.F("{0} 启用 / {1} 项", 13, 13) == "13 enabled / 13 items",
                "server rules enabled summary English caption");
            Check(LauncherLocalization.F("{0} 项待保存", 2) == "2 pending",
                "server rules pending summary English caption");
            Check(LauncherLocalization.F("{0} 启用 · {1} 停用 · {2} 项待保存", 46, 3, 0) ==
                  "46 enabled · 3 disabled · 0 pending", "server rules page summary English caption");
        }
        finally
        {
            LauncherLocalization.SetLanguage(originalLanguage);
        }
        return Task.CompletedTask;
    }

    private static Task ServerSettingsCatalogAndProfile()
    {
        var all = ServerSettingsCatalog.All;
        Check(all.Count == 49 && ServerSettingsCatalog.Supported.Count == 49 &&
              ServerSettingsCatalog.Official.Count == 49 && ServerSettingsCatalog.Extensions.Count == 0,
            "native catalog counts");
        var counts = new[] { 4, 10, 12, 5, 5, 13 };
        foreach (var group in ServerSettingsCatalog.Groups)
            Check(ServerSettingsCatalog.InGroup(group.Group).Count() == counts[(int)group.Group], "group count " + group.Group);
        Check(all.Count(d => d.Kind == ServerSettingValueKind.Boolean) == 44 &&
              all.Count(d => d.Kind == ServerSettingValueKind.PercentFactor) == 4 &&
              all.Count(d => d.Kind == ServerSettingValueKind.Percent) == 1, "native types");
        Check(all.Select(d => d.Key).Distinct().Count() == 49 && all.Select(d => d.RuntimeKey).Distinct().Count() == 49,
            "native keys and readbacks must be unique");
        foreach (var d in all)
        {
            Check(d.Key == "GameSettings." + d.RuntimeField && d.RawKey == d.Key &&
                  d.RuntimeGroup == "official/" + d.Group.ToString().ToLowerInvariant() &&
                  d.IsSupported && d.ShowInPanel && !d.IsInverted && !d.IsMappingUnverified &&
                  ServerSettingsCatalog.GameSettingKeysFor(d).SequenceEqual(new[] { d.Key }), "one-to-one native mapping " + d.Key);
        }
        var profile = ServerSettingsProfile.CreateDefault();
        Check(profile.Values.Count == 49 && profile.ExtraLines.Count == 0, "default shape");
        var baseline = profile.FormatRuntimeText();
        Check(baseline.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length == 49, "49 runtime lines");
        Check(profile.GetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey]) == 199, "ticket default");
        foreach (var d in all)
        {
            var changed = profile.Clone();
            if (d.Kind == ServerSettingValueKind.Boolean)
            {
                foreach (var enabled in new[] { false, true })
                {
                    changed.SetBoolean(d, enabled);
                    Check(changed.GetBoolean(d) == enabled &&
                          ServerSettingsCatalog.SerializeBoolean(d, enabled) == (enabled ? "1" : "0"), "positive flag " + d.Key);
                    var imported = ServerSettingsProfile.FromDocument(ServerSettingsDocument.Parse(changed.FormatText()));
                    Check(imported.GetBoolean(d) == enabled, "flag text round-trip " + d.Key);
                }
                changed.SetBoolean(d, !profile.GetBoolean(d));
            }
            else
            {
                foreach (var percent in new[] { 0, 1, 99, 100, 211, d.MaxPercent })
                {
                    changed.SetPercent(d, percent);
                    Check(changed.GetPercent(d) == percent, "percent round-trip " + d.Key);
                    var imported = ServerSettingsProfile.FromDocument(ServerSettingsDocument.Parse(changed.FormatText()));
                    Check(imported.GetPercent(d) == percent, "percent text round-trip " + d.Key);
                }
                foreach (var invalid in new[] { "NaN", "Infinity", "-1", "invalid",
                    d.Kind == ServerSettingValueKind.PercentFactor ? "3.01" : "501" })
                    Check(!ServerSettingsCatalog.TryParsePercent(d, invalid, out _), "invalid numeric value accepted " + d.Key);
                changed.SetPercent(d, 50);
            }
            foreach (var other in all.Where(other => other != d))
                Check(changed.GetRaw(other) == profile.GetRaw(other), "crossed independent field " + d.Key + " / " + other.Key);
            var roundTrip = ServerSettingsProfile.FromDocument(ServerSettingsDocument.Parse(changed.FormatText()));
            Check(roundTrip.FormatRuntimeText() == changed.FormatRuntimeText(), "canonical text round-trip " + d.Key);
        }
        profile.ExtraLines.AddRange(new[] { "# export comment", "Unknown.Custom 7", "" });
        var normalized = profile.FormatText();
        for (var i = 0; i < 3; i++) profile.Normalize();
        Check(profile.FormatText() == normalized, "normalization must be idempotent");
        Check(profile.FormatText().Contains("Unknown.Custom 7") && !profile.FormatRuntimeText().Contains("Unknown.Custom"),
            "unknown lines are export-only");
        Check(profile.FormatRuntimeText() == baseline, "export-only lines changed native snapshot");

        var root = Path.Combine(Path.GetTempPath(), "TongaPilotNativeRules-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(root, "rules.json");
            ServerSettingsProfileStore.Save(path, profile);
            var reloaded = ServerSettingsProfileStore.Load(path)!;
            Check(reloaded.SchemaVersion == 2 && reloaded.Values.Count == 49 && reloaded.FormatText() == profile.FormatText(),
                "canonical JSON round-trip");
            // JSON aliases preserve the old launcher's UI meaning. Native values win.
            File.WriteAllText(path, """
                {"schemaVersion":1,"values":{
                  "Official.Weapons.Grenades":"0","SyncedBFSettings.EnableHandGrenades":"1",
                  "Official.Vehicles.Transport":"0","GameSettings.Vehicle_AllowTransportSea":"1",
                  "SyncedBFSettings.NoHud":"1","Game.DisablePreRound":"0",
                  "SyncedBFSettings.EnableMinimapSpotting":"0","SyncedBFSettings.Enable3dSpotting":"0"
                },"extraLines":["GameSettings.EnableHUD 1","# preserve","Unknown.Test 3"]}
                """, new UTF8Encoding(false));
            var migrated = ServerSettingsProfileStore.Load(path)!;
            Check(migrated.Values.Count == 49 && migrated.LegacyDisablePreRound == false &&
                  migrated.GetRaw(ServerSettingsCatalog.ByKey["GameSettings.EnableHUD"]) == "0" &&
                  migrated.GetRaw(ServerSettingsCatalog.ByKey["GameSettings.Generic_EnableHandGranades"]) == "1" &&
                  migrated.GetRaw(ServerSettingsCatalog.ByKey["GameSettings.Vehicle_AllowTransportLand"]) == "0" &&
                  migrated.GetRaw(ServerSettingsCatalog.ByKey["GameSettings.Vehicle_AllowTransportSea"]) == "1",
                "legacy priority, HUD inversion, transport split or pre-round migration");
            Check(!migrated.FormatRuntimeText().Contains("Spotting") && !migrated.FormatRuntimeText().Contains("PreRound") &&
                  !migrated.FormatRuntimeText().Contains("Unknown.Test"), "obsolete commands escaped migration");
            File.WriteAllText(Path.Combine(root, "room.json"), "{\"schemaVersion\":2,\"tickRate\":1}");
            var room = LauncherRoomProfileStore.Load(Path.Combine(root, "room.json"), migrated)!;
            Check(!room.DisablePreRound && room.TickRate == 1 && room.SchemaVersion == 3, "room pre-round migration");
            room.DisablePreRound = true;
            LauncherRoomProfileStore.Save(Path.Combine(root, "room.json"), room);
            Check(LauncherRoomProfileStore.Load(Path.Combine(root, "room.json"), migrated)!.DisablePreRound,
                "legacy rules overwrote schema 3 room choice");
            ServerSettingsProfileStore.Save(path, migrated);
            Check(!File.ReadAllText(path).Contains("SyncedBFSettings") && !File.ReadAllText(path).Contains("Game.DisablePreRound"),
                "legacy aliases must not be saved");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        return Task.CompletedTask;
    }

    private static Task ServerSettingsKitMapping()
    {
        var oldIds = new[] { "Kit3Enabled", "Kit4Enabled", "Kit2Enabled", "Kit1Enabled" };
        var classes = new[] { "Assault", "Medic", "Support", "Scout" };
        var legacy = new[] { "scouts", "support", "assault", "medic" };
        for (var disabled = 0; disabled < 4; disabled++)
        {
            var jsonProfile = new ServerSettingsProfile
            {
                SchemaVersion = 1,
                Values = new() { ["SyncedBFSettings." + oldIds[disabled]] = "0" }
            };
            jsonProfile.Normalize();
            var textProfile = ServerSettingsProfile.FromDocument(ServerSettingsDocument.Parse(
                "SyncedBFSettings.Kit" + (disabled + 1) + "Enabled 0\n"));
            for (var i = 0; i < 4; i++)
            {
                var d = ServerSettingsCatalog.ByKey["GameSettings.Generic_Enable" + classes[i] + "Kit"];
                Check(jsonProfile.GetBoolean(d) == (i != disabled) && textProfile.GetBoolean(d) == (i != disabled),
                    "legacy JSON and native text kit numbering " + classes[i]);
                Check(d.LegacyRuntimeKey == "kits/" + legacy[i], "V9 kit alias");
                Check(PublicRoomSettingsCatalog.TryGetBinding(d, out var publicField) &&
                      publicField.GroupKey == "kits" && publicField.FieldKey == legacy[i],
                    "public kit mapping");
            }
        }
        var imported = ServerSettingsProfile.FromDocument(ServerSettingsDocument.Parse(
            "SyncedBFSettings.Kit1Enabled 0\nGameSettings.Generic_EnableAssaultKit 1\nSyncedBFSettings.NoHud 1\n"));
        Check(imported.GetBoolean(ServerSettingsCatalog.ByKey["GameSettings.Generic_EnableAssaultKit"]) &&
              !imported.GetBoolean(ServerSettingsCatalog.ByKey["GameSettings.EnableHUD"]), "native key priority and HUD import");
        return Task.CompletedTask;
    }

    private static Task RuntimeSettingsSnapshotParsing()
    {
        var profile = ServerSettingsProfile.CreateDefault();
        profile.SetBoolean(ServerSettingsCatalog.ByKey["GameSettings.Vehicle_AllowTransportSea"], false);
        profile.SetBoolean(ServerSettingsCatalog.ByKey["GameSettings.EnableHUD"], false);
        var payload = BuildServerRulesReadback(profile);
        Check(RuntimeSettingsSnapshot.TryCreate(new RconMessage(payload), out var snapshot) && snapshot.RawValues.Count == 49,
            "complete 49-field readback");
        foreach (var d in ServerSettingsCatalog.All)
            Check(snapshot.TryGetRaw(d, out var raw) && raw == profile.GetRaw(d), "native readback " + d.Key);
        Check(RuntimeSettingsSnapshot.TryCreate(new RconMessage(new JsonObject
            { ["mainsettings"] = payload.DeepClone() }), out var nested) && nested.RawValues.Count == 49, "nested shape");
        Check(RuntimeSettingsSnapshot.TryCreate(new RconMessage((JsonObject)payload["settings"]!.DeepClone()), out var top) &&
              top.RawValues.Count == 49, "top-level shape");
        var legacyPayload = new JsonObject
        {
            ["settings"] = new JsonObject
            {
                ["misc"] = new JsonObject { ["hud"] = false, ["unknown"] = 5, ["3d spotting"] = true },
                ["weapons"] = new JsonObject { ["melee"] = false },
                ["vehicles"] = new JsonObject { ["transport"] = false },
                ["scales"] = new JsonObject { ["ticket count"] = 2.11, ["round time limit"] = 500 }
            }
        };
        Check(RuntimeSettingsSnapshot.TryCreate(new RconMessage(legacyPayload), out var old) &&
              old.TryGetBoolean(ServerSettingsCatalog.ByKey["GameSettings.EnableHUD"], out var hud) && !hud &&
              old.TryGetPercent(ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey], out var ticket) && ticket == 211,
            "legacy display conversion");
        Check(!old.Has(ServerSettingsCatalog.ByKey["GameSettings.Vehicle_AllowTransportLand"]) &&
              !old.Has(ServerSettingsCatalog.ByKey["GameSettings.Vehicle_AllowTransportSea"]) &&
              old.UnknownFields.Any(v => v.Contains("vehicles/transport")) && old.UnknownFields.Any(v => v.Contains("3d spotting")),
            "aggregate legacy transport cannot confirm independent native values");
        var official = (JsonObject)payload["settings"]!["official"]!;
        payload["settings"]!["misc"] = new JsonObject { ["hud"] = true };
        Check(RuntimeSettingsSnapshot.TryCreate(new RconMessage(payload), out var preferred) &&
              preferred.TryGetBoolean(ServerSettingsCatalog.ByKey["GameSettings.EnableHUD"], out hud) && !hud,
            "native readback priority");
        official["other"]!["EnableHUD"] = 2;
        payload["settings"]!.AsObject().Remove("misc");
        official["rules"]!["Generic_TicketCountScale"] = 100;
        official["rules"]!["Generic_RoundTimeLimit"] = 501;
        official["vehicles"]!.AsObject().Remove("Vehicle_AllowTransportSea");
        Check(RuntimeSettingsSnapshot.TryCreate(new RconMessage(payload), out var invalid) && invalid.RawValues.Count == 45,
            "invalid booleans, factor units, bounds and missing fields must not look valid");
        Check(!RuntimeSettingsSnapshot.TryCreate(new RconMessage(new JsonObject()), out _), "empty payload");
        var error = new RconMessage(new JsonObject { ["command"] = "error", ["m_Value"] = "Invalid setting format" });
        Check(RuntimeConsoleFeedback.TryCreate(error, out var feedback) && feedback.IsError && feedback.Value == "Invalid setting format",
            "console error capture");
        Check(RuntimeConsoleFeedback.TryCreate(new RconMessage(new JsonObject { ["command"] = "consoleval", ["m_Value"] = "1" }), out feedback) &&
              !feedback.IsError && feedback.Value == "1", "console value capture");
        Check(!RuntimeConsoleFeedback.TryCreate(new RconMessage(new JsonObject { ["command"] = "settings" }), out _), "unrelated console feedback");
        return Task.CompletedTask;
    }
}
