using static ChipTuneStudio.Core.SynthFeatures;

namespace ChipTuneStudio.Core;

// Per-voice distortion stage of the studio voice (instrument.distortion), after the filter and before the volume
// envelope, so the tone does not change as a note fades: waveshaper -> bit crusher -> sample-rate reducer, then
// wet / dry mix. Curves adapted from Walzer (MIT, (c) 2026 Dominik Scholz).
public sealed partial class SynthVoice
{
    bool _dOn;
    int _dType, _dHold, _dCnt;
    double _dDrive, _dNorm, _dBias, _dMix, _dSteps, _dHeldL, _dHeldR;

    void DistortionOn(DistortionSettings? d)
    {
        _dOn = d != null;
        if (d == null) return;
        _dType = Array.IndexOf(DistortionTypes, (d.Type ?? "").ToLowerInvariant());
        if (_dType < 0) _dType = 0;
        double amt = C(d.Amount, 0, 1, 0.5);
        _dDrive = amt > 0 ? 1 + 15 * amt * amt : 0;  // 1..16x; squared so low settings stay subtle
        _dBias = 0.3 * amt;
        _dNorm = 1;
        if (_dDrive > 0 && _dType is not (6 or 7)) // folders already stay within -1..1
        {
            double peak = Math.Abs(ShapeCurve(1));
            _dNorm = peak > 1e-6 ? Math.Min(1 / peak, 4) : 1;
        }
        _dMix = C(d.Mix, 0, 1, 1);
        int bits = Math.Clamp(d.CrushBits, 0, 16);
        _dSteps = bits > 0 ? Math.Pow(2, bits - 1) : 0;
        _dHold = Math.Clamp(d.Downsample, 1, 64);
        _dCnt = 0; _dHeldL = _dHeldR = 0;
    }

    double ShapeCurve(double x)
    {
        double g = _dDrive, z = g * x;
        switch (_dType)
        {
            case 1: return Math.Clamp(z, -1, 1);
            case 2: { z = Math.Clamp(z, -1, 1); return 1.5 * z - 0.5 * z * z * z; }
            case 3: return z > 0 ? 1 - Math.Exp(-z) : 0.25 * (Math.Exp(z) - 1);
            case 4: return Math.Tanh(z + _dBias) - Math.Tanh(_dBias);
            case 5: return z > 0 ? Math.Tanh(z) : z / (1 + 0.5 * Math.Abs(z));
            case 6: { double y = (0.25 * z + 0.25) % 1; if (y < 0) y += 1; return y < 0.5 ? 4 * y - 1 : 3 - 4 * y; }
            case 7: return Math.Sin(0.5 * Math.PI * z);
            case 8: { double k = g - 1; return (1 + k) * x / (1 + k * Math.Abs(x)); }
            default: return Math.Tanh(z);
        }
    }

    double Shape1(double x)
    {
        double y = _dDrive > 0 ? ShapeCurve(x) * _dNorm : x;
        if (_dSteps > 0) y = Math.Round(y * _dSteps) / _dSteps;
        return y;
    }

    void Distort(ref double l, ref double r, bool two)
    {
        double wl, wr;
        if (_dHold > 1)
        {
            if (_dCnt == 0) { _dHeldL = Shape1(l); _dHeldR = two ? Shape1(r) : _dHeldL; }
            if (++_dCnt >= _dHold) _dCnt = 0;
            wl = _dHeldL; wr = _dHeldR;
        }
        else
        {
            wl = Shape1(l);
            wr = two ? Shape1(r) : wl;
        }
        if (_dMix >= 1) { l = wl; r = wr; }
        else { l += (wl - l) * _dMix; r += (wr - r) * _dMix; }
    }
}
