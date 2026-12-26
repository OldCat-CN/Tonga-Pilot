using System;
using System.Collections.Generic;
using System.Drawing;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    private static void VerifyLauncherUpdateCardCacheState()
    {
        using var card = new LauncherUpdateCard();
        var manifest = new LauncherReleaseManifest(
            LauncherReleaseManifest.LegacySchemaVersion,
            new LauncherSemanticVersion(9, 9, 9, null),
            "v9.9.9",
            new string('A', 64),
            "缓存更新日志",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [LauncherLocalization.SimplifiedChinese] = "缓存更新日志",
                [LauncherLocalization.English] = "Cached release notes"
            },
            new[]
            {
                new LauncherReleaseAsset("framework-dependent", "update.zip", 1, new string('B', 64))
            });

        card.ShowCachedManifest(manifest, new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));
        if (card.IsUpdateActionVisible)
            throw new InvalidOperationException("Cached release notes must not enable an update action before a check.");
        if (!HasCachedNotes(card))
            throw new InvalidOperationException("Cached release notes were not shown.");

        card.SetCheckFailed();
        if (card.IsUpdateActionVisible || !HasCachedNotes(card))
            throw new InvalidOperationException("A failed update check must keep cached notes without enabling an update.");

        card.SetSourceRegression();
        if (card.IsUpdateActionVisible || !HasCachedNotes(card))
            throw new InvalidOperationException("An older update source must keep cached notes without enabling an update.");

        card.ApplyCheckResult(
            manifest,
            manifest.FindAsset("framework-dependent"),
            updateAvailable: true,
            new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));
        if (!card.IsUpdateActionVisible)
            throw new InvalidOperationException("A confirmed update should enable the update action.");
    }

    private static void VerifyLauncherUpdateCardStableCheckLayout()
    {
        using var card = new LauncherUpdateCard();
        var manifest = new LauncherReleaseManifest(
            LauncherReleaseManifest.LegacySchemaVersion,
            new LauncherSemanticVersion(9, 9, 9, null),
            "v9.9.9",
            new string('A', 64),
            "缓存更新日志",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [LauncherLocalization.SimplifiedChinese] = "缓存更新日志",
                [LauncherLocalization.English] = "Cached release notes"
            },
            new[]
            {
                new LauncherReleaseAsset("framework-dependent", "update.zip", 1, new string('B', 64))
            });
        var updatedAt = new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero);
        card.ShowCachedManifest(manifest, updatedAt);

        var notesText = card.NotesBox.Text;
        var notesTextChanges = 0;
        card.NotesBox.TextChanged += (_, _) => notesTextChanges++;
        card.PrepareCheckDisplay();
        var cardBounds = new RectangleF(0, 0, 460, 560);
        card.LayoutCanvas(cardBounds, 1f);
        var checkingNotesBounds = card.CanvasNotesBounds;
        if (checkingNotesBounds.Width <= 2f || checkingNotesBounds.Height <= 2f)
            throw new InvalidOperationException("The cached notes region must have a non-empty checking layout.");

        card.BeginCheck();
        card.LayoutCanvas(cardBounds, 1f);
        if (card.CanvasNotesBounds != checkingNotesBounds)
            throw new InvalidOperationException("Starting the check must not move or resize the cached notes region.");

        card.ApplyCheckResult(manifest, asset: null, updateAvailable: false, updatedAt);
        card.LayoutCanvas(cardBounds, 1f);
        if (card.CanvasNotesBounds != checkingNotesBounds)
            throw new InvalidOperationException("An unchanged check result must keep the cached notes region stable.");
        if (notesTextChanges != 0 || !string.Equals(card.NotesBox.Text, notesText, StringComparison.Ordinal))
            throw new InvalidOperationException("An unchanged check result must not rewrite the native notes text.");
        if (card.IsUpdateActionVisible)
            throw new InvalidOperationException("An unchanged check result must not enable the update action.");
    }

    private static bool HasCachedNotes(LauncherUpdateCard card) =>
        card.NotesBox.Text.Contains("缓存更新日志", StringComparison.Ordinal) ||
        card.NotesBox.Text.Contains("Cached release notes", StringComparison.Ordinal);
}
