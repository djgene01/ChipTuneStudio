namespace ChipTuneStudio.Core.GameMusic;

/// <summary>
/// Turns writes to the NES APU (2A03) - and the Konami VRC6 expansion - into notes. It follows the chip a frame at a
/// time: register writes, then the frame counter (envelopes and linear counter four times, length counters twice).
/// Pulse, triangle and VRC6 channels become melodic parts; noise and DPCM become drum hits.
/// </summary>
public static class NesApu
{
    public const double NtscClock = 1789773, PalClock = 1662607;

    static readonly int[] LengthTable =
    {
        10, 254, 20, 2, 40, 4, 80, 6, 160, 8, 60, 10, 14, 12, 26, 14,
        12, 16, 24, 18, 48, 20, 96, 22, 192, 24, 72, 26, 16, 28, 32, 30,
    };
    static readonly int[] DpcmRateNtsc = { 428, 380, 340, 320, 286, 254, 226, 214, 190, 160, 142, 128, 106, 84, 72, 54 };
    /// <summary>General MIDI keys given to the DPCM samples in the order they first play.</summary>
    static readonly int[] SampleKeys = { 36, 38, 42, 46, 49, 45, 48, 39, 51, 50, 41, 56 };

    sealed class Envelope
    {
        public bool Constant, Loop, Start;
        public int Volume, Divider, Decay;
        public int Output => Constant ? Volume : Decay;
        public void Clock()
        {
            if (Start) { Start = false; Decay = 15; Divider = Volume; return; }
            if (Divider > 0) { Divider--; return; }
            Divider = Volume;
            if (Decay > 0) Decay--; else if (Loop) Decay = 15;
        }
    }

    sealed class Pulse
    {
        public Envelope Env = new();
        public int Timer, Length, Duty;
        public bool Enabled, Trigger;
    }

    public sealed class Result
    {
        public NoteTracker Tracker { get; } = new();
        public bool UsedVrc6 { get; set; }
        public int DpcmSamples { get; set; }
    }

    /// <summary>
    /// Decode a time-ordered list of APU writes ($4000-$4017, VRC6 $9000-$B002). frameRate = the music's update rate
    /// (60 for NTSC NSFs); seconds = how long to follow the chip.
    /// </summary>
    public static Result Decode(IReadOnlyList<RegWrite> writes, double frameRate, double clock, double seconds, bool vrc6)
    {
        var res = new Result();
        var tr = res.Tracker;
        int pPulse1 = tr.AddPart("Pulse 1", 80), pPulse2 = tr.AddPart("Pulse 2", 80), pTri = tr.AddPart("Triangle", 38);
        int pNoise = tr.AddPart("Noise", 0, drums: true), pDpcm = tr.AddPart("DPCM", 0, drums: true);
        int pV1 = -1, pV2 = -1, pSaw = -1;

        var pulses = new[] { new Pulse(), new Pulse() };
        int triTimer = 0, triLength = 0, triLinear = 0, triReload = 0;
        bool triControl = false, triReloadFlag = false, triEnabled = false, triTrigger = false;
        var noise = new Envelope();
        int noiseLength = 0, noisePeriod = 0;
        bool noiseEnabled = false, noiseTrigger = false, noiseHalt = false;
        int noiseLast = 0;
        int dpcmRate = 0, dpcmAddr = 0, dpcmLen = 0;
        double dpcmBusyUntil = -1;
        var dpcmKeys = new Dictionary<(int, int), int>();
        // VRC6: two pulses (volume 0-15) and a saw (rate 0-42)
        var vTimer = new int[3]; var vVol = new int[3]; var vOn = new bool[3];
        int[] lastTimer = { -1, -1 };
        int lastTriggerFrame0 = -9, lastTriggerFrame1 = -9;

        static int Vel(int vol15) => vol15 <= 0 ? 0 : 24 + vol15 * 103 / 15;

        int frames = (int)Math.Ceiling(seconds * frameRate);
        int wi = 0;
        for (int f = 0; f < frames; f++)
        {
            double t0 = f / frameRate, t1 = (f + 1) / frameRate;
            while (wi < writes.Count && writes[wi].Time < t1)
            {
                var w = writes[wi++];
                int a = w.Address, v = w.Value & 0xFF;
                if (a is >= 0x4000 and <= 0x4007)
                {
                    var p = pulses[(a - 0x4000) >> 2];
                    switch (a & 3)
                    {
                        case 0: p.Duty = v >> 6; p.Env.Loop = (v & 0x20) != 0; p.Env.Constant = (v & 0x10) != 0; p.Env.Volume = v & 15; break;
                        case 2: p.Timer = (p.Timer & 0x700) | v; break;
                        case 3:
                            p.Timer = (p.Timer & 0xFF) | ((v & 7) << 8);
                            if (p.Enabled) p.Length = LengthTable[v >> 3];
                            p.Env.Start = true; p.Trigger = true;
                            break;
                    }
                }
                else if (a == 0x4008) { triControl = (v & 0x80) != 0; triReload = v & 0x7F; }
                else if (a == 0x400A) triTimer = (triTimer & 0x700) | v;
                else if (a == 0x400B)
                {
                    triTimer = (triTimer & 0xFF) | ((v & 7) << 8);
                    if (triEnabled) triLength = LengthTable[v >> 3];
                    triReloadFlag = true; triTrigger = true;
                }
                else if (a == 0x400C) { noiseHalt = (v & 0x20) != 0; noise.Loop = noiseHalt; noise.Constant = (v & 0x10) != 0; noise.Volume = v & 15; }
                else if (a == 0x400E) noisePeriod = v & 15;
                else if (a == 0x400F) { if (noiseEnabled) noiseLength = LengthTable[v >> 3]; noise.Start = true; noiseTrigger = true; }
                else if (a == 0x4010) dpcmRate = v & 15;
                else if (a == 0x4012) dpcmAddr = v;
                else if (a == 0x4013) dpcmLen = v;
                else if (a == 0x4015)
                {
                    pulses[0].Enabled = (v & 1) != 0; if (!pulses[0].Enabled) pulses[0].Length = 0;
                    pulses[1].Enabled = (v & 2) != 0; if (!pulses[1].Enabled) pulses[1].Length = 0;
                    triEnabled = (v & 4) != 0; if (!triEnabled) triLength = 0;
                    noiseEnabled = (v & 8) != 0; if (!noiseEnabled) noiseLength = 0;
                    if ((v & 0x10) == 0) dpcmBusyUntil = -1;
                    else if (w.Time >= dpcmBusyUntil)
                    {
                        // starting a sample that is not already playing: a drum hit. The sample (address, length) picks the key.
                        double bits = (dpcmLen * 16 + 1) * 8.0;
                        double dur = bits * DpcmRateNtsc[dpcmRate] / clock;
                        dpcmBusyUntil = w.Time + dur;
                        if (!dpcmKeys.TryGetValue((dpcmAddr, dpcmLen), out int key))
                            dpcmKeys[(dpcmAddr, dpcmLen)] = key = SampleKeys[Math.Min(dpcmKeys.Count, SampleKeys.Length - 1)];
                        tr.Hit(pDpcm, w.Time, key, 100, Math.Min(dur, 0.5));
                    }
                }
                else if (vrc6 && a is >= 0x9000 and <= 0xB002)
                {
                    int ch = (a >> 12) - 9, reg = a & 3;
                    if (ch is < 0 or > 2 || reg > 2) continue;
                    res.UsedVrc6 = true;
                    if (reg == 0) vVol[ch] = ch == 2 ? v & 0x3F : v & 15;
                    else if (reg == 1) vTimer[ch] = (vTimer[ch] & 0xF00) | v;
                    else { vTimer[ch] = (vTimer[ch] & 0xFF) | ((v & 15) << 8); vOn[ch] = (v & 0x80) != 0; }
                }
            }

            // ---- what the channels sound like this frame
            for (int i = 0; i < 2; i++)
            {
                var p = pulses[i];
                int part = i == 0 ? pPulse1 : pPulse2;
                ref int lastTrig = ref (i == 0 ? ref lastTriggerFrame0 : ref lastTriggerFrame1);
                bool trig = p.Trigger;
                // a driver that rewrites the high period byte every frame is not starting a note every frame
                if (trig && lastTrig == f - 1 && lastTimer[i] == p.Timer) trig = false;
                if (p.Trigger) lastTrig = f;
                p.Trigger = false;
                lastTimer[i] = p.Timer;
                bool on = p.Enabled && p.Length > 0 && p.Timer >= 8;
                double hz = clock / (16.0 * (p.Timer + 1));
                tr.Update(part, t0, NoteTracker.MidiOf(hz), on ? Vel(p.Env.Output) : 0, trig);
            }
            {
                bool on = triEnabled && triLength > 0 && triLinear > 0 && triTimer >= 2;
                // the triangle has no volume; the linear counter is reloaded at the next quarter frame, so look ahead
                if (triReloadFlag && triEnabled && triLength > 0 && triReload > 0 && triTimer >= 2) on = true;
                tr.Update(pTri, t0, NoteTracker.MidiOf(clock / (32.0 * (triTimer + 1))), on ? 100 : 0, triTrigger);
                triTrigger = false;
            }
            {
                // a hit: a length / envelope restart, or (drivers with software envelopes) the volume rising from silence
                int now = noiseEnabled && noiseLength > 0 ? noise.Output : 0;
                int vol = noiseTrigger ? (noise.Constant ? noise.Volume : 15) : now > noiseLast ? now : 0;
                if (noiseEnabled && vol > 0 && (noiseTrigger || noiseLast == 0))
                    tr.Hit(pNoise, t0, noisePeriod <= 4 ? (noiseHalt ? 46 : 42) : noisePeriod <= 9 ? 38 : 36, Vel(vol));
                noiseLast = noiseTrigger ? Math.Max(1, vol) : now;
                noiseTrigger = false;
            }
            if (vrc6)
            {
                if (res.UsedVrc6 && pV1 < 0)
                {
                    pV1 = tr.AddPart("VRC6 Pulse 1", 80); pV2 = tr.AddPart("VRC6 Pulse 2", 80); pSaw = tr.AddPart("VRC6 Saw", 81);
                }
                if (pV1 >= 0)
                {
                    tr.Update(pV1, t0, NoteTracker.MidiOf(clock / (16.0 * (vTimer[0] + 1))), vOn[0] ? Vel(vVol[0]) : 0, false);
                    tr.Update(pV2, t0, NoteTracker.MidiOf(clock / (16.0 * (vTimer[1] + 1))), vOn[1] ? Vel(vVol[1]) : 0, false);
                    tr.Update(pSaw, t0, NoteTracker.MidiOf(clock / (14.0 * (vTimer[2] + 1))), vOn[2] ? Vel(Math.Min(15, vVol[2] * 15 / 42)) : 0, false);
                }
            }

            // ---- frame counter: 4 quarter frames (envelopes, linear counter), 2 half frames (length counters)
            for (int q = 0; q < 4; q++)
            {
                foreach (var p in pulses) p.Env.Clock();
                noise.Clock();
                if (triReloadFlag) triLinear = triReload; else if (triLinear > 0) triLinear--;
                if (!triControl) triReloadFlag = false;
                if (q is 1 or 3)
                {
                    foreach (var p in pulses) if (!p.Env.Loop && p.Length > 0) p.Length--;
                    if (!triControl && triLength > 0) triLength--;
                    if (!noiseHalt && noiseLength > 0) noiseLength--;
                }
            }
        }
        tr.Finish(frames / frameRate);
        res.DpcmSamples = dpcmKeys.Count;
        return res;
    }
}
