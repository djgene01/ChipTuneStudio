namespace ChipTuneStudio.Core;

/// <summary>Offline renderer: runs a 60 Hz "sound driver" per channel that feeds the emulated chip voices.</summary>
public static partial class Renderer
{
    public const int SampleRate = 44100;
    const int FrameRate = 60;
    /// <summary>Longest render in frames (3 hours). Keeps the stereo buffer index (frames * 2) inside int range.</summary>
    public const int MaxFrames = SampleRate * 3600 * 3;
    /// <summary>Limiter drive (see Render) above which the mix is audibly squashed by the output limiter: tanh(1.2) = 0.83.</summary>
    public const double LimiterOverdrive = 1.2;
    static readonly Instrument Fallback = new() { Name = "default", Sustain = 1 };

    /// <summary>Render to interleaved stereo floats.</summary>
    public static float[] Render(Song song, ConsoleTemplate con, int fromStep = 0, int toStep = -1, double tailSeconds = 0)
        => Render(song, con, fromStep, toStep, tailSeconds, out _);

    /// <summary>
    /// Render to interleaved stereo floats. <paramref name="limiterDrive"/> receives the peak level of the mix going
    /// INTO the output soft limiter (1.0 = full scale): above ~1 the limiter is audibly squashing / distorting the mix.
    /// </summary>
    public static float[] Render(Song song, ConsoleTemplate con, int fromStep, int toStep, double tailSeconds, out double limiterDrive)
        => RenderCore(song, con, fromStep, toStep, tailSeconds, null, out limiterDrive);

    static float[] RenderCore(Song song, ConsoleTemplate con, int fromStep, int toStep, double tailSeconds, RenderStats? stats, out double limiterDrive)
    {
        const int sr = SampleRate;
        if (toStep < 0 || toStep > song.LengthSteps) toStep = song.LengthSteps;
        fromStep = Math.Clamp(fromStep, 0, Math.Max(0, toStep - 1));
        double stepSec = song.StepSeconds;
        double frames = Math.Round((toStep - fromStep) * stepSec * sr) + Math.Truncate(tailSeconds * sr);
        if (!(frames >= 0 && frames <= MaxFrames))
            throw new ArgumentException(frames < 0
                ? "The song length is negative"
                : $"The render would be {frames / sr / 60:0} minutes long; the limit is {MaxFrames / sr / 60} minutes");
        int total = (int)Math.Round((toStep - fromStep) * stepSec * sr) + (int)(tailSeconds * sr);
        int count = con.ChannelCount(song);

        var bufs = new float[count][];
        var plan = MixPlan.Create(song, con, count);   // which channels / songs use the synth features (none = classic path)
        var bufsR = plan.Advanced ? new float[]?[count] : null;
        if (stats != null) { stats.ChannelPeak = new double[count]; stats.ChannelSumSq = new double[count]; stats.Frames = total; }
        Parallel.For(0, count, c =>
        {
            int poly = con.SpecOf(song, c).Polyphony;
            if (plan.SynthChannel[c])
                bufs[c] = RenderChannelSynth(song, con, c, fromStep, toStep, stepSec, total, Math.Clamp(poly, 1, 64), out bufsR![c]);
            else
                bufs[c] = poly <= 1
                    ? RenderChannel(song, con, c, fromStep, toStep, stepSec, total)
                    : RenderChannelPoly(song, con, c, fromStep, toStep, stepSec, total, Math.Min(poly, 64));
        });

        if (plan.Advanced)
            return MixAdvanced(song, con, bufs, bufsR!, count, total, fromStep, stepSec, stats, out limiterDrive);

        var outp = new float[total * 2];
        for (int c = 0; c < count; c++)
        {
            var ch = song.Channels[c];
            double pan = con.SpecOf(song, c).FixedPan ?? (con.Stereo ? Math.Clamp(ch.Pan, -1, 1) : 0);
            float gl = (float)(ch.Volume * con.MasterGain * Math.Min(1, 1 - pan));
            float gr = (float)(ch.Volume * con.MasterGain * Math.Min(1, 1 + pan));
            var b = bufs[c];
            for (int i = 0; i < total; i++)
            {
                outp[2 * i] += b[i] * gl;
                outp[2 * i + 1] += b[i] * gr;
            }
        }

        if (stats != null)
            for (int c = 0; c < count; c++)
            {
                var ch = song.Channels[c];
                double pan = con.SpecOf(song, c).FixedPan ?? (con.Stereo ? Math.Clamp(ch.Pan, -1, 1) : 0);
                float gl = (float)(ch.Volume * con.MasterGain * Math.Min(1, 1 - pan));
                float gr = (float)(ch.Volume * con.MasterGain * Math.Min(1, 1 + pan));
                double peak = 0, sum = 0;
                foreach (float x in bufs[c])
                {
                    double l = x * gl, r = x * gr;
                    peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
                    sum += (l * l + r * r) * 0.5;
                }
                stats.ChannelPeak[c] = peak; stats.ChannelSumSq[c] = sum;
            }

        if (con.HasEcho && song.EchoEnabled) Echo(outp, sr);
        limiterDrive = PostFilter(outp, sr, con.LowpassHz);
        return outp;
    }

    static float[] RenderChannel(Song song, ConsoleTemplate con, int c, int fromStep, int toStep, double stepSec, int total)
    {
        const int sr = SampleRate;
        var ch = song.Channels[c];
        var buf = new float[total];
        if (ch.Muted) return buf;

        var voice = con.CreateVoice(c, sr);
        var notes = ch.Notes.Where(n => n.Step >= fromStep && n.Step < toStep && n.Length > 0).OrderBy(n => n.Step).ToList();
        int ni = 0, endSample = 0, frame = 0, countdown = 0, stage = 3;
        const int spf = sr / FrameRate;
        const double dtMs = 1000.0 / FrameRate;
        Note? cur = null;
        Instrument inst = Fallback;
        bool gate = false;
        double env = 0;

        for (int n = 0; n < total; n++)
        {
            while (ni < notes.Count && (int)Math.Round((notes[ni].Step - fromStep) * stepSec * sr) <= n)
            {
                cur = notes[ni++];
                inst = song.FindInstrument(cur.Instrument ?? ch.Instrument) ?? Fallback;
                voice.NoteOn(inst, cur.Pitch);
                gate = true;
                endSample = (int)Math.Round((cur.End - fromStep) * stepSec * sr);
                stage = 0; frame = 0; countdown = 0; env = 0;
            }
            if (cur == null) continue;
            if (gate && n >= endSample) { gate = false; stage = 2; voice.NoteOff(); }

            if (countdown-- <= 0)
            {
                countdown = spf - 1;
                EnvelopeStep(inst, ref stage, ref env);

                // pitch macros
                double semis = cur.Pitch + inst.SlideSemisPerFrame * frame;
                if (inst.Arpeggio is { Length: > 0 } arp) semis += arp[frame % arp.Length];
                double ms = frame * dtMs;
                if (inst.VibratoDepth != 0 && ms >= inst.VibratoDelayMs)
                    semis += inst.VibratoDepth * Math.Sin(2 * Math.PI * inst.VibratoRate * (ms - inst.VibratoDelayMs) / 1000.0);
                semis = Math.Clamp(semis, -24, 140);

                double vol = Math.Clamp(cur.Volume, 0, 15) / 15.0;
                var p = new FrameParams
                {
                    Semis = semis,
                    Freq = Music.Freq(semis),
                    Volume = voice.OwnEnvelope ? vol : vol * Math.Clamp(env, 0, 1),
                    Duty = inst.DutySeq is { Length: > 0 } ds ? ds[Math.Min(frame, ds.Length - 1)] : inst.Duty,
                };
                voice.Frame(inst, p);
                frame++;
            }
            buf[n] = voice.Next();
        }
        return buf;
    }

    static readonly double AttackCurveNorm = 1 - Math.Exp(-5);

    /// <summary>
    /// One 60 Hz step of the instrument volume envelope (stage 0 attack, 1 decay / sustain, 2 release).
    /// envelopeCurve "exponential": the attack follows 1 - e^-5x (fast rise, gentle arrival), decay and release
    /// fall exponentially and reach -60 dB (then the target) at decayMs / releaseMs, like an analog envelope.
    /// </summary>
    static void EnvelopeStep(Instrument inst, ref int stage, ref double env)
    {
        const double dtMs = 1000.0 / FrameRate;
        bool exp = string.Equals(inst.EnvelopeCurve, "exponential", StringComparison.OrdinalIgnoreCase);
        if (stage == 0)
        {
            if (inst.AttackMs <= 0) env = 1;
            else if (exp)
            {
                double x = -Math.Log(1 - Math.Clamp(env, 0, 0.9999) * AttackCurveNorm) / 5 + dtMs / inst.AttackMs;
                env = x >= 1 ? 1 : (1 - Math.Exp(-5 * x)) / AttackCurveNorm;
            }
            else env += dtMs / inst.AttackMs;
            if (env >= 1) { env = 1; stage = 1; }
        }
        else if (stage == 1)
        {
            if (inst.DecayMs <= 0) env = inst.Sustain;
            else if (exp)
            {
                env = inst.Sustain + (env - inst.Sustain) * Math.Exp(-6.9 * dtMs / inst.DecayMs);
                if (env - inst.Sustain < 1e-3) env = inst.Sustain;
            }
            else env = Math.Max(inst.Sustain, env - dtMs / inst.DecayMs);
        }
        else if (stage == 2)
        {
            if (inst.ReleaseMs <= 0) env = 0;
            else if (exp)
            {
                env *= Math.Exp(-6.9 * dtMs / inst.ReleaseMs);
                if (env < 1e-3) env = 0;
            }
            else env = Math.Max(0, env - dtMs / inst.ReleaseMs);
        }
    }

    // ------------------------------------------------------------------ polyphonic channels

    /// <summary>One voice of a polyphonic channel: a chip voice plus its own copy of the 60 Hz driver state.</summary>
    sealed class PolySlot
    {
        public readonly IVoice Voice;
        readonly IPolyVoice? _poly;
        public bool Active, Gate;
        public Note Cur = null!;
        public Instrument Inst = Fallback;
        public int StartSample, EndSample;
        public float Last;
        int _frame, _countdown, _stage;
        double _env;
        // synth-feature path
        SynthVoice? _x;
        int _glideFrames;
        double _glideDelta;

        public PolySlot(IVoice voice) { Voice = voice; _poly = voice as IPolyVoice; }

        /// <summary>True if the voice restarts from silence on NoteOn (so a stolen voice can be de-clicked).</summary>
        public bool StartsFromSilence => _poly != null;

        public void Start(Note note, Instrument inst, int startSample, int endSample)
        {
            Cur = note; Inst = inst; StartSample = startSample; EndSample = endSample;
            Voice.NoteOn(inst, note.Pitch);
            Active = true; Gate = true;
            _stage = 0; _frame = 0; _countdown = 0; _env = 0; Last = 0;
        }

        /// <summary>Start a note on the synth-feature path (velocity, pan, glide from <paramref name="glideFrom"/>).</summary>
        public void StartX(Note note, Instrument inst, int startSample, int endSample, bool smoothPitch, double? glideFrom)
        {
            Cur = note; Inst = inst; StartSample = startSample; EndSample = endSample;
            _x = (SynthVoice)Voice;
            int vel = note.Velocity ?? (int)Math.Round(Math.Clamp(note.Volume, 0, 15) / 15.0 * 127);
            int glide = Math.Clamp(inst.GlideMs, 0, 10000);
            _glideFrames = 0; _glideDelta = 0;
            if (glide > 0 && glideFrom is double from && from != note.Pitch)
            {
                _glideFrames = Math.Max(1, (int)Math.Round(glide * FrameRate / 1000.0));
                _glideDelta = from - note.Pitch;
            }
            _x.NoteOn(inst, note.Pitch, new VoiceContext(vel, note.Pan ?? 0, smoothPitch || _glideFrames > 0));
            Active = true; Gate = true;
            _stage = 0; _frame = 0; _countdown = 0; _env = 0; Last = 0;
        }

        /// <summary>Choke group of the note sounding in this slot (0 = none).</summary>
        public int ChokeGroup => Active && _x != null ? _x.ChokeGroup : 0;
        public void Choke() => _x?.Choke();

        /// <summary>Tick of the synth-feature path: the classic 60 Hz driver plus glide, pitch bend and filter automation.</summary>
        public void TickX(int n, double bend, double cutoff, double resonance, bool hasResonance, out float l, out float r)
        {
            const int spf = SampleRate / FrameRate;
            const double dtMs = 1000.0 / FrameRate;
            var inst = Inst;
            if (Gate && n >= EndSample) { Gate = false; _stage = 2; Voice.NoteOff(); }

            if (_countdown-- <= 0)
            {
                _countdown = spf - 1;
                EnvelopeStep(inst, ref _stage, ref _env);

                double semis = Cur.Pitch + inst.SlideSemisPerFrame * _frame;
                if (inst.Arpeggio is { Length: > 0 } arp) semis += arp[_frame % arp.Length];
                double ms = _frame * dtMs;
                if (inst.VibratoDepth != 0 && ms >= inst.VibratoDelayMs)
                    semis += inst.VibratoDepth * Math.Sin(2 * Math.PI * inst.VibratoRate * (ms - inst.VibratoDelayMs) / 1000.0);
                if (_frame < _glideFrames) semis += _glideDelta * (1 - (_frame + 1.0) / _glideFrames);
                semis += bend;
                semis = double.IsFinite(semis) ? Math.Clamp(semis, -24, 140) : Cur.Pitch;

                double vol = Math.Clamp(Cur.Volume, 0, 15) / 15.0;
                double env = double.IsFinite(_env) ? Math.Clamp(_env, 0, 1) : 0;
                var p = new FrameParams
                {
                    Semis = semis,
                    Freq = Music.Freq(semis),
                    Volume = Voice.OwnEnvelope ? vol : vol * env,
                    Duty = inst.DutySeq is { Length: > 0 } ds ? ds[Math.Min(_frame, ds.Length - 1)] : inst.Duty,
                    CutoffOffset = cutoff, Resonance = resonance, HasResonance = hasResonance,
                };
                Voice.Frame(inst, p);
                _frame++;

                if (_frame > 1 && _x!.Silent)
                {
                    Active = false; Last = 0;
                    l = r = 0;
                    return;
                }
            }
            _x!.NextStereo(out l, out r);
            Last = (l + r) * 0.5f;
        }

        public float Tick(int n)
        {
            const int spf = SampleRate / FrameRate;
            const double dtMs = 1000.0 / FrameRate;
            var inst = Inst;
            if (Gate && n >= EndSample) { Gate = false; _stage = 2; Voice.NoteOff(); }

            if (_countdown-- <= 0)
            {
                _countdown = spf - 1;
                EnvelopeStep(inst, ref _stage, ref _env);

                double semis = Cur.Pitch + inst.SlideSemisPerFrame * _frame;
                if (inst.Arpeggio is { Length: > 0 } arp) semis += arp[_frame % arp.Length];
                double ms = _frame * dtMs;
                if (inst.VibratoDepth != 0 && ms >= inst.VibratoDelayMs)
                    semis += inst.VibratoDepth * Math.Sin(2 * Math.PI * inst.VibratoRate * (ms - inst.VibratoDelayMs) / 1000.0);
                semis = Math.Clamp(semis, -24, 140);

                double vol = Math.Clamp(Cur.Volume, 0, 15) / 15.0;
                var p = new FrameParams
                {
                    Semis = semis,
                    Freq = Music.Freq(semis),
                    Volume = Voice.OwnEnvelope ? vol : vol * Math.Clamp(_env, 0, 1),
                    Duty = inst.DutySeq is { Length: > 0 } ds ? ds[Math.Min(_frame, ds.Length - 1)] : inst.Duty,
                };
                Voice.Frame(inst, p);
                _frame++;

                // free the voice once it has gone silent (release finished, one-shot ended, decayed to nothing)
                if (_frame > 1 && (_poly != null ? _poly.Silent : !Gate && _env <= 0))
                {
                    Active = false; Last = 0;
                    return 0f;
                }
            }
            return Last = Voice.Next();
        }
    }

    /// <summary>
    /// Pick the voice for a new note starting at sample <paramref name="now"/>: same-note retrigger, then a free voice,
    /// then steal the note that ended earliest (a note ending at <paramref name="now"/> counts as ended even though its
    /// slot has not been ticked yet), then the oldest held note. Voices started at <paramref name="now"/> are never
    /// stolen: null means every voice was taken by a note of this very onset, so the surplus note is dropped.
    /// </summary>
    static PolySlot? Allocate(PolySlot[] slots, Note note, Instrument inst, int now)
    {
        foreach (var s in slots)
            if (s.Active && s.Cur.Pitch == note.Pitch && ReferenceEquals(s.Inst, inst)) return s;
        foreach (var s in slots)
            if (!s.Active) return s;
        PolySlot? best = null;
        foreach (var s in slots)
            if (s.StartSample < now && (!s.Gate || s.EndSample <= now) && (best == null || s.EndSample < best.EndSample)) best = s;
        if (best != null) return best;
        foreach (var s in slots)
            if (s.StartSample < now && (best == null || s.StartSample < best.StartSample)) best = s;
        return best;
    }

    static float[] RenderChannelPoly(Song song, ConsoleTemplate con, int c, int fromStep, int toStep, double stepSec, int total, int polyphony)
    {
        const int sr = SampleRate;
        var ch = song.Channels[c];
        var buf = new float[total];
        if (ch.Muted) return buf;

        // same-onset notes go lowest first, so when an onset has more notes than voices the highest ones are the surplus
        var notes = ch.Notes.Where(n => n.Step >= fromStep && n.Step < toStep && n.Length > 0).OrderBy(n => n.Step).ThenBy(n => n.Pitch).ToList();
        var slots = new PolySlot[polyphony];
        for (int i = 0; i < polyphony; i++) slots[i] = new PolySlot(con.CreateVoice(c, sr));
        int ni = 0, live = 0;
        double resid = 0; // decaying offset that hides the discontinuity when a sounding voice is stolen

        for (int n = 0; n < total; n++)
        {
            while (ni < notes.Count && (int)Math.Round((notes[ni].Step - fromStep) * stepSec * sr) <= n)
            {
                var note = notes[ni++];
                var inst = song.FindInstrument(note.Instrument ?? ch.Instrument) ?? Fallback;
                var slot = Allocate(slots, note, inst, n);
                if (slot == null) continue; // more notes than voices on one onset: the surplus (later-sorted) ones are dropped
                if (slot.Active && slot.StartsFromSilence) resid += slot.Last;
                slot.Start(note, inst, n, (int)Math.Round((note.End - fromStep) * stepSec * sr));
                live = polyphony;
            }
            if (live == 0 && resid == 0) continue;

            double acc = 0;
            live = 0;
            foreach (var s in slots)
            {
                if (!s.Active) continue;
                acc += s.Tick(n);
                if (s.Active) live++;
            }
            if (resid != 0)
            {
                acc += resid;
                resid *= 0.985;
                if (Math.Abs(resid) < 1e-6) resid = 0;
            }
            buf[n] = (float)acc;
        }
        return buf;
    }

    // ------------------------------------------------------------------ helpers for exports

    /// <summary>
    /// Render the whole song <paramref name="loops"/> times back to back (release tails and echo carry over each
    /// loop point), followed by <paramref name="tailSeconds"/> of ring-out. loops &lt;= 1 is identical to Render().
    /// </summary>
    public static float[] RenderLoops(Song song, ConsoleTemplate con, int loops = 1, double tailSeconds = 0)
        => RenderLoops(song, con, loops, tailSeconds, out _);

    /// <summary>RenderLoops that also reports the limiter drive (see Render).</summary>
    public static float[] RenderLoops(Song song, ConsoleTemplate con, int loops, double tailSeconds, out double limiterDrive)
    {
        if (loops <= 1) return Render(song, con, 0, -1, tailSeconds, out limiterDrive);
        // check before cloning: the looped copy of an over-long request would itself exhaust memory
        double frames = (double)song.LengthSteps * loops * song.StepSeconds * SampleRate + tailSeconds * SampleRate;
        if (frames > MaxFrames)
            throw new ArgumentException($"The render would be {frames / SampleRate / 60:0} minutes long; the limit is {MaxFrames / SampleRate / 60} minutes (use fewer loops)");
        var rep = ProjectIO.Clone(song);
        int len = song.LengthSteps;
        for (int c = 0; c < rep.Channels.Count; c++)
        {
            var src = song.Channels[c].Notes.Where(n => n.Step >= 0 && n.Step < len).ToList();
            var dst = rep.Channels[c].Notes;
            dst.Clear();
            for (int l = 0; l < loops; l++)
                foreach (var n in src)
                    dst.Add(new Note { Step = n.Step + l * len, Length = n.Length, Pitch = n.Pitch, Volume = n.Volume, Instrument = n.Instrument, Velocity = n.Velocity, Pan = n.Pan });
            RepeatLanes(rep.Channels[c].Automation, len, loops);
        }
        RepeatLanes(rep.Automation, len, loops);
        rep.LengthSteps = len * loops;
        return Render(rep, con, 0, -1, tailSeconds, out limiterDrive);
    }

    /// <summary>Peak (max |sample|) and RMS of an interleaved float buffer.</summary>
    public static (double Peak, double Rms) Measure(float[] samples)
    {
        double peak = 0, sum = 0;
        foreach (var f in samples)
        {
            double a = Math.Abs(f);
            if (a > peak) peak = a;
            sum += (double)f * f;
        }
        return (peak, samples.Length == 0 ? 0 : Math.Sqrt(sum / samples.Length));
    }

    /// <summary>S-DSP style echo: ~96 ms delay with a low-passed feedback path.</summary>
    static void Echo(float[] s, int sr)
    {
        int d = (int)(0.096 * sr);
        var bl = new float[d]; var br = new float[d];
        float lpl = 0, lpr = 0;
        int idx = 0;
        for (int i = 0; i < s.Length / 2; i++)
        {
            float dl = bl[idx], dr = br[idx];
            lpl += 0.45f * (s[2 * i] + dl * 0.42f - lpl);
            lpr += 0.45f * (s[2 * i + 1] + dr * 0.42f - lpr);
            bl[idx] = lpl; br[idx] = lpr;
            s[2 * i] += dl * 0.33f;
            s[2 * i + 1] += dr * 0.33f;
            if (++idx >= d) idx = 0;
        }
    }

    /// <summary>DC-blocking high-pass, console output low-pass and a soft limiter.</summary>
    /// <returns>Peak |level| fed into the limiter (before tanh).</returns>
    static double PostFilter(float[] s, int sr, double lowpassHz)
    {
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
                s[i] = (float)Math.Tanh(lp);
            }
        }
        return drive;
    }
}
