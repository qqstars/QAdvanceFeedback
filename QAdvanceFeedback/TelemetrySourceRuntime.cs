using System;
using System.Globalization;
using System.Linq;
using QAdvanceFeedback.Core;
using QAdvanceFeedback.Core.KeyRules;
using QAdvanceFeedback.Core.Telemetry;
using QAdvanceFeedback.Settings;

namespace QAdvanceFeedback
{
    /// <summary>What one channel's telemetry source is for the current game. Immutable (read on the UI thread too).</summary>
    public sealed class TelemetryChannelState
    {
        internal TelemetryChannelState(TelemetrySourceDefinition definition, TelemetryRange range)
        {
            Definition = definition;
            Range = range;
            string text = definition.Text + "|" + range.Min.ToString("R", CultureInfo.InvariantCulture) + "|" + range.Max.ToString("R", CultureInfo.InvariantCulture);
            Marker = StableHash.Decimal(text);
        }

        public TelemetrySourceDefinition Definition { get; }
        /// <summary>The range in use: the definition's, or the detected one.</summary>
        public TelemetryRange Range { get; }
        /// <summary>Stands for the source and its range in a learning key.</summary>
        public string Marker { get; }

        /// <summary>What a saved source will be once driving starts; null without one. (A driver's expression without a range
        /// is only known while driving: 0-1 until then.)</summary>
        internal static TelemetryChannelState FromFile(TelemetrySourceDefinition saved) => saved == null ? null
            : new TelemetryChannelState(saved, saved.Min.HasValue && saved.Max.HasValue
                ? new TelemetryRange(saved.Min.Value, saved.Max.Value)
                : new TelemetryRange(0.0, saved.Wheels?[0].Scale100 == true ? 100.0 : 1.0));
    }

    /// <summary>
    /// Reads a game's own Lock / Slip values (<c>DataCorePlugin.GameRawData</c>) each frame, as 0-100 per wheel
    /// (docs\telemetry-fallback-design.md sections 3-5): the driver's source from the file as it is, or the plugin's own,
    /// whose scale and sign it keeps detecting. Everything learned about one game is dropped when the game changes.
    /// Data thread only, except <see cref="State"/>.
    /// </summary>
    public sealed class TelemetrySourceRuntime
    {
        /// <summary>How long a channel keeps its last values when a read fails, and how long WheelLock must be missing before
        /// Lock borrows Slip.</summary>
        public const double HoldSeconds = 0.5;

        private static readonly string[] LockPaths = TelemetrySourceDefinition.LockPaths;
        private static readonly string[] SlipPaths = TelemetrySourceDefinition.SlipPaths;

        private readonly Func<string, object> _read;
        private readonly Func<string, ScriptType, double?> _evaluate;
        private readonly TelemetrySignalDetector _lockSignal = new TelemetrySignalDetector(isLockSignal: true);
        private readonly TelemetrySignalDetector _slipSignal = new TelemetrySignalDetector(isLockSignal: false);
        private readonly Channel _lock = new Channel(true), _slip = new Channel(false);
        private readonly TelemetryChannelInput _input = new TelemetryChannelInput();
        private string _game;
        private double _lockMissing;

        private sealed class Channel
        {
            public Channel(bool isLock) { IsLock = isLock; }
            public readonly bool IsLock;
            public volatile TelemetryChannelState State;
            public Corners Last;
            public double SinceGood = double.PositiveInfinity;
            public TelemetrySourceDefinition Turned;          // Saved with the other sign, once the pedals showed it
            public TelemetrySourceDefinition Saved, Own;      // the file's; the plugin's current one
            public TelemetrySignalDetector OwnDetector;
            public TelemetrySourceDefinition UserDefinition;  // the driver's source the detector below belongs to
            public TelemetrySignalDetector UserDetector;
            public string Offered;

            public void Reset()
            {
                State = null;
                SinceGood = double.PositiveInfinity;
                Saved = Own = Turned = UserDefinition = null;
                OwnDetector = UserDetector = null;
                Offered = null;
            }
        }

        /// <param name="read">A SimHub property by name.</param>
        /// <param name="evaluate">A JavaScript / NCalc expression; null when it fails.</param>
        public TelemetrySourceRuntime(Func<string, object> read, Func<string, ScriptType, double?> evaluate)
        {
            _read = read;
            _evaluate = evaluate;
        }

        /// <summary>The channel's source for the current game; null when it has none.</summary>
        public TelemetryChannelState State(bool isLock) => (isLock ? _lock : _slip).State;

        /// <summary>This frame's values. The object is reused.</summary>
        public TelemetryChannelInput Update(string gameId, SlipAngleSourceCatalog catalog, ITelemetryFrame now, ITelemetryFrame before, double dt)
        {
            if (!string.Equals(gameId, _game, StringComparison.Ordinal))
            {
                _game = gameId;
                _lockMissing = 0.0;
                _lockSignal.Reset();
                _slipSignal.Reset();
                _lock.Reset();
                _slip.Reset();
            }
            UseSaved(_lock, catalog?.Telemetry(gameId, true));
            UseSaved(_slip, catalog?.Telemetry(gameId, false));
            double seconds = dt > 0.0 && ClampMath.IsFinite(dt) ? dt : 0.0;

            bool lockPresent = ReadRaw(LockPaths, out Corners? rawLock);
            ReadRaw(SlipPaths, out Corners? rawSlip);
            Observe(_lockSignal, rawLock, now, before, seconds);
            Observe(_slipSignal, rawSlip, now, before, seconds);
            _lockMissing = lockPresent ? 0.0 : _lockMissing + seconds;

            if (IsUsers(_lock.Saved)) _input.Lock = UserValues(_lock, now, before, seconds);
            else
            {
                // A saved borrowed source borrows at once; otherwise WheelLock must really be missing, not just late.
                bool borrow = !lockPresent && (_lock.Saved?.BorrowsSlip == true || _lockMissing >= HoldSeconds);
                _input.Lock = borrow
                    ? OwnValues(_lock, SlipPaths, rawSlip, _slipSignal, seconds)
                    : OwnValues(_lock, LockPaths, rawLock, _lockSignal, seconds);
            }
            _input.Slip = IsUsers(_slip.Saved) ? UserValues(_slip, now, before, seconds) : OwnValues(_slip, SlipPaths, rawSlip, _slipSignal, seconds);

            TelemetrySourceDefinition l = _lock.State?.Definition, s = _slip.State?.Definition;
            _input.BrakeMutesSlip = l != null && s != null && l.BorrowsSlip && l.IsPluginWritten && s.IsPluginWritten
                && l.Wheels[0].Negative == s.Wheels[0].Negative;
            return _input;
        }

        private void UseSaved(Channel c, TelemetrySourceDefinition saved)
        {
            if (c.Saved?.RowText != saved?.RowText) { c.Offered = null; c.Turned = null; }
            if (c.Saved != null && saved == null)
            {
                // Taken out of the file (the driver emptied the range): detect it again from the start.
                (c.OwnDetector ?? (c.IsLock ? _lockSignal : _slipSignal)).Reset();
                c.Own = null;
            }
            c.Saved = saved;
        }

        /// <summary>A detected source the file does not have yet (or has differently), once per result and game. Only for a
        /// channel that reads its telemetry (<paramref name="lockActive"/> / <paramref name="slipActive"/>).</summary>
        public bool TryTakeSave(bool lockActive, bool slipActive, out TelemetrySourceDefinition lockSource, out TelemetrySourceDefinition slipSource)
        {
            lockSource = lockActive ? TakeSave(_lock) : null;
            slipSource = slipActive ? TakeSave(_slip) : null;
            return lockSource != null || slipSource != null;
        }

        private static TelemetrySourceDefinition TakeSave(Channel c)
        {
            TelemetrySourceDefinition own = c.State?.Definition;
            if (own == null || c.OwnDetector?.Concluded != true) return null;
            if (!ReferenceEquals(own, c.Turned) && (!ReferenceEquals(own, c.Own) || IsUsers(c.Saved))) return null;
            if (own.RowText == c.Saved?.RowText || own.RowText == c.Offered) return null;
            c.Offered = own.RowText;
            return own;
        }

        /// <summary>The last save failed: offer the same result again.</summary>
        public void OfferAgain() => _lock.Offered = _slip.Offered = null;

        private static bool IsUsers(TelemetrySourceDefinition saved) => saved != null && !saved.IsAuto;

        // ---------------------------------------------------------------- the plugin's own source

        private Corners? OwnValues(Channel c, string[] paths, Corners? raw, TelemetrySignalDetector d, double seconds)
        {
            c.OwnDetector = d;
            // What an earlier session found, while it is about this same signal.
            TelemetrySourceDefinition saved = c.Saved != null && c.Saved.Wheels.Select(w => w.Property).SequenceEqual(paths) ? c.Saved : null;
            if (saved == null && !d.HasSignal) return Drop(c);

            bool negative = Negative(c.IsLock, saved, d);
            bool scale100 = d.Scale100 || saved?.Wheels[0].Scale100 == true;   // one gentle session never lowers it
            if (c.Own == null || c.Own.Wheels[0].Property != paths[0] || c.Own.Wheels[0].Negative != negative || c.Own.Wheels[0].Scale100 != scale100)
            {
                c.Own = TelemetrySourceDefinition.Detected(paths, negative, scale100);
                c.SinceGood = double.PositiveInfinity;   // held values were read another way
            }
            Use(c, c.Own, new TelemetryRange(c.Own.Min.Value, c.Own.Max.Value));

            Corners? values = null;
            if (raw.HasValue)
                values = Map(raw.Value, v => TelemetryExpression.Evaluate(v, negative, scale100));
            return Finish(c, values, seconds);
        }

        private static bool Negative(bool isLock, TelemetrySourceDefinition saved, TelemetrySignalDetector d)
        {
            bool detected = isLock ? d.LockIsNegative : d.SlipIsNegative;
            if (saved == null || (d.HasNegative && d.SignDecided)) return detected;
            // No negative value in a whole session, and the pedal shows this channel's side is positive.
            if (d.Concluded && !d.HasNegative && (isLock ? d.BrakingIsNegative : d.ThrottleIsNegative) == false) return false;
            return saved.Wheels[0].Negative;
        }

        /// <summary>The channel has no source at all this frame.</summary>
        private static Corners? Drop(Channel c)
        {
            c.State = null;
            c.SinceGood = double.PositiveInfinity;
            return null;
        }

        // ---------------------------------------------------------------- the driver's source

        private Corners? UserValues(Channel c, ITelemetryFrame now, ITelemetryFrame before, double seconds)
        {
            TelemetrySourceDefinition def = c.Saved;
            if (def.SignAuto)
            {
                TelemetrySignalDetector signal = c.OwnDetector = def.BorrowsSlip ? _slipSignal : _lockSignal;
                bool negative = Negative(c.IsLock, def, signal);
                if (negative == def.Wheels[0].Negative) c.Turned = null;
                else def = c.Turned ?? (c.Turned = def.WithSign(negative));
            }
            if (c.UserDefinition?.RowText != def.RowText)
            {
                c.UserDefinition = def;
                c.UserDetector = new TelemetrySignalDetector(isLockSignal: c.IsLock && !def.BorrowsSlip);
                c.SinceGood = double.PositiveInfinity;
            }

            Corners? values = null;
            double?[] v = new double?[4];
            for (int i = 0; i < 4; i++) v[i] = ReadUser(def, i);
            if (v.All(x => x.HasValue)) values = new Corners(v[0].Value, v[1].Value, v[2].Value, v[3].Value);
            Observe(c.UserDetector, values, now, before, seconds);
            Use(c, ReferenceEquals(def, c.Turned) ? def : c.UserDefinition, UserRange(def, c));
            return Finish(c, values, seconds);
        }

        private double? ReadUser(TelemetrySourceDefinition def, int wheel)
        {
            if (def.IsPluginWritten)
            {
                WheelExpression w = def.Wheels[wheel];
                double? raw = Number(Read(w.Property));
                return raw.HasValue ? TelemetryExpression.Evaluate(raw.Value, w.Negative, w.Scale100) : (double?)null;
            }
            if (def.Script == ScriptType.Plain) return Number(Read(def.Sources[wheel]));
            try
            {
                double? result = _evaluate?.Invoke(def.Sources[wheel], def.Script);
                return result.HasValue && ClampMath.IsFinite(result.Value) ? result : null;
            }
            catch (Exception) { return null; }
        }

        private static TelemetryRange UserRange(TelemetrySourceDefinition def, Channel c)
        {
            if (def.Min.HasValue && def.Max.HasValue) return new TelemetryRange(def.Min.Value, def.Max.Value);
            if (def.IsPluginWritten) return new TelemetryRange(0.0, def.Wheels[0].Scale100 ? 100.0 : 1.0);
            TelemetrySignalDetector d = c.UserDetector;
            double scale = d.Scale100 ? 100.0 : 1.0;
            return (c.IsLock ? d.LockIsNegative : d.SlipIsNegative) ? new TelemetryRange(-scale, 0.0) : new TelemetryRange(0.0, scale);
        }

        // ---------------------------------------------------------------- shared

        private static void Use(Channel c, TelemetrySourceDefinition def, TelemetryRange range)
        {
            TelemetryChannelState state = c.State;
            if (state == null || !ReferenceEquals(state.Definition, def) || !state.Range.Equals(range)) c.State = new TelemetryChannelState(def, range);
        }

        /// <summary>The source's results as 0-100; the last ones for a short gap; then nothing, for the whole channel.</summary>
        private static Corners? Finish(Channel c, Corners? values, double seconds)
        {
            if (values.HasValue)
            {
                TelemetryRange range = c.State.Range;
                c.Last = Map(values.Value, range.ToPercent);
                c.SinceGood = 0.0;
                return c.Last;
            }
            c.SinceGood += seconds;
            return c.SinceGood <= HoldSeconds ? c.Last : (Corners?)null;
        }

        private static void Observe(TelemetrySignalDetector d, Corners? values, ITelemetryFrame now, ITelemetryFrame before, double seconds)
        {
            if (!values.HasValue || now?.SpeedKmh == null) return;
            d.Observe(values.Value, now.BrakePercent, now.ThrottlePercent, Math.Abs(now.SpeedKmh.Value),
                before?.SpeedKmh == null ? (double?)null : Math.Abs(before.SpeedKmh.Value), seconds);
        }

        /// <summary>True when the game has any of the four; the values only when all four are finite numbers.</summary>
        private bool ReadRaw(string[] paths, out Corners? values)
        {
            object fl = Read(paths[0]), fr = Read(paths[1]), rl = Read(paths[2]), rr = Read(paths[3]);
            double? a = Number(fl), b = Number(fr), c = Number(rl), d = Number(rr);
            values = a.HasValue && b.HasValue && c.HasValue && d.HasValue ? new Corners(a.Value, b.Value, c.Value, d.Value) : (Corners?)null;
            return fl != null || fr != null || rl != null || rr != null;
        }

        private object Read(string property)
        {
            try { return _read?.Invoke(property); }
            catch (Exception) { return null; }
        }

        /// <summary>A finite number; text, a flag or anything else is not telemetry.</summary>
        private static double? Number(object raw)
        {
            if (raw == null || raw is string || raw is bool || raw is DateTime || raw is char) return null;
            double v = ClampMath.CoerceOrFallback(raw, double.NaN);
            return ClampMath.IsFinite(v) ? v : (double?)null;
        }

        private static Corners Map(Corners v, Func<double, double> f) => new Corners(f(v[0]), f(v[1]), f(v[2]), f(v[3]));
    }
}
