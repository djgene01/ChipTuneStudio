using static ChipTuneStudio.Core.SynthFeatures;

namespace ChipTuneStudio.Core;

// Extended render path: studio-console channels with synth features (stereo voices, filter / pitch automation)
// and the extended mix (automation, EQ, sidechain ducking, send effects, compressor, look-ahead limiter).
// Render() only comes here when a song actually uses one of these features; otherwise the classic path runs.
public static partial class Renderer
{
    /// <summary>Raw numbers collected during a render for Analyze().</summary>
    sealed class RenderStats
    {
        public double[] ChannelPeak = Array.Empty<double>(), ChannelSumSq = Array.Empty<double>();
        public int Frames;
        public bool ExtendedMix, LookaheadLimiter;
        public double CompressorGainReductionDb, LimiterGainReductionDb;
    }

    /// <summary>Decides which parts of a render need the extended path.</summary>
    sealed class MixPlan
    {
        public bool[] SynthChannel = Array.Empty<bool>();
        public bool Advanced;

        public static MixPlan Create(Song song, ConsoleTemplate con, int count)
        {
            var p = new MixPlan { SynthChannel = new bool[count] };
            var fx = song.Fx;
            bool adv = fx != null && (fx.Reverb is { Enabled: true } || fx.Delay is { Enabled: true } || fx.Chorus is { Enabled: true }
                                      || fx.Compressor is { Enabled: true } || fx.Limiter is { Enabled: true });
            adv |= HasLane(song.Automation);
            for (int c = 0; c < count; c++)
            {
                var ch = song.Channels[c];
                if (ch.ReverbSend != 0 || ch.DelaySend != 0 || ch.ChorusSend != 0 || ch.Duck != null || ch.Eq != null || HasLane(ch.Automation)) adv = true;
                if (!con.SupportsSynthFeatures || ch.Muted) continue;
                bool synth = HasLane(ch.Automation, "cutoff") || HasLane(ch.Automation, "resonance") || HasLane(ch.Automation, "pitchBend");
                if (!synth && song.FindInstrument(ch.Instrument) is { } def && SynthVoice.UsesSynthFeatures(def) && ch.Notes.Any(n => n.Instrument == null)) synth = true;
                if (!synth)
                    foreach (var n in ch.Notes)
                    {
                        if (n.Velocity != null || n.Pan != null) { synth = true; break; }
                        if (n.Instrument is int id && song.FindInstrument(id) is { } ins && SynthVoice.UsesSynthFeatures(ins)) { synth = true; break; }
                    }
                p.SynthChannel[c] = synth;
                adv |= synth;
            }
            p.Advanced = adv;
            return p;
        }
    }

    static bool HasLane(List<AutomationLane>? lanes, string? param = null)
    {
        if (lanes == null) return false;
        foreach (var l in lanes)
            if (l is { Points.Count: > 0 } && (param == null || string.Equals(l.Param, param, StringComparison.OrdinalIgnoreCase))) return true;
        return false;
    }

    /// <summary>Per-control-frame values of an automation lane (null if the lane does not exist). The last matching lane wins.</summary>
    static double[]? LaneValues(List<AutomationLane>? lanes, string param, int frames, int fromStep, double stepsPerFrame, double lo, double hi)
    {
        if (lanes == null) return null;
        AutomationLane? lane = null;
        foreach (var l in lanes)
            if (l is { Points.Count: > 0 } && string.Equals(l.Param, param, StringComparison.OrdinalIgnoreCase)) lane = l;
        if (lane == null) return null;
        var v = new double[frames];
        for (int f = 0; f < frames; f++) v[f] = C(lane.ValueAt(fromStep + f * stepsPerFrame) ?? lo, lo, hi, lo);
        return v;
    }

    static double[] Constant(int frames, double value)
    {
        var v = new double[frames];
        Array.Fill(v, value);
        return v;
    }

    /// <summary>Repeat the points of each lane for every loop of RenderLoops.</summary>
    static void RepeatLanes(List<AutomationLane>? lanes, int len, int loops)
    {
        if (lanes == null) return;
        foreach (var lane in lanes)
        {
            if (lane?.Points == null) continue;
            var src = lane.Points.Where(p => p != null && p.Step >= 0 && p.Step < len).OrderBy(p => p.Step).ToList();
            var dst = new List<AutomationPoint>(src.Count * loops);
            for (int l = 0; l < loops; l++)
                foreach (var p in src) dst.Add(new AutomationPoint { Step = p.Step + (double)l * len, Value = p.Value });
            lane.Points = dst;
        }
    }

    // ------------------------------------------------------------------ studio channel with synth features

    static float[] RenderChannelSynth(Song song, ConsoleTemplate con, int c, int fromStep, int toStep, double stepSec, int total, int polyphony, out float[]? right)
    {
        const int sr = SampleRate, spf = sr / FrameRate;
        var ch = song.Channels[c];
        var bufL = new float[total];
        right = null;
        if (ch.Muted) return bufL;

        var notes = ch.Notes.Where(n => n.Step >= fromStep && n.Step < toStep && n.Length > 0).OrderBy(n => n.Step).ThenBy(n => n.Pitch).ToList();
        var slots = new PolySlot[polyphony];
        for (int i = 0; i < polyphony; i++)
        {
            if (con.CreateVoice(c, sr) is not SynthVoice v) // not the studio voice: classic path
                return polyphony <= 1 ? RenderChannel(song, con, c, fromStep, toStep, stepSec, total)
                                      : RenderChannelPoly(song, con, c, fromStep, toStep, stepSec, total, polyphony);
            slots[i] = new PolySlot(v);
        }

        // stereo only when something on the track can actually be stereo
        bool stereo = false;
        foreach (var n in notes)
        {
            var ins = song.FindInstrument(n.Instrument ?? ch.Instrument);
            if ((n.Pan ?? 0) != 0 || (ins != null && (ins.Unison is { Voices: > 1, Spread: > 0 } ||
                (ins.Unison == null && string.Equals(ins.Wave, "supersaw", StringComparison.OrdinalIgnoreCase))))) { stereo = true; break; }
        }
        var bufR = stereo ? new float[total] : null;
        right = bufR;

        int frames = total / spf + 2;
        double stepsPerFrame = spf / (stepSec * sr);
        var aBend = LaneValues(ch.Automation, "pitchBend", frames, fromStep, stepsPerFrame, -48, 48);
        var aCut = LaneValues(ch.Automation, "cutoff", frames, fromStep, stepsPerFrame, -96, 96);
        var aRes = LaneValues(ch.Automation, "resonance", frames, fromStep, stepsPerFrame, 0, 1);
        bool smooth = aBend != null;

        int ni = 0, live = 0;
        double resid = 0, bend = 0, cut = 0, res = 0;
        double? lastPitch = null;

        for (int n = 0; n < total; n++)
        {
            if (ni < notes.Count && (int)Math.Round((notes[ni].Step - fromStep) * stepSec * sr) <= n)
            {
                double? glideFrom = lastPitch; // every note of this onset glides from the last note of the previous onset
                while (ni < notes.Count && (int)Math.Round((notes[ni].Step - fromStep) * stepSec * sr) <= n)
                {
                    var note = notes[ni++];
                    var inst = song.FindInstrument(note.Instrument ?? ch.Instrument) ?? Fallback;
                    var slot = Allocate(slots, note, inst, n);
                    if (slot == null) continue;
                    if (slot.Active) resid += slot.Last;
                    slot.StartX(note, inst, n, (int)Math.Round((note.End - fromStep) * stepSec * sr), smooth, glideFrom);
                    if (slot.ChokeGroup is > 0 and var grp)
                        foreach (var o in slots)
                            if (!ReferenceEquals(o, slot) && o.StartSample < n && o.ChokeGroup == grp) o.Choke();
                    lastPitch = note.Pitch;
                    live = polyphony;
                }
            }
            if (live == 0 && resid == 0) continue;

            if (smooth || aCut != null || aRes != null)
            {
                int f = n / spf;
                if (aBend != null) bend = aBend[f];
                if (aCut != null) cut = aCut[f];
                if (aRes != null) res = aRes[f];
            }

            double accL = 0, accR = 0;
            live = 0;
            foreach (var s in slots)
            {
                if (!s.Active) continue;
                s.TickX(n, bend, cut, res, aRes != null, out float l, out float r);
                accL += l; accR += r;
                if (s.Active) live++;
            }
            if (resid != 0)
            {
                accL += resid; accR += resid;
                resid *= 0.985;
                if (Math.Abs(resid) < 1e-6) resid = 0;
            }
            if (!double.IsFinite(accL) || !double.IsFinite(accR)) { accL = accR = 0; resid = 0; }
            if (bufR != null) { bufL[n] = (float)accL; bufR[n] = (float)accR; }
            else bufL[n] = (float)((accL + accR) * 0.5);
        }
        return bufL;
    }

    // ------------------------------------------------------------------ extended mix

    static float[] MixAdvanced(Song song, ConsoleTemplate con, float[][] bufL, float[]?[] bufR, int count, int total, int fromStep,
        double stepSec, RenderStats? stats, out double limiterDrive)
    {
        const int sr = SampleRate, fl = sr / FrameRate;
        int frames = total / fl + 2;
        double stepsPerFrame = fl / (stepSec * sr);
        var fx = song.Fx;
        var rev = fx?.Reverb is { Enabled: true } ? fx.Reverb : null;
        var del = fx?.Delay is { Enabled: true } ? fx.Delay : null;
        var cho = fx?.Chorus is { Enabled: true } ? fx.Chorus : null;
        float[]? revL = null, revR = null, delL = null, delR = null, choL = null, choR = null;

        var outp = new float[total * 2];
        for (int c = 0; c < count; c++)
        {
            var ch = song.Channels[c];
            if (ch.Muted) continue;
            var spec = con.SpecOf(song, c);
            float[] L = bufL[c], R = bufR[c] ?? L;
            bool canPan = spec.FixedPan == null && con.Stereo;
            double fixedPan = spec.FixedPan ?? 0;
            double vol = C(ch.Volume, -8, 8, 0), pan = canPan ? C(ch.Pan, -1, 1, 0) : fixedPan;
            var aVol = LaneValues(ch.Automation, "volume", frames, fromStep, stepsPerFrame, 0, 2);
            var aPan = canPan ? LaneValues(ch.Automation, "pan", frames, fromStep, stepsPerFrame, -1, 1) : null;
            var aRev = rev == null ? null : LaneValues(ch.Automation, "reverbSend", frames, fromStep, stepsPerFrame, 0, 1);
            var aDel = del == null ? null : LaneValues(ch.Automation, "delaySend", frames, fromStep, stepsPerFrame, 0, 1);
            var aCho = cho == null ? null : LaneValues(ch.Automation, "chorusSend", frames, fromStep, stepsPerFrame, 0, 1);
            double sRev = rev == null ? 0 : C(ch.ReverbSend, 0, 1, 0), sDel = del == null ? 0 : C(ch.DelaySend, 0, 1, 0), sCho = cho == null ? 0 : C(ch.ChorusSend, 0, 1, 0);
            bool useRev = aRev != null || sRev > 0, useDel = aDel != null || sDel > 0, useCho = aCho != null || sCho > 0;
            if (useRev && revL == null) { revL = new float[total]; revR = new float[total]; }
            if (useDel && delL == null) { delL = new float[total]; delR = new float[total]; }
            if (useCho && choL == null) { choL = new float[total]; choR = new float[total]; }

            // sidechain ducking
            float[]? dL = null, dR = null;
            double dPeak = 0, dDepth = 0, dAtk = 0, dRel = 0, dEnv = 0;
            if (ch.Duck is { } duck && duck.Source >= 0 && duck.Source < count && duck.Source != c && !song.Channels[duck.Source].Muted)
            {
                dL = bufL[duck.Source]; dR = bufR[duck.Source] ?? dL;
                for (int i = 0; i < total; i++) dPeak = Math.Max(dPeak, Math.Max(Math.Abs(dL[i]), Math.Abs(dR[i])));
                dDepth = C(duck.Depth, 0, 1, 0.6);
                dAtk = 1 - Math.Exp(-1.0 / (C(duck.AttackMs, 0.1, 500, 5) / 1000.0 * sr));
                dRel = 1 - Math.Exp(-1.0 / (C(duck.ReleaseMs, 1, 5000, 180) / 1000.0 * sr));
                if (!(dPeak > 1e-9) || dDepth <= 0) dL = null;
            }

            // equaliser
            var eq = ch.Eq;
            bool eqLc = eq is { LowCutHz: > 0 }, eqHc = eq is { HighCutHz: > 0 }, eqLs = eq != null && eq.LowShelfDb != 0 && double.IsFinite(eq.LowShelfDb),
                 eqHs = eq != null && eq.HighShelfDb != 0 && double.IsFinite(eq.HighShelfDb);
            Biquad lcL = default, lcR = default, hcL = default, hcR = default, lsL = default, lsR = default, hsL = default, hsR = default;
            if (eqLc) lcL = lcR = Biquad.HighPass(C(eq!.LowCutHz, 10, 18000, 10), 0.7071, sr);
            if (eqHc) hcL = hcR = Biquad.LowPass(C(eq!.HighCutHz, 40, 19800, 19800), 0.7071, sr);
            if (eqLs) lsL = lsR = Biquad.LowShelf(C(eq!.LowShelfHz, 20, 5000, 200), C(eq.LowShelfDb, -24, 24, 0), sr);
            if (eqHs) hsL = hsR = Biquad.HighShelf(C(eq!.HighShelfHz, 200, 18000, 4000), C(eq.HighShelfDb, -24, 24, 0), sr);
            bool anyEq = eqLc || eqHc || eqLs || eqHs;

            double peak = 0, sum = 0, mg = con.MasterGain;
            for (int f = 0, i0 = 0; i0 < total; f++, i0 += fl)
            {
                int i1 = Math.Min(total, i0 + fl);
                double v0 = aVol?[f] ?? vol, v1 = aVol?[f + 1] ?? vol, p0 = aPan?[f] ?? pan, p1 = aPan?[f + 1] ?? pan;
                double gl = v0 * mg * Math.Min(1, 1 - p0), gr = v0 * mg * Math.Min(1, 1 + p0);
                double glStep = (v1 * mg * Math.Min(1, 1 - p1) - gl) / fl, grStep = (v1 * mg * Math.Min(1, 1 + p1) - gr) / fl;
                double r0 = aRev?[f] ?? sRev, rStep = ((aRev?[f + 1] ?? sRev) - r0) / fl;
                double d0 = aDel?[f] ?? sDel, dStep = ((aDel?[f + 1] ?? sDel) - d0) / fl;
                double c0 = aCho?[f] ?? sCho, cStep = ((aCho?[f + 1] ?? sCho) - c0) / fl;
                for (int i = i0; i < i1; i++)
                {
                    double xl = L[i], xr = R[i];
                    if (!double.IsFinite(xl) || !double.IsFinite(xr)) xl = xr = 0;
                    if (anyEq)
                    {
                        if (eqLc) { xl = lcL.Process(xl); xr = lcR.Process(xr); }
                        if (eqHc) { xl = hcL.Process(xl); xr = hcR.Process(xr); }
                        if (eqLs) { xl = lsL.Process(xl); xr = lsR.Process(xr); }
                        if (eqHs) { xl = hsL.Process(xl); xr = hsR.Process(xr); }
                    }
                    double g = 1;
                    if (dL != null)
                    {
                        double a = Math.Max(Math.Abs(dL[i]), Math.Abs(dR![i])) / dPeak;
                        dEnv += (a > dEnv ? dAtk : dRel) * (a - dEnv);
                        g = 1 - dDepth * Math.Min(1, dEnv * 1.3);
                    }
                    double yl = xl * gl * g, yr = xr * gr * g;
                    gl += glStep; gr += grStep;
                    outp[2 * i] += (float)yl;
                    outp[2 * i + 1] += (float)yr;
                    if (useRev) { revL![i] += (float)(yl * r0); revR![i] += (float)(yr * r0); r0 += rStep; }
                    if (useDel) { delL![i] += (float)(yl * d0); delR![i] += (float)(yr * d0); d0 += dStep; }
                    if (useCho) { choL![i] += (float)(yl * c0); choR![i] += (float)(yr * c0); c0 += cStep; }
                    if (stats != null)
                    {
                        double al = Math.Abs(yl), ar = Math.Abs(yr);
                        if (al > peak) peak = al;
                        if (ar > peak) peak = ar;
                        sum += (yl * yl + yr * yr) * 0.5;
                    }
                }
            }
            if (stats != null) { stats.ChannelPeak[c] = peak; stats.ChannelSumSq[c] = sum; }
        }

        // the console's own echo works on the dry mix; the send effects are added after it
        if (con.HasEcho && song.EchoEnabled) Echo(outp, sr);

        if (choL != null)
        {
            Effects.Chorus(choL, choR!, sr, cho!, LaneValues(song.Automation, "fx.chorus.level", frames, fromStep, stepsPerFrame, 0, 2) ?? Constant(frames, C(cho!.Level, 0, 2, 0.7)), fl);
            AddReturn(outp, choL, choR!);
        }
        if (delL != null)
        {
            Effects.Delay(delL, delR!, sr, del!, stepSec,
                LaneValues(song.Automation, "fx.delay.level", frames, fromStep, stepsPerFrame, 0, 2) ?? Constant(frames, C(del!.Level, 0, 2, 0.6)),
                LaneValues(song.Automation, "fx.delay.feedback", frames, fromStep, stepsPerFrame, 0, 0.95) ?? Constant(frames, C(del!.Feedback, 0, 0.95, 0.4)), fl);
            AddReturn(outp, delL, delR!);
        }
        if (revL != null)
        {
            Effects.Reverb(revL, revR!, sr, rev!, LaneValues(song.Automation, "fx.reverb.level", frames, fromStep, stepsPerFrame, 0, 2) ?? Constant(frames, C(rev!.Level, 0, 2, 0.5)), fl);
            AddReturn(outp, revL, revR!);
        }

        if (LaneValues(song.Automation, "master.volume", frames, fromStep, stepsPerFrame, 0, 2) is { } mv)
            for (int i = 0; i < total; i++)
            {
                int f = i / fl;
                float g = (float)(mv[f] + (mv[f + 1] - mv[f]) * ((i - f * fl) / (double)fl));
                outp[2 * i] *= g; outp[2 * i + 1] *= g;
            }

        for (int i = 0; i < outp.Length; i++)
            if (!float.IsFinite(outp[i])) outp[i] = 0;

        double compGr = fx?.Compressor is { Enabled: true } comp ? Effects.Compressor(outp, sr, comp) : 0;
        bool lookahead = fx?.Limiter is { Enabled: true };
        limiterDrive = PostFilter(outp, sr, con.LowpassHz, !lookahead);
        double limGr = lookahead ? Effects.Limiter(outp, sr, fx!.Limiter!) : 0;
        if (stats != null)
        {
            stats.ExtendedMix = true; stats.LookaheadLimiter = lookahead;
            stats.CompressorGainReductionDb = compGr; stats.LimiterGainReductionDb = limGr;
        }
        return outp;
    }

    static void AddReturn(float[] outp, float[] l, float[] r)
    {
        for (int i = 0; i < l.Length; i++)
        {
            outp[2 * i] += l[i];
            outp[2 * i + 1] += r[i];
        }
    }

    /// <summary>PostFilter of the extended path: DC blocker and console low-pass, with or without the tanh soft clipper.</summary>
    static double PostFilter(float[] s, int sr, double lowpassHz, bool softClip)
    {
        if (softClip) return PostFilter(s, sr, lowpassHz);
        double drive = 0;
        double hpA = 1.0 / (1.0 + 2 * Math.PI * 25.0 / sr);
        double lpK = 1 - Math.Exp(-2 * Math.PI * Math.Min(lowpassHz, sr * 0.45) / sr);
        for (int side = 0; side < 2; side++)
        {
            double xPrev = 0, hp = 0, lp = 0;
            for (int i = side; i < s.Length; i += 2)
            {
                double x = s[i];
                hp = hpA * (hp + x - xPrev);
                xPrev = x;
                lp += lpK * (hp - lp);
                double a = Math.Abs(lp);
                if (a > drive) drive = a;
                s[i] = (float)lp;
            }
        }
        return drive;
    }
}
