using System.IO;
using OpenTabletDriver.Desktop;
using OtdInterop;

namespace OpenTabletArtist.Services;

/// <summary>Manual preset loading and reverting. Both replace the normal editable workspace.</summary>
public sealed class ProfileSwitchService
{
    private readonly ISettingsCoordinator _settings;
    private readonly IPresetStore _store;
    private readonly Func<string?> _presetDirectory;
    private SettingsStamp? _cleanStamp;
    private bool _replacing;

    /// <summary>Record the current live state as clean for automatic per-app switching (for example
    /// right after saving the current settings into a preset snapshot).</summary>
    public void MarkWorkspaceClean() => _cleanStamp = _settings.Stamp;

    public ProfileSwitchService(ISettingsCoordinator settings, IPresetStore store, Func<string?> presetDirectory)
    {
        _settings = settings;
        _store = store;
        _presetDirectory = presetDirectory;
    }

    /// <summary>The host resolves unsaved input before replacement; true means restoring the saved file.</summary>
    public Func<bool, Task<bool>>? BeforeReplaceAsync { get; set; }

    /// <summary>Whether the host holds input typed and not yet submitted, which a load would throw away.
    /// Unset means none.</summary>
    public Func<bool>? HasPendingInput { get; set; }
    public event Action<string?>? Switched;

    /// <summary>Makes the built-in default settings; null when they can't be made. Wired by the shell.</summary>
    public Func<Task<Settings?>>? DefaultSettings { get; set; }

    /// <summary>The default settings were loaded. Not <see cref="Switched"/> with a name: a preset of the artist's own
    /// may have any name.</summary>
    public event Action? SwitchedToDefaults;
    public event Action<string>? SwitchFailed;

    /// <summary>An automatic load was not made because it would have discarded something of the artist's
    /// (unsaved changes, or input not yet submitted). Carries the preset that was not loaded.</summary>
    public event Action<string>? AutoSwitchSkipped;

    /// <summary>Whether the load <see cref="Switched"/> is being raised for was automatic (the focused
    /// application changed) and not asked for by name. Read it from a <see cref="Switched"/> handler.</summary>
    public bool LastSwitchWasAutomatic { get; private set; }
    public event Action<SettingsRestoreStatus>? RestoreFailed;

    /// <param name="automatic">The load was not asked for by name (per-app switching). An automatic load
    /// never puts a question to the artist: where a manual one would ask about unsaved changes, this one
    /// is skipped, raising <see cref="AutoSwitchSkipped"/>.</param>
    public Task<bool> SwitchToAsync(string snapshotName, bool automatic = false) => LoadAsync(snapshotName, () =>
    {
        var directory = _presetDirectory();
        return Task.FromResult(!string.IsNullOrEmpty(directory)
            && _store.TryLoad(Path.Combine(directory, snapshotName + ".json"), out var settings) ? settings : null);
    }, () => Switched?.Invoke(snapshotName), automatic);

    /// <summary>Loads the built-in default settings, as a preset is loaded: the same question first, and nothing saved.</summary>
    public Task<bool> SwitchToDefaultsAsync() => LoadAsync("Default settings",
        () => DefaultSettings?.Invoke() ?? Task.FromResult<Settings?>(null), () => SwitchedToDefaults?.Invoke(), automatic: false);

    private async Task<bool> LoadAsync(string snapshotName, Func<Task<Settings?>> read, Action announce, bool automatic)
    {
        if (_replacing) return false;
        _replacing = true;
        try
        {
            if (await read() is not { } settings)
            {
                SwitchFailed?.Invoke(snapshotName);
                return false;
            }
            // The preset as saved stays as it is; today's profiles fill its gaps, afresh each time they are needed.
            // Loading what the workspace already holds replaces nothing of the artist's, so the question about
            // unsaved changes (which are the preset itself) is skipped, unless input is waiting to be submitted.
            // Only the question: the apply still happens, because it reads the daemon first and reports a
            // pause, a pending apply or an outside change, none of which the local document can know.
            // The stamp is taken before the comparison and checked in the same step as the decision, with no wait
            // between that check and the apply: an edit submitted while the comparison waited for the daemon
            // makes its answer about a document that is gone, however the workspace itself reports it (#1060).
            var completed = PresetCompletion.Complete(settings, _settings.CurrentSettings);
            var stamp = _settings.Stamp;
            // Automatic switches happen when the artist focuses another application. They must switch freely
            // between saved presets as long as the artist hasn't left unsubmitted input or manual unsaved
            // edits since the last load/save — checking WouldChangeLoadedAsync would block every switch to
            // a preset that differs from the currently active one.
            bool hasPendingInput = HasPendingInput?.Invoke() == true;
            bool nothingToLose;
            if (automatic && (!_settings.HasUnsavedChanges || _cleanStamp == stamp) && !hasPendingInput)
            {
                nothingToLose = _settings.Stamp == stamp;
            }
            else
            {
                nothingToLose = !await _settings.WouldChangeLoadedAsync(completed)
                    && _settings.Stamp == stamp
                    && !hasPendingInput;
            }
            if (!nothingToLose && automatic)
            {
                AutoSwitchSkipped?.Invoke(snapshotName);
                return false;
            }
            if (!nothingToLose && BeforeReplaceAsync is { } confirm && !await confirm(false)) return false;
            var outcome = await _settings.ApplyLoadedSettingsAsync(
                PresetCompletion.Complete(settings, _settings.CurrentSettings));
            if (!outcome.IsLive)
            {
                AppLog.Warn($"Preset \"{snapshotName}\" did not reach the daemon ({outcome.Status}).");
                SwitchFailed?.Invoke(snapshotName);
                return false;
            }
            _cleanStamp = _settings.Stamp;
            LastSwitchWasAutomatic = automatic;
            announce();
            return true;
        }
        finally { _replacing = false; }
    }

    public async Task<bool> RestoreDefaultAsync()
    {
        if (_replacing) return false;
        _replacing = true;
        try
        {
            if (BeforeReplaceAsync is { } confirm && !await confirm(true)) return false;
            var outcome = await _settings.RestoreDefaultAsync();
            if (!outcome.IsRestored)
            {
                RestoreFailed?.Invoke(outcome.Status);
                return false;
            }
            _cleanStamp = null;
            LastSwitchWasAutomatic = false;
            Switched?.Invoke(null);
            return true;
        }
        finally { _replacing = false; }
    }
}
