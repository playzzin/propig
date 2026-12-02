using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

internal sealed partial class WidgetLayoutStore
{
    private sealed class PresetDocument
    {
        public JsonElement? Profiles { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public PendingSwitch? Pending { get; set; }
    }

    private sealed record PendingSwitch(string Id, string Profile, WidgetLayoutPreset Previous);
    private readonly WidgetSettingsFile<PresetDocument> presetFile;

    private PresetDocument Presets(DesktopLayout layout, Action<PresetDocument>? change = null)
    {
        // Create a sidecar before a previous v1 writer can discard the candidate's embedded presets.
        var embedded = layout.SavedLayouts is { ValueKind: JsonValueKind.Object };
        return presetFile.ReadOrUpdate(() => new() { Profiles = embedded ? layout.SavedLayouts : null },
            change, persistNew: embedded);
    }

    internal void MigratePresets(DesktopLayout layout)
    {
        if (layout.SavedLayouts is not { ValueKind: JsonValueKind.Object } && !presetFile.Exists) return;
        state.ReadOrUpdate(Import, inspect: current =>
        {
            CheckVersion(current);
            var latest = current.Layouts.GetValueOrDefault(identity) ?? layout;
            if (!presetFile.Exists && latest.SavedLayouts == null)
                Presets(layout); // Preserve the candidate read at startup even if a v1 writer ran since.
            ReadPresetDocument(latest);
        });
    }

    private static void RecoverSwitch(PresetDocument document, string? activeSwitch)
    {
        if (document.Pending is not { } pending) return;
        if (pending.Id is { Length: > 0 } && pending.Id == activeSwitch && pending.Profile is { Length: > 0 } &&
            pending.Previous is { Name: WidgetLayoutPreset.PreviousName, Windows: not null } previous &&
            !previous.Windows.Values.Any(value => value is not { HasFiniteNumbers: true }))
        {
            var presets = WidgetLayoutPreset.Read(document.Profiles, pending.Profile);
            presets.RemoveAll(preset => preset.Name == WidgetLayoutPreset.PreviousName);
            presets.Add(previous);
            document.Profiles = WidgetLayoutPreset.Write(document.Profiles, pending.Profile, presets);
        }
        document.Pending = null;
    }

    private PresetDocument ReadPresetDocument(DesktopLayout layout)
    {
        var document = Presets(layout);
        if (document.Pending == null) return document;
        try { return Presets(layout, stored => RecoverSwitch(stored, layout.PresetSwitchId)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            RecoverSwitch(document, layout.PresetSwitchId);
            return document;
        }
    }

    internal List<WidgetLayoutPreset> ReadPresets(string? uid) => EditPresets(uid);

    internal List<WidgetLayoutPreset> EditPresets(string? uid, Action<List<WidgetLayoutPreset>>? edit = null)
    {
        ReadOrUpdate(); // Ensure the installation's active layout has been imported.
        var profile = PublicWidgetView.AccountProfileName(uid);
        List<WidgetLayoutPreset> result = [];
        state.ReadOrUpdate(Import, inspect: current =>
        {
            CheckVersion(current);
            var layout = current.Layouts.GetValueOrDefault(identity) ?? throw new InvalidDataException("The active widget layout is missing.");
            List<WidgetLayoutPreset> Read(PresetDocument document)
            {
                RecoverSwitch(document, layout.PresetSwitchId);
                return WidgetLayoutPreset.Read(document.Profiles, profile);
            }
            if (edit == null) result = WidgetLayoutPreset.Read(ReadPresetDocument(layout).Profiles, profile);
            else Presets(layout, document =>
            {
                result = Read(document);
                edit(result);
                document.Profiles = WidgetLayoutPreset.Write(document.Profiles, profile, result);
            });
        });
        return result;
    }

    internal DesktopLayout SwitchPreset(string? uid, string name, WidgetLayoutPreset previous,
        Action<DesktopLayout, WidgetLayoutPreset?> apply)
    {
        var profile = PublicWidgetView.AccountProfileName(uid);
        var switchId = Guid.NewGuid().ToString("N");
        return ReadOrUpdate(layout => Presets(layout, document =>
        {
            RecoverSwitch(document, layout.PresetSwitchId);
            var selected = WidgetLayoutPreset.Read(document.Profiles, profile)
                .FirstOrDefault(item => WidgetLayoutPreset.Names.Equals(item.Name, name));
            apply(layout, selected);
            document.Pending = new(switchId, profile, previous);
            layout.PresetSwitchId = switchId;
            layout.SavedLayouts = null;
        }), afterWrite: layout =>
        {
            try { Presets(layout, document => RecoverSwitch(document, switchId)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                // The active file and its switch receipt committed. A later read can still recover the pending entry.
                System.Diagnostics.Trace.TraceWarning("Could not finish saving the previous widget layout: {0}", error.Message);
            }
        });
    }
}
