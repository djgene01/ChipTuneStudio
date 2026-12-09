namespace ChipTuneStudio.Core.GameMusic;

/// <summary>
/// One write to a sound chip register, as captured while a game music file plays: the time in seconds from the start,
/// the register address (meaning depends on the chip: an NES APU / expansion address, an SPC700 DSP register, ...)
/// and the byte written.
/// </summary>
public readonly record struct RegWrite(double Time, int Address, int Value);
