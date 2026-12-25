namespace TongaPilot.Core;

/// <summary>Legacy aliases are input-only. Canonical writes always use native keys.</summary>
internal static class ServerSettingsMigration
{
    internal const string PreRoundKey = "Game.DisablePreRound";
    private sealed record Alias(string[] Targets, bool Inverted = false);
    private static readonly Dictionary<string, Alias> ProfileAliases = new(StringComparer.Ordinal)
    {
        ["SyncedBFSettings.Kit3Enabled"] = new(new[] { "GameSettings.Generic_EnableAssaultKit" }),
        ["SyncedBFSettings.Kit4Enabled"] = new(new[] { "GameSettings.Generic_EnableMedicKit" }),
        ["SyncedBFSettings.Kit2Enabled"] = new(new[] { "GameSettings.Generic_EnableSupportKit" }),
        ["SyncedBFSettings.Kit1Enabled"] = new(new[] { "GameSettings.Generic_EnableScoutKit" }),
        ["SyncedBFSettings.EnableAntiVehicleLaunchers"] = new(new[] { "GameSettings.Generic_EnableAntiVehicleLaunchers" }),
        ["SyncedBFSettings.EnableAntiInfantryLaunchers"] = new(new[] { "GameSettings.Generic_EnableAntiInfantryLaunchers" }),
        ["SyncedBFSettings.EnableAmmoSupplyGadgets"] = new(new[] { "GameSettings.Generic_EnableAmmoSupplyGadgets" }),
        ["SyncedBFSettings.EnableHealingSupplyGadgets"] = new(new[] { "GameSettings.Generic_EnableHealingSupplyGadget" }),
        ["SyncedBFSettings.EnableSelfHealGadgets"] = new(new[] { "GameSettings.Generic_EnableSelfHealGadgets" }),
        ["SyncedBFSettings.EnableHandGrenades"] = new(new[] { "GameSettings.Generic_EnableHandGranades" }),
        ["SyncedBFSettings.EnableBuildTools"] = new(new[] { "GameSettings.Generic_EnableBuildTools" }),
        ["SyncedBFSettings.EnableReinforcementGadget"] = new(new[] { "GameSettings.Generic_EnableReinforcementGadget" }),
        ["SyncedBFSettings.EnableGadgets"] = new(new[] { "GameSettings.Gadgets_EnableGadgets" }),
        ["SyncedSoldierSettings.AimAssistRotationEnabled"] = new(new[] { "GameSettings.Generic_EnableAimAssistRotation" }),
        ["SyncedSoldierSettings.AimAssistSlowdownEnabled"] = new(new[] { "GameSettings.Generic_EnableAimAssistSlowdown" }),
        ["Official.Other.Compass"] = new(new[] { "GameSettings.EnableCompass" }),
        ["SyncedGame.EnableFriendlyFire"] = new(new[] { "GameSettings.EnableFriendlyFire" }),
        ["BFServer.EnableKillCam"] = new(new[] { "GameSettings.Generic_EnableKillCam" }),
        ["SyncedBFSettings.EnableMinimap"] = new(new[] { "GameSettings.EnableMinimap" }),
        ["SyncedGame.ForceReloadWholeMags"] = new(new[] { "GameSettings.Generic_EnableForceReloadWholeMags" }),
        ["SyncedGame.EnableRegenerateHealth"] = new(new[] { "GameSettings.Generic_EnableRegenerateHealth" }),
        ["SyncedBFSettings.EnableNameTag"] = new(new[] { "GameSettings.EnableNametags" }),
        ["SyncedBFSettings.OnlySquadLeaderSpawn"] = new(new[] { "GameSettings.Squad_EnableOnlySquadLeaderSpawn" }),
        ["SyncedGame.Enable3PVehicleCamera"] = new(new[] { "GameSettings.Generic_Enable3pVehicleCamera" }),
        ["SyncedBFSettings.NoHud"] = new(new[] { "GameSettings.EnableHUD" }, true),
        ["SyncedGame.BulletDamageModifier"] = new(new[] { "GameSettings.Generic_SetBulletDamageScale" }),
        ["SyncedBFSettings.TicketCountScale"] = new(new[] { "GameSettings.Generic_TicketCountScale" }),
        ["Server.SoldierRespawnTimeScale"] = new(new[] { "GameSettings.Generic_SetSoldierRespawnTimeScale" }),
        ["Server.VehicleRespawnTimeScale"] = new(new[] { "GameSettings.Generic_SetVehicleRespawnTimeScale" }),
        ["SyncedBFSettings.RoundTimeLimit"] = new(new[] { "GameSettings.Generic_RoundTimeLimit" }),
        ["SyncedBFSettings.EnableAirVehicles"] = new(new[] { "GameSettings.Vehicle_AllowCombatAir" }),
        ["SyncedBFSettings.EnableLandVehicles"] = new(new[] { "GameSettings.Vehicle_AllowCombatLand" }),
        ["Official.Vehicles.Transport"] = new(new[] { "GameSettings.Vehicle_AllowTransportLand", "GameSettings.Vehicle_AllowTransportSea" }),
        ["Official.Vehicles.Water"] = new(new[] { "GameSettings.Vehicle_AllowCombatSea" }),
        ["SyncedBFSettings.EnableAssaultRifles"] = new(new[] { "GameSettings.Generic_EnableAssaultRifles" }),
        ["SyncedBFSettings.EnableSemiAutoRifle"] = new(new[] { "GameSettings.Generic_EnableSemiAutoRifles" }),
        ["SyncedBFSettings.EnableBoltActionCarbines"] = new(new[] { "GameSettings.Generic_EnableBoltActionCarbines" }),
        ["SyncedBFSettings.EnableSubMachineGun"] = new(new[] { "GameSettings.Generic_EnableSubmachineGuns" }),
        ["SyncedBFSettings.EnableLightMachineGun"] = new(new[] { "GameSettings.Generic_EnableLightMachineGuns" }),
        ["SyncedBFSettings.EnableMediumMachineGuns"] = new(new[] { "GameSettings.Generic_EnableMediumMachineGuns" }),
        ["SyncedBFSettings.EnableShotguns"] = new(new[] { "GameSettings.Generic_EnableShotguns" }),
        ["SyncedBFSettings.EnableAntiMaterielRifles"] = new(new[] { "GameSettings.Generic_EnableAntiMaterielRifles" }),
        ["SyncedBFSettings.EnableSingleActionRifle"] = new(new[] { "GameSettings.Generic_EnableSingleActionRifles" }),
        ["SyncedBFSettings.EnablePistolCarbines"] = new(new[] { "GameSettings.Generic_EnablePistolCarbines" }),
        ["SyncedBFSettings.EnableSelfLoadingRifles"] = new(new[] { "GameSettings.Generic_EnableSelfLoadingRifles" }),
        ["SyncedBFSettings.EnableHandguns"] = new(new[] { "GameSettings.Generic_EnableHandguns" }),
        ["Official.Weapons.Grenades"] = new(new[] { "GameSettings.Generic_EnableHandGranades" }),
        ["SyncedBFSettings.EnableMeleeWeapons"] = new(new[] { "GameSettings.Generic_EnableMeleeWeapons" }),
        ["SyncedBFSettings.EnableExplosives"] = new(new[] { "GameSettings.Gadgets_EnableExplosives" }),
    };

    internal static bool IsLegacyKey(string key) => ProfileAliases.ContainsKey(key) ||
        key is PreRoundKey or "SyncedBFSettings.EnableMinimapSpotting" or "SyncedBFSettings.Enable3dSpotting";

    internal static bool? ReadPreRound(IReadOnlyDictionary<string, string> values)
    {
        if (!values.TryGetValue(PreRoundKey, out var raw)) return null;
        return raw.Trim().ToLowerInvariant() switch { "1" or "true" => true, "0" or "false" => false, _ => null };
    }

    internal static void Import(Dictionary<string, string> destination, IReadOnlyDictionary<string, string> source, bool textCommands)
    {
        // Legacy aliases fill gaps. Native keys in the same input always win.
        foreach (var entry in ProfileAliases)
        {
            if (!source.TryGetValue(entry.Key, out var sourceValue)) continue;
            var pair = new KeyValuePair<string, string>(entry.Key, sourceValue);
            var alias = entry.Value;
            var targets = alias.Targets;
            if (textCommands && pair.Key.StartsWith("SyncedBFSettings.Kit", StringComparison.Ordinal))
            {
                targets = pair.Key switch
                {
                    "SyncedBFSettings.Kit1Enabled" => new[] { "GameSettings.Generic_EnableAssaultKit" },
                    "SyncedBFSettings.Kit2Enabled" => new[] { "GameSettings.Generic_EnableMedicKit" },
                    "SyncedBFSettings.Kit3Enabled" => new[] { "GameSettings.Generic_EnableSupportKit" },
                    "SyncedBFSettings.Kit4Enabled" => new[] { "GameSettings.Generic_EnableScoutKit" },
                    _ => targets
                };
            }
            var raw = pair.Value;
            if (alias.Inverted)
            {
                var value = raw.Trim().ToLowerInvariant();
                raw = value is "0" or "false" ? "1" : value is "1" or "true" ? "0" : raw;
            }
            foreach (var key in targets)
                if (!source.ContainsKey(key) && !destination.ContainsKey(key)) destination[key] = raw;
        }
        foreach (var pair in source)
            if (ServerSettingsCatalog.ByKey.ContainsKey(pair.Key)) destination[pair.Key] = pair.Value;
    }
}
