namespace Games.InstantCamera;

/// <summary>
/// What the player is doing and holding, as far as the keys depend on it. Plain values: what
/// the screen says about the keys is worked out from these alone, and so without a window.
/// </summary>
internal readonly record struct Situation
{
    /// <summary>The camera is at the eye or on its way there, from the press until the photograph is taken</summary>
    public bool Aiming { get; init; }

    /// <summary>Photographs cut out what they show</summary>
    public bool Cutting { get; init; }

    /// <summary>Prints in the pocket, the one in the hand among them</summary>
    public int Prints { get; init; }

    public bool PrintRaised { get; init; }

    /// <summary>The raised print has come to rest in front of the eye</summary>
    public bool PrintArrived { get; init; }

    /// <summary>The print in the hand shows its picture, and can be put down</summary>
    public bool Developed { get; init; }

    /// <summary>A print lies where it was put down last and can still be taken back</summary>
    public bool PutDown { get; init; }

    /// <summary>The player has not been far from where they stood when they put it down, so it can still be moved</summary>
    public bool StayedNear { get; init; }

    /// <summary>The print was put down or moved a moment ago</summary>
    public bool JustPut { get; init; }

    /// <summary>What the last photograph cut out can still be put back</summary>
    public bool CutOut { get; init; }

    /// <summary>The photograph cut it out a moment ago</summary>
    public bool JustCut { get; init; }

    public bool AtTheWheel { get; init; }

    /// <summary>The car the player sits in has an engine and a wheel that rolls</summary>
    public bool CarDrives { get; init; }

    public bool CarInReach { get; init; }
    public bool Godmode { get; init; }

    /// <summary>The tuning menu is open, and has the arrow keys and R</summary>
    public bool TuningOpen { get; init; }
}

internal enum ControlGroup : byte
{
    Camera,
    Prints,
    OnFoot,
    AtTheWheel,
    Flying,
    World,
    Game,
}

/// <summary>
/// One thing a key does: the key as it is written on screen, what it does in the words of the
/// full list, when it does that, and how the line of the moment puts it, if it ever stands there
/// </summary>
internal sealed record Control(string Keys, ControlGroup Group, string Does, Func<Situation, bool> Works, Func<Situation, string>? Short = null);

/// <summary>
/// A part of a line of hints: a key with what it does now, or, without a key, a word on why
/// something does not work. One that is <paramref name="Stressed"/> stands out: it says
/// something the player should not overlook.
/// </summary>
internal readonly record struct LinePart(Control? Control, string Keys, string Words, bool Stressed = false)
{
    public bool IsNote => Control == null;
}

/// <summary>
/// The keys of the game, each named once, with the situation in which it works. Everything
/// the game writes about its keys comes from here: the line that says what can be done right
/// now, the list of all keys, and the list in the pause menu. Three lines that stood on screen
/// whatever the player was doing promised a key that did nothing in most situations; a line
/// made of the rows that work cannot.
/// </summary>
internal static class Controls
{
    public static readonly Control Aim = new("LMB", ControlGroup.Camera, "hold to aim, let go to photograph",
        s => !s.PrintRaised, s => !s.Aiming ? "hold to aim" : s.Cutting ? "let go to cut out" : "let go to photograph");

    public static readonly Control Depth = new("Wheel", ControlGroup.Camera, "how deep the next photograph reaches",
        s => !s.PrintRaised, _ => "depth");

    public static readonly Control Mode = new("X", ControlGroup.Camera, "copy what a photograph shows, or cut it out", _ => true);

    public static readonly Control Raise = new("RMB", ControlGroup.Prints, "raise the print in your hand, or lower it",
        s => s.Prints > 0 && !s.Aiming, s => s.PrintRaised ? "lower it" : "raise the print");

    public static readonly Control PutDown = new("LMB", ControlGroup.Prints, "put the raised print down",
        s => s.PrintRaised && s.PrintArrived && s.Developed, _ => "put it down");

    public static readonly Control Turn = new("Q/E", ControlGroup.Prints, "turn the raised print", s => s.PrintRaised, _ => "turn it");

    public static readonly Control Pick = new("1-5, Tab", ControlGroup.Prints, "which print is in your hand", s => s.Prints > 1);

    public static readonly Control Snap = new("F", ControlGroup.Prints, "put prints down straight, or as held", _ => true);

    public static readonly Control Move = new("Arrows", ControlGroup.Prints, "move the print just put down by a block",
        s => s.PutDown && s.StayedNear && !s.TuningOpen, _ => "move it");

    public static readonly Control MoveDeep = new("Shift+Up/Down", ControlGroup.Prints, "move it away and closer",
        s => s.PutDown && s.StayedNear && !s.TuningOpen);

    public static readonly Control TakeBack = new("R", ControlGroup.Prints, "take back the print just put down",
        s => s.PutDown && !s.TuningOpen, _ => "take it back");

    public static readonly Control PutBack = new("R", ControlGroup.Prints, "put back what the last photograph cut out",
        s => s.CutOut && !s.TuningOpen, _ => "put it back");

    public static readonly Control Look = new("Mouse", ControlGroup.OnFoot, "look around", _ => true);

    public static readonly Control Walk = new("WASD", ControlGroup.OnFoot, "walk", s => !s.AtTheWheel && !s.Godmode);

    public static readonly Control Run = new("Shift", ControlGroup.OnFoot, "run", s => !s.AtTheWheel && !s.Godmode);

    public static readonly Control Jump = new("Space", ControlGroup.OnFoot, "jump; held in the air, the jetpack", s => !s.AtTheWheel && !s.Godmode);

    public static readonly Control GetIn = new("E", ControlGroup.OnFoot, "get into the car next to you",
        s => s.CarInReach && !s.PrintRaised && !s.AtTheWheel, _ => "get in");

    public static readonly Control Drive = new("WASD", ControlGroup.AtTheWheel, "drive", s => s.AtTheWheel && s.CarDrives, _ => "drive");

    public static readonly Control Handbrake = new("Space", ControlGroup.AtTheWheel, "handbrake", s => s.AtTheWheel, _ => "handbrake");

    public static readonly Control View = new("C", ControlGroup.AtTheWheel, "look from behind the car or from its roof", s => s.AtTheWheel);

    public static readonly Control GetOut = new("E", ControlGroup.AtTheWheel, "get out", s => s.AtTheWheel && !s.PrintRaised, _ => "get out");

    public static readonly Control Godmode = new("G", ControlGroup.Flying, "fly freely, or walk again", s => !s.AtTheWheel);

    public static readonly Control Fly = new("WASD", ControlGroup.Flying, "fly the way you look", s => s.Godmode && !s.AtTheWheel, _ => "fly");

    public static readonly Control Rise = new("Space", ControlGroup.Flying, "up", s => s.Godmode && !s.AtTheWheel, _ => "up");

    public static readonly Control Sink = new("Ctrl", ControlGroup.Flying, "down", s => s.Godmode && !s.AtTheWheel, _ => "down");

    public static readonly Control Faster = new("Shift", ControlGroup.Flying, "faster", s => s.Godmode && !s.AtTheWheel);

    public static readonly Control Travel = new("T", ControlGroup.World, "somewhere else in the city", _ => true);

    public static readonly Control Night = new("N", ControlGroup.World, "night, or day again", _ => true);

    public static readonly Control Sun = new("Z/U", ControlGroup.World, "turn the sun back and on", _ => true);

    public static readonly Control AllKeys = new("H", ControlGroup.Game, "this list", _ => true, _ => "all keys");

    public static readonly Control Menu = new("ESC", ControlGroup.Game, "menu: games and settings", _ => true);

    public static readonly Control Tuning = new("M", ControlGroup.Game, "tuning", _ => true);

    public static readonly Control Record = new("K", ControlGroup.Game, "record a video", _ => true);

    public static readonly Control Debug = new("F3", ControlGroup.Game, "debug readouts", _ => true);

    /// <summary>Every key, in the order of the full list</summary>
    public static readonly IReadOnlyList<Control> All = new[]
    {
        Aim, Depth, Mode,
        Raise, PutDown, Turn, Pick, Snap, Move, MoveDeep, TakeBack, PutBack,
        Look, Walk, Run, Jump, GetIn,
        Drive, Handbrake, View, GetOut,
        Godmode, Fly, Rise, Sink, Faster,
        Travel, Night, Sun,
        AllKeys, Menu, Tuning, Record, Debug,
    };

    public static string Heading(ControlGroup group) => group switch
    {
        ControlGroup.Camera => "CAMERA",
        ControlGroup.Prints => "PRINTS",
        ControlGroup.OnFoot => "ON FOOT",
        ControlGroup.AtTheWheel => "AT THE WHEEL",
        ControlGroup.Flying => "GODMODE",
        ControlGroup.World => "WORLD",
        _ => "GAME",
    };

    /// <summary>
    /// What can be done right now, the few things a player is most likely to want next: the
    /// keys of whatever the hands are busy with, and when they are free, those of the car,
    /// of flying or of the camera. A row stands on the line only while it works, so the line
    /// never names a key that would do nothing; where a key the player is likely to try does
    /// nothing, a word without a key says why.
    /// </summary>
    public static IReadOnlyList<LinePart> Line(Situation s)
    {
        var parts = new List<LinePart>();

        if (s.PrintRaised)
        {
            // Putting it down comes last: it joins the line a moment after the print is raised, and what stands there stays where it is
            Add(Turn, Raise, PutDown);
            if (s.PrintArrived && !s.Developed) parts.Add(new LinePart(null, "", "still developing", Stressed: true));
        }
        else if (s.Aiming)
        {
            Add(Aim, Depth);
        }
        else
        {
            // What the camera did a moment ago can be changed or undone: that comes first, for as long as its key works
            if (s.JustPut && TakeBack.Works(s)) Add(Move, TakeBack);
            else if (s.JustCut && PutBack.Works(s)) Add(PutBack, Raise);

            if (parts.Count > 0) return parts;

            if (s.AtTheWheel)
            {
                if (!s.CarDrives) parts.Add(new LinePart(null, "", "this car will not drive", Stressed: true));
                Add(Drive, Handbrake, GetOut, AllKeys);
            }
            else if (s.Godmode)
            {
                Add(Fly, Rise, Sink, AllKeys);
            }
            else
            {
                Add(Aim, Raise, AllKeys);
            }
        }

        return parts;

        void Add(params Control[] controls)
        {
            foreach (Control control in controls)
                if (control.Works(s))
                    parts.Add(new LinePart(control, control.Keys, control.Short!(s)));
        }
    }

    /// <summary>The line as one text, its parts apart as the hints of this game always were</summary>
    public static string Text(IReadOnlyList<LinePart> parts)
        => string.Join(" | ", parts.Select(part => part.IsNote ? part.Words : $"{part.Keys} {part.Words}"));

    /// <summary>
    /// What the camera is set to, each with the key that changes it: these three are in force
    /// whatever the player does, and nothing else on screen says so. Cutting out stands out,
    /// because a photograph then takes from the world what it shows.
    /// </summary>
    public static IReadOnlyList<LinePart> State(bool cutting, float depth, bool snapping) => new[]
    {
        new LinePart(Mode, Mode.Keys, cutting ? "cutting out" : "copying", Stressed: cutting),
        new LinePart(Depth, Depth.Keys, $"depth {depth:0} m"),
        new LinePart(Snap, Snap.Keys, snapping ? "snapping" : "as held"),
    };

    /// <summary>
    /// The list for the pause menu, which has room for a dozen short lines: where the full
    /// list is, and the keys of the camera and the prints, which are the game
    /// </summary>
    public static IReadOnlyList<string> ForMenu()
    {
        var lines = new List<string> { $"{AllKeys.Keys} while playing: all keys, and which of them work right now" };

        foreach (Control control in All)
            if (control.Group is ControlGroup.Camera or ControlGroup.Prints)
                lines.Add($"{control.Keys}: {control.Does}");

        return lines;
    }
}
