using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace TongaPilot.Core;

/// <summary>
/// Small launcher-maintained category field. It is shown immediately when the
/// catalog page opens and is updated only after a complete catalog snapshot has
/// been validated. The built-in defaults mirror the initial published catalog;
/// future categories are added incrementally from newly fetched snapshots.
/// </summary>
public static class ModCatalogCategoryCache
{
    public const int CurrentSchemaVersion = 1;
    public const int MaximumCacheBytes = 256 * 1024;

    public static IReadOnlyList<ModCatalogCategory> Defaults { get; } = new[]
    {
        Category("weapons", 10, "武器与步兵", "Weapons & Infantry",
            "步兵武器、配件、配备、弹药与兵种装备的调整或新增。",
            "New or adjusted infantry weapons, attachments, gadgets, ammunition, and class equipment."),
        Category("vehicles", 20, "载具", "Vehicles",
            "新载具、载具武器、乘员与槽位、操控、装备和容量调整。",
            "New vehicles, vehicle weapons, crew and slots, handling, equipment, and capacity changes."),
        Category("maps-modes", 30, "地图与模式", "Maps & Modes",
            "地图变体、天气与时间、目标与出生点，以及游戏模式规则。",
            "Map variants, weather and time of day, objectives and spawns, and game-mode rules."),
        Category("characters-cosmetics", 40, "角色与外观", "Characters & Cosmetics",
            "阵营、士兵模型、制服、皮肤、旗帜和外观替换。",
            "Factions, soldier models, uniforms, skins, flags, and cosmetic replacements."),
        Category("gameplay", 50, "玩法与人机", "Gameplay & Bots",
            "人机、平衡、重生、进度、经济和综合机制调整。",
            "Bots, balance, respawning, progression, economy, and broader mechanical changes."),
        Category("visual-audio", 60, "画面与音效", "Visuals & Audio",
            "光照、贴图、模型替换、特效、音效和语音。",
            "Lighting, textures, model replacements, effects, sound, and voice."),
        Category("ui-qol", 70, "界面与体验", "UI & Quality of Life",
            "HUD、菜单、输入、界面和易用性改进。",
            "HUD, menus, input, interface, and usability improvements."),
        Category("server-tools", 80, "服务端与工具", "Server & Tools",
            "服务端插件、管理工具、安装器和辅助程序；综合整合包使用 collection 表达。",
            "Server plugins, administration tools, installers, and utilities; integration packs belong in collections.")
    };

    public static IReadOnlyList<ModCatalogCategory>? TryLoad(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            var file = new FileInfo(path);
            if (!file.Exists || file.Length <= 0 || file.Length > MaximumCacheBytes)
                return null;
            var document = JsonSerializer.Deserialize<CategoryCacheDocument>(
                File.ReadAllText(path, Encoding.UTF8), JsonHelpers.PrettyOptions);
            if (document is null ||
                document.SchemaVersion != CurrentSchemaVersion ||
                document.Categories is null ||
                document.Categories.Count == 0)
                return null;
            var result = DocumentToCategories(document.Categories);
            return result.Count > 0 ? result : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool TrySave(string path, IReadOnlyList<ModCatalogCategory> categories)
    {
        ArgumentNullException.ThrowIfNull(categories);
        if (string.IsNullOrWhiteSpace(path) || categories.Count == 0)
            return false;
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var document = new CategoryCacheDocument
            {
                SchemaVersion = CurrentSchemaVersion,
                Categories = categories
                    .OrderBy(category => category.Order)
                    .ThenBy(category => category.Id, StringComparer.Ordinal)
                    .Select(category => new CategoryDto
                    {
                        Id = category.Id,
                        Order = category.Order,
                        Name = new Dictionary<string, string>
                        {
                            ["zh-CN"] = category.Name.Chinese,
                            ["en"] = category.Name.English
                        },
                        Description = new Dictionary<string, string>
                        {
                            ["zh-CN"] = category.Description.Chinese,
                            ["en"] = category.Description.English
                        }
                    })
                    .ToList()
            };
            File.WriteAllText(temporaryPath,
                JsonSerializer.Serialize(document, JsonHelpers.PrettyOptions) + Environment.NewLine,
                new UTF8Encoding(false));
            File.Move(temporaryPath, path, overwrite: true);
            return true;
        }
        catch
        {
            try
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
            catch
            {
                // Cache cleanup is best effort.
            }

            return false;
        }
    }

    private static IReadOnlyList<ModCatalogCategory> DocumentToCategories(IEnumerable<CategoryDto> source)
    {
        var result = new List<ModCatalogCategory>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in source)
        {
            if (item is null ||
                string.IsNullOrWhiteSpace(item.Id) ||
                !ids.Add(item.Id) ||
                !TryReadLocalized(item.Name, out var name) ||
                !TryReadLocalized(item.Description, out var description))
            {
                return Array.Empty<ModCatalogCategory>();
            }

            result.Add(new ModCatalogCategory(item.Id, item.Order, name, description));
        }

        return result;
    }

    private static bool TryReadLocalized(Dictionary<string, string>? values, out LocalizedCatalogText text)
    {
        text = new LocalizedCatalogText(string.Empty, string.Empty);
        if (values is null ||
            !values.TryGetValue("zh-CN", out var chinese) ||
            !values.TryGetValue("en", out var english) ||
            string.IsNullOrWhiteSpace(chinese) ||
            string.IsNullOrWhiteSpace(english))
        {
            return false;
        }

        text = new LocalizedCatalogText(chinese, english);
        return true;
    }

    private static ModCatalogCategory Category(
        string id, int order, string chineseName, string englishName,
        string chineseDescription, string englishDescription) =>
        new(id, order,
            new LocalizedCatalogText(chineseName, englishName),
            new LocalizedCatalogText(chineseDescription, englishDescription));

    private sealed class CategoryCacheDocument
    {
        public int SchemaVersion { get; set; }
        public List<CategoryDto>? Categories { get; set; }
    }

    private sealed class CategoryDto
    {
        public string Id { get; set; } = string.Empty;
        public int Order { get; set; }
        public Dictionary<string, string>? Name { get; set; }
        public Dictionary<string, string>? Description { get; set; }
    }
}
