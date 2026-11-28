using ChipTuneStudio.Core;

namespace ChipTuneStudio.App.Scripting;

/// <summary>
/// Starter scripts inserted by the SCRIPT view's TEMPLATE button. Edit the text here.
/// {ID} = console id, {NAME} = console name, {BPM} = the console's default tempo.
/// </summary>
public static class ScriptTemplates
{
    /// <summary>Used when the 'chiptune' package is installed next to the app (the normal case).</summary>
    const string Package = """
        # {NAME} - starter script. Press RUN (or let Claude call run_python).
        # Full reference: python\chiptune\API.md  (MCP tool: get_python_api)
        from chiptune import Song

        song = Song("{ID}", name="My {ID} tune", bpm={BPM})
        {BODY}
        song.load()                      # show it in the studio
        # song.play()                    # ...and start playback
        # song.export("my-tune.mp3")     # written to Documents\ChipTune Studio
        print(song.name, "ready")
        """;

    const string PackagePolyBody = """
        lead, chords, bass = song.track("Lead"), song.track("Chords"), song.track("Bass")

        for bar, (root, chord) in enumerate([("A2", "A3 C4 E4"), ("F2", "F3 A3 C4"), ("C3", "C4 E4 G4"), ("G2", "G3 B3 D4")]):
            at = bar * 16                                        # 16 steps = one 4/4 bar
            chords.chord(chord.split(), 16, at=at, volume=10)    # polyphonic track: notes that start together
            for beat in range(4):
                bass.note(root, 3, at=at + beat * 4)

        song.drums(kick="x...x...x...x...", snare="....x.......x...", hat="..x...x...x...x.", bars=4)
        lead.seq("E5:4 C5:2 E5:2 A5:6 G5:2 | F5:4 A5:4 C6:6 A5:2 | G5:4 E5:4 C5:4 E5:4 | D5:6 B4:2 G4:8", at=0)

        # Synth features of the studio console (API.md sections 19-28) - uncomment to try:
        # song.effects.preset("synthwave")     # reverb, delay, chorus, compressor, limiter  (song.fx is the FX TRACK, not the effects)
        # lead.send(reverb=0.3, delay=0.2)     # effects only sound on tracks that send to them
        # song.pad.duck("drums")               # sidechain: the pad dips whenever the drums play
        # song.keys.instrument = "DX E.Piano"  # a DX-style 6-operator FM preset (see also "Juno Pad", "Supersaw Lead" ...)
        # song.kit.use("909")                  # drum machine for song.drums(...): "808", "909" or "default" (call it before drums())
        # song.analyze()                       # load + measure the mix: loudness, peak, clipping, track levels in the run result
        """;

    const string PackageMonoBody = """
        lead, bass = song.tracks[0], song.tracks[1]          # classic chip channels play ONE note at a time

        lead.seq("E5:4 C5:2 E5:2 A5:6 G5:2 | F5:4 A5:4 C6:6 A5:2 | G5:4 E5:4 C5:4 E5:4 | D5:6 B4:2 G4:8", at=0)
        bass.seq("A3:4 A3:4 A3:4 A3:4 | F3:4 F3:4 F3:4 F3:4 | C3:4 C3:4 C3:4 C3:4 | G3:4 G3:4 G3:4 G3:4", at=0)
        """;

    /// <summary>Fallback when the package is missing: talks the raw session protocol with the standard library only.</summary>
    const string Raw = """
        # {NAME} - starter script (raw session protocol; the 'chiptune' package was not found).
        import json, os, re

        session = os.environ["CHIPTUNE_SESSION_DIR"]
        with open(os.path.join(session, "catalog.json"), encoding="utf-8") as f:
            console = next(c for c in json.load(f)["consoles"] if c["id"] == "{ID}")
        inst = {i["name"]: i["id"] for i in console["instruments"]}

        NAMES = {"C": 0, "D": 2, "E": 4, "F": 5, "G": 7, "A": 9, "B": 11}
        def midi(name):                      # "C4" -> 60, "F#3" -> 54, "Bb5" -> 82
            semi, rest = NAMES[name[0].upper()], name[1:]
            while rest[0] in "#b":
                semi += 1 if rest[0] == "#" else -1
                rest = rest[1:]
            return (int(rest) + 1) * 12 + semi

        channels = [{"name": c["name"], "instrument": inst.get(c["defaultInstrument"], 1), "volume": 1.0,
                     "pan": c["fixedPan"] if c["fixedPan"] is not None else c["defaultPan"], "muted": False, "notes": []}
                    for c in console["channels"]]

        def write(channel, sequence, start=0, volume=15):
            # "E5:4 G5:2 R:2" -> notes one after another; [C4 E4 G4]:8 is a chord (polyphonic channels only)
            step = start
            for tok in re.findall(r"\[[^\]]*\]\S*|\S+", sequence):
                if tok == "|":
                    continue
                head, sep, length = tok.rpartition(":")
                if not sep:
                    head, length = tok, "1"
                length = int(length)
                if head.upper() != "R":
                    for name in head.strip("[]").split():
                        channels[channel]["notes"].append({"step": step, "length": length, "pitch": midi(name), "volume": volume})
                step += length
            return step

        end = write(0, "E5:4 C5:2 E5:2 A5:6 G5:2 | F5:4 A5:4 C6:6 A5:2 | G5:4 E5:4 C5:4 E5:4 | D5:6 B4:2 G4:8")
        {BODY}
        song = {"name": "My {ID} tune", "consoleId": "{ID}", "bpm": {BPM}, "stepsPerBeat": 4, "lengthSteps": end,
                "loop": True, "echoEnabled": console["echo"], "channels": channels, "instruments": console["instruments"]}

        result = {"version": 1, "song": song, "exports": [], "saves": [], "play": False, "warnings": []}
        # result["exports"].append({"path": "my-tune.mp3", "format": "mp3", "song": None, "bitrateKbps": 192, "loops": 1, "tailSeconds": 1.5})
        with open(os.path.join(session, "result.json"), "w", encoding="utf-8") as f:
            json.dump(result, f)
        print("built", song["name"], "-", end, "steps")
        """;

    const string RawPolyBody = """write({CH}, "[A3 C4 E4]:16 [F3 A3 C4]:16 [C4 E4 G4]:16 [G3 B3 D4]:16", volume=10)   # chords on a polyphonic track""";
    const string RawMonoBody = """write(1, "A3:4 A3:4 A3:4 A3:4 | F3:4 F3:4 F3:4 F3:4 | C3:4 C3:4 C3:4 C3:4 | G3:4 G3:4 G3:4 G3:4")   # one note at a time per channel""";

    public static string For(ConsoleTemplate con, bool hasPackage)
    {
        bool poly = con.Channels.Any(c => c.Polyphony > 1);
        string body;
        if (hasPackage) body = poly && con.Id == Consoles.StudioId ? PackagePolyBody : PackageMonoBody;
        else if (poly)
        {
            int ch = Array.FindIndex(con.Channels, c => c.Role == "chords");
            body = RawPolyBody.Replace("{CH}", (ch < 0 ? Array.FindIndex(con.Channels, c => c.Polyphony > 1) : ch).ToString());
        }
        else body = con.Channels.Length > 1 ? RawMonoBody : "";
        return (hasPackage ? Package : Raw)
            .Replace("{BODY}", body)
            .Replace("{ID}", con.Id)
            .Replace("{NAME}", con.Name)
            .Replace("{BPM}", con.DefaultBpm.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
            .Replace("\r\n", "\n").TrimEnd() + "\n";
    }
}
