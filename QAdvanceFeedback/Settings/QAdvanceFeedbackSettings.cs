namespace QAdvanceFeedback.Settings
{
    /// <summary>
    /// Root user-configuration object, persisted through <c>ConfigStore</c> to
    /// <c>plugin.QAdvanceFeedback.config.json</c> (under SimHub's <c>PluginsData\Common</c> folder -
    /// see <c>ConfigStore</c>'s own remarks). Public settable properties with a parameterless
    /// constructor so Newtonsoft round-trips it without attributes, matching every other settings
    /// POCO in this plugin family.
    /// <para/>
    /// Holds every top-level settings group the plugin wiring needs: the Wheel Lock/Wheel Slip
    /// channels (<see cref="WheelChannelSettings"/>), the G-force channels (<see cref="GForceSettings"/>
    /// - added here by the wiring task, which owns composing the previously-independent settings
    /// groups into one root object), and the two General-tab toggles (<see cref="GeneralSettings"/>).
    /// </summary>
    public sealed class QAdvanceFeedbackSettings
    {
        public int Version { get; set; } = CurrentVersion;

        /// <summary>
        /// The config's schema version. 2 (1.3.1, owner, 2026-11-28): "Plugin Internal" became two types - see
        /// <see cref="MigrateToCurrent"/>. A config without it (or 1) is migrated once at plugin start.
        /// </summary>
        public const int CurrentVersion = 2;

        /// <summary>
        /// ONE-TIME MIGRATION of a config written before 1.3.1 (owner, 2026-11-28):
        /// <list type="bullet">
        /// <item>a channel on "Plugin Internal" with its shipped Raw rows moves to the new default
        /// "Internal (Raw Telemetry)" (its learning starts again under the new key - accepted by the owner); a channel
        /// whose rows were edited, or on ShakeIt / Viper / Custom, stays as it is;</item>
        /// <item>a Lock / Slip curve still on the shipped Curve preset gets its Max point at 95 / 100 (was 100 / 100), so
        /// the output is full a little earlier past the learned SMax.</item>
        /// </list>
        /// True when anything changed (the caller saves). Idempotent: stamps <see cref="CurrentVersion"/>.
        /// </summary>
        public bool MigrateToCurrent()
        {
            if (Version >= CurrentVersion) return false;
            MigrateChannel(Lock, isLock: true);
            MigrateChannel(Slip, isLock: false);
            Version = CurrentVersion;
            return true;
        }

        private static void MigrateChannel(WheelChannelSettings channel, bool isLock)
        {
            if (channel == null) return;
            if (channel.SourceMode == SourceMode.Manual && RawSourceFallback.MatchesRaw(channel, isLock))
                channel.SwitchSourceMode(SourceMode.InternalRawTelemetry, isLock);
            if (channel.Projector != null && channel.Projector.Preset == Core.Projection.ProjectorPreset.Curve)
            {
                var oldShipped = new Core.Projection.ProjectorSettings();
                oldShipped.ApplyPreset(Core.Projection.ProjectorPreset.Curve, isLock ? Core.Projection.ProjectionChannel.Lock : Core.Projection.ProjectionChannel.Slip);
                oldShipped.EndInput = 100.0;   // the pre-1.3.1 shipped Max point
                if (Newtonsoft.Json.JsonConvert.SerializeObject(channel.Projector) == Newtonsoft.Json.JsonConvert.SerializeObject(oldShipped))
                    channel.Projector.EndInput = Core.Projection.ProjectorSettings.CurveEndInput;
            }
        }

        /// <summary>
        /// The shipped starting points per source type - see <see cref="Settings.KeyDataPointDefaults"/>.
        /// <para/>
        /// Declared HERE, second only to <see cref="Version"/>, because Newtonsoft writes properties in
        /// declaration order: this is the block a driver is most likely to want to find and retune, so it
        /// belongs at the top of the file rather than buried under two channels' worth of settings.
        /// </summary>
        public KeyDataPointDefaults KeyDataPointDefaults { get; set; } = Settings.KeyDataPointDefaults.CreateShipped();

        public WheelChannelSettings Lock { get; set; } = WheelChannelSettings.CreateLockDefaults();

        public WheelChannelSettings Slip { get; set; } = WheelChannelSettings.CreateSlipDefaults();

        /// <summary>Slip Angle channel (docs\slip-angle-design.md section 9). Never null after load.</summary>
        public SlipAngleChannelSettings SlipAngle { get; set; } = new SlipAngleChannelSettings();

        public GForceSettings GForce { get; set; } = new GForceSettings();

        /// <summary>Clutch Bite (docs\clutch-bite-design.md).</summary>
        public ClutchBiteSettings Clutch { get; set; } = new ClutchBiteSettings();

        public GeneralSettings General { get; set; } = new GeneralSettings();

        /// <summary>Repairs a freshly deserialised object: a null SlipAngle (older config) becomes defaults
        /// and its sub-objects are normalised; a null Lock/Slip ShakeIt algorithm block becomes defaults
        /// (its values are clamped by their own setters as they load).</summary>
        public void Normalise()
        {
            if (SlipAngle == null) SlipAngle = new SlipAngleChannelSettings();
            SlipAngle.Normalise();
            if (Lock != null && Lock.ShakeItAlgorithm == null) Lock.ShakeItAlgorithm = new ShakeItAlgorithmSettings();
            if (Slip != null && Slip.ShakeItAlgorithm == null) Slip.ShakeItAlgorithm = new ShakeItAlgorithmSettings();
        }

        /// <summary>
        /// The single internally-defined default settings object every "restore defaults" path derives
        /// from, so the shipped defaults (this class's own field initialisers above, which already
        /// call <see cref="WheelChannelSettings.CreateLockDefaults"/>/<c>CreateSlipDefaults</c> and
        /// construct fresh <see cref="GForceSettings"/>/<see cref="GeneralSettings"/>) and the settings
        /// UI's "Restore all default settings" button can never drift apart - both ultimately just
        /// call <c>new QAdvanceFeedbackSettings()</c>, either directly (a fresh plugin install) or
        /// through <see cref="RestoreDefaults"/> (an existing settings object, reset in place).
        /// </summary>
        public static QAdvanceFeedbackSettings CreateDefault() => new QAdvanceFeedbackSettings();

        /// <summary>
        /// Resets EVERY setting on THIS instance - Wheel Lock, Wheel Slip, G-Force, General - back to
        /// <see cref="CreateDefault"/>'s values, in place. Deliberately mutates the existing object
        /// (rather than requiring the caller to swap in a whole new one) because the live plugin and
        /// the settings UI both hold a reference to one specific <see cref="QAdvanceFeedbackSettings"/>
        /// instance (see <c>QAdvanceFeedback.Settings</c>'s own remarks) - replacing the four
        /// sub-objects in place keeps that single shared reference valid and is exactly what the
        /// settings UI's "Restore all default settings" button calls, from any tab, before its own
        /// call to Apply persists the result.
        /// </summary>
        public void RestoreDefaults()
        {
            // KEY DATA POINTS SURVIVE A RESTORE (v1.0.7.2, owner's explicit instruction: "reset to
            // default should NOT clean the saved SMax/S90/S75 for Global, and SMax/S90/S75 for
            // per-game"). They are not a tuning preference that a fresh start should discard - they are
            // an accumulated record of what each source and each game actually read, some of it earned
            // over many sessions and some of it typed by hand. Wiping the per-game table in particular
            // would silently throw away work the driver cannot easily reconstruct.
            //
            // The AutoGenerate/PerGame switches are carried over too: resetting those would flip a
            // driver who deliberately chose manual back to Auto, which is a behaviour change disguised
            // as a preferences reset.
            KeyDataPointSettings lockKeyData = Lock != null ? Lock.KeyDataPoints : null;
            KeyDataPointSettings slipKeyData = Slip != null ? Slip.KeyDataPoints : null;
            // Retuned defaults are the driver's own work too - a preferences reset must not silently
            // revert numbers they measured and typed in themselves.
            KeyDataPointDefaults defaults = KeyDataPointDefaults;

            // THE CUSTOM SOURCE IS NOT OURS TO RESET (owner, 2026-09-28: "Restore to Default will ONLY
            // override the settings for the known sources ... the Custom source settings will NOT be
            // overriden"). Raw, ShakeIt and Viper are this plugin's own presets and restoring them to
            // shipped values is exactly what the button promises; a hand-written source configuration
            // is the driver's work, and this plugin has no default for it to restore TO.
            //
            // The archive is what carries it - Lock/Slip are replaced wholesale just below, so without
            // this the driver's own source text would be gone while its cold-start reference (held in
            // KeyDataPointDefaults, preserved above) survived: half a configuration, which is worse
            // than either outcome.
            WheelSourceSet lockCustom = Lock?.CustomSources;
            WheelSourceSet slipCustom = Slip?.CustomSources;

            SlipAngleKeyDataSettings slipAngleKeyData = SlipAngle?.KeyData;
            Core.SlipAngle.SlipAngleSourceUnits slipAngleUnits = SlipAngle?.SourceUnits;   // per-game units: learned, not a setting

            QAdvanceFeedbackSettings fresh = CreateDefault();
            Version = fresh.Version;
            SlipAngle = fresh.SlipAngle;
            Lock = fresh.Lock;
            Slip = fresh.Slip;
            GForce = fresh.GForce;
            General = fresh.General;
            Clutch = fresh.Clutch;      // owner: "Restore all defaults" restores the Clutch settings too

            if (slipAngleKeyData != null) SlipAngle.KeyData = slipAngleKeyData;
            if (slipAngleUnits != null) SlipAngle.SourceUnits = slipAngleUnits;
            if (lockKeyData != null) Lock.KeyDataPoints = lockKeyData;
            if (slipKeyData != null) Slip.KeyDataPoints = slipKeyData;
            if (defaults != null) KeyDataPointDefaults = defaults;
            if (lockCustom != null) Lock.CustomSources = lockCustom;
            if (slipCustom != null) Slip.CustomSources = slipCustom;
        }
    }
}
