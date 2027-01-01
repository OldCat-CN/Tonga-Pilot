using TongaPilot.Core;

namespace TongaPilot.Application.Services;

public sealed record PluginDetailBadge(
    string Text,
    UserMessageKind Kind = UserMessageKind.Information);

public sealed record PluginDetailDependency(
    string Label,
    string Value,
    string Note = "");

public sealed record PluginDetailFact(
    string Label,
    string Value,
    bool Monospace = false);

/// <summary>
/// Localized, read-only data shown by the MOD detail dialog. It contains
/// display strings only and grants no install, enable or launch authority.
/// </summary>
public sealed record PluginDetailsPresentation(
    string Title,
    string Summary,
    string Description,
    string MetaText,
    string StateText,
    UserMessageKind StateKind,
    string VersionText,
    IReadOnlyList<PluginDetailBadge> Badges,
    IReadOnlyList<string> Tags,
    IReadOnlyList<PluginDetailDependency> Dependencies,
    string DependencyNote,
    string SourceName,
    string SourceVersion,
    string SourceMatchText,
    IReadOnlyList<PluginDetailFact> TechnicalFacts,
    string SourceUrl,
    string? IconPath,
    string UpdatedText);
