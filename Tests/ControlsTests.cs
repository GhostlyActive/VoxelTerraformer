using System.Reflection;
using Games.InstantCamera;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// What the screen says about the keys. The line of the moment is made of the keys that work
/// in the situation the player is in, and of nothing else: it leads from the first photograph
/// to the print that is put down and taken back, and it never names a key that would do
/// nothing. The list of all keys and the pause menu's list read from the same table.
/// </summary>
public class ControlsTests
{
    private static string Line(Situation situation) => Controls.Text(Controls.Line(situation));

    private static readonly Situation WithPrints = new() { Prints = 2 };

    /// <summary>Every situation the values can describe, also those the game never gets into</summary>
    private static IEnumerable<Situation> Every()
    {
        for (int bits = 0; bits < 1 << 15; bits++)
        {
            bool Bit(int at) => (bits >> at & 1) != 0;

            foreach (int prints in new[] { 0, 1, 2, 5 })
                yield return new Situation
                {
                    Aiming = Bit(0), Cutting = Bit(1), PrintRaised = Bit(2), PrintArrived = Bit(3), Developed = Bit(4),
                    PutDown = Bit(5), StayedNear = Bit(6), JustPut = Bit(7), CutOut = Bit(8), JustCut = Bit(9),
                    AtTheWheel = Bit(10), CarDrives = Bit(11), CarInReach = Bit(12), Godmode = Bit(13), TuningOpen = Bit(14),
                    Prints = prints,
                };
        }
    }

    // --- The line of the moment ---

    [Fact]
    public void WithAnEmptyPocketTheLineLeadsToTheFirstPhotograph()
    {
        Assert.Equal("LMB hold to aim | H all keys", Line(new Situation()));
    }

    [Fact]
    public void WithAPrintInThePocketItCanBeRaised()
    {
        Assert.Equal("LMB hold to aim | RMB raise the print | H all keys", Line(WithPrints));
    }

    [Fact]
    public void WithTheCameraAtTheEyeTheLineIsAboutTheShot()
    {
        Assert.Equal("LMB let go to photograph | Wheel depth", Line(WithPrints with { Aiming = true }));
        Assert.Equal("LMB let go to cut out | Wheel depth", Line(new Situation { Aiming = true, Cutting = true }));

        // Whatever else is going on: at the wheel, in godmode, with something just put down
        Assert.Equal("LMB let go to photograph | Wheel depth",
            Line(WithPrints with { Aiming = true, AtTheWheel = true, CarDrives = true, Godmode = true, PutDown = true, JustPut = true, StayedNear = true }));
    }

    [Fact]
    public void ARaisedPrintIsPutDownOnceItHasArrivedAndIsDeveloped()
    {
        Situation raised = WithPrints with { PrintRaised = true };

        // What is on the line when the print is raised stays in its place when the rest joins it
        Assert.Equal("Q/E turn it | RMB lower it", Line(raised));
        Assert.Equal("Q/E turn it | RMB lower it | still developing", Line(raised with { PrintArrived = true }));
        Assert.Equal("Q/E turn it | RMB lower it | LMB put it down", Line(raised with { PrintArrived = true, Developed = true }));

        // The word on why LMB does nothing yet is the only part without a key, and it stands out
        LinePart note = Controls.Line(raised with { PrintArrived = true })[^1];
        Assert.True(note.IsNote);
        Assert.True(note.Stressed);
    }

    [Fact]
    public void WhatWasJustPutDownCanBeMovedAndTakenBack()
    {
        Situation put = WithPrints with { PutDown = true, JustPut = true, StayedNear = true };

        Assert.Equal("Arrows move it | R take it back", Line(put));

        // Gone too far from where it was put down, it can only be taken back
        Assert.Equal("R take it back", Line(put with { StayedNear = false }));

        // A while later the line is the camera's again, though R still works
        Assert.Equal("LMB hold to aim | RMB raise the print | H all keys", Line(put with { JustPut = false }));
        Assert.True(Controls.TakeBack.Works(put with { JustPut = false }));
    }

    [Fact]
    public void WhatWasJustCutOutCanBePutBack()
    {
        Situation cut = WithPrints with { CutOut = true, JustCut = true };

        Assert.Equal("R put it back | RMB raise the print", Line(cut));
        Assert.Equal("LMB hold to aim | RMB raise the print | H all keys", Line(cut with { JustCut = false }));
    }

    [Fact]
    public void WhileTheTuningMenuHasTheArrowsAndRTheLineDoesNotOfferThem()
    {
        Situation put = WithPrints with { PutDown = true, JustPut = true, StayedNear = true, TuningOpen = true };
        Situation cut = WithPrints with { CutOut = true, JustCut = true, TuningOpen = true };

        Assert.Equal("LMB hold to aim | RMB raise the print | H all keys", Line(put));
        Assert.Equal("LMB hold to aim | RMB raise the print | H all keys", Line(cut));
        Assert.False(Controls.Move.Works(put));
        Assert.False(Controls.TakeBack.Works(put));
        Assert.False(Controls.PutBack.Works(cut));
    }

    [Fact]
    public void AtTheWheelTheLineIsTheCars()
    {
        Situation driving = WithPrints with { AtTheWheel = true, CarDrives = true };

        Assert.Equal("WASD drive | Space handbrake | E get out | H all keys", Line(driving));
        Assert.Equal("this car will not drive | Space handbrake | E get out | H all keys", Line(driving with { CarDrives = false }));

        // Godmode does nothing for whoever sits in a car
        Assert.Equal("WASD drive | Space handbrake | E get out | H all keys", Line(driving with { Godmode = true }));
        Assert.False(Controls.Fly.Works(driving with { Godmode = true }));
        Assert.False(Controls.Godmode.Works(driving));
    }

    [Fact]
    public void InGodmodeTheLineIsTheKeysThatFly()
    {
        Assert.Equal("WASD fly | Space up | Ctrl down | H all keys", Line(WithPrints with { Godmode = true }));
        Assert.False(Controls.Jump.Works(new Situation { Godmode = true }));
        Assert.False(Controls.Walk.Works(new Situation { Godmode = true }));
    }

    [Fact]
    public void TheLineNeverNamesAKeyThatWouldDoNothing()
    {
        int seen = 0;

        foreach (Situation situation in Every())
        {
            IReadOnlyList<LinePart> parts = Controls.Line(situation);
            seen++;

            Assert.True(parts.Count is >= 1 and <= 5, $"{parts.Count} parts in {situation}");
            Assert.True(parts.Count(part => part.IsNote) <= 1, $"more than one word without a key in {situation}");

            foreach (LinePart part in parts)
            {
                if (part.IsNote) continue;

                Assert.True(part.Control!.Works(situation), $"'{part.Keys} {part.Words}' is on the line, and does nothing, in {situation}");
                Assert.Equal(part.Control.Keys, part.Keys);
            }

            // No key twice: a line that says LMB does two things says nothing
            Assert.Equal(parts.Count(part => !part.IsNote), parts.Where(part => !part.IsNote).Select(part => part.Keys).Distinct().Count());

            // Short enough for one line beside the tuning menu, at eleven pixels a letter
            Assert.True(Controls.Text(parts).Length <= 70, $"'{Controls.Text(parts)}' is too long");
        }

        Assert.Equal(4 << 15, seen);
    }

    [Fact]
    public void WithAPrintRaisedTheCarKeyIsThePrints()
    {
        Situation beside = WithPrints with { CarInReach = true };

        Assert.True(Controls.GetIn.Works(beside));
        Assert.Equal("get in", Controls.GetIn.Short!(beside));
        Assert.False(Controls.GetIn.Works(beside with { PrintRaised = true }));
        Assert.False(Controls.GetIn.Works(WithPrints));

        Assert.True(Controls.GetOut.Works(WithPrints with { AtTheWheel = true }));
        Assert.False(Controls.GetOut.Works(WithPrints with { AtTheWheel = true, PrintRaised = true }));
    }

    [Fact]
    public void WhatTheHandsCanDoDependsOnWhatTheyHold()
    {
        // No print, nothing to raise or to pick; one print, nothing to pick
        Assert.False(Controls.Raise.Works(new Situation()));
        Assert.False(Controls.Pick.Works(new Situation { Prints = 1 }));
        Assert.True(Controls.Pick.Works(WithPrints));

        // The camera is busy: the print stays where it is
        Assert.False(Controls.Raise.Works(WithPrints with { Aiming = true }));

        // A raised print has the left button and the wheel does nothing
        Situation raised = WithPrints with { PrintRaised = true, PrintArrived = true, Developed = true };
        Assert.False(Controls.Aim.Works(raised));
        Assert.False(Controls.Depth.Works(raised));
        Assert.True(Controls.PutDown.Works(raised));
        Assert.False(Controls.PutDown.Works(raised with { Developed = false }));
        Assert.False(Controls.PutDown.Works(raised with { PrintArrived = false }));
    }

    [Fact]
    public void EveryKeyWorksInTheSituationsItBelongsToAndInNoOther()
    {
        Situation put = WithPrints with { PutDown = true, JustPut = true, StayedNear = true };

        // On foot with an empty pocket and with prints, aiming, a print raised and ready, a print
        // just put down, at the wheel, in godmode, next to a car, after a cut, a print put down
        // with the tuning menu open, and in godmode at the wheel
        Situation[] situations =
        {
            new(),
            WithPrints,
            WithPrints with { Aiming = true },
            WithPrints with { PrintRaised = true, PrintArrived = true, Developed = true },
            put,
            WithPrints with { AtTheWheel = true, CarDrives = true },
            WithPrints with { Godmode = true },
            WithPrints with { CarInReach = true },
            WithPrints with { CutOut = true, JustCut = true },
            put with { TuningOpen = true },
            WithPrints with { AtTheWheel = true, CarDrives = true, Godmode = true },
        };

        var works = new Dictionary<Control, string>
        {
            [Controls.Aim] = "11101111111",
            [Controls.Depth] = "11101111111",
            [Controls.Mode] = "11111111111",
            [Controls.Raise] = "01011111111",
            [Controls.PutDown] = "00010000000",
            [Controls.Turn] = "00010000000",
            [Controls.Pick] = "01111111111",
            [Controls.Snap] = "11111111111",
            [Controls.Move] = "00001000000",
            [Controls.MoveDeep] = "00001000000",
            [Controls.TakeBack] = "00001000000",
            [Controls.PutBack] = "00000000100",
            [Controls.Look] = "11111111111",
            [Controls.Walk] = "11111001110",
            [Controls.Run] = "11111001110",
            [Controls.Jump] = "11111001110",
            [Controls.GetIn] = "00000001000",
            [Controls.Drive] = "00000100001",
            [Controls.Handbrake] = "00000100001",
            [Controls.View] = "00000100001",
            [Controls.GetOut] = "00000100001",
            [Controls.Godmode] = "11111011110",
            [Controls.Fly] = "00000010000",
            [Controls.Rise] = "00000010000",
            [Controls.Sink] = "00000010000",
            [Controls.Faster] = "00000010000",
            [Controls.Travel] = "11111111111",
            [Controls.Night] = "11111111111",
            [Controls.Sun] = "11111111111",
            [Controls.AllKeys] = "11111111111",
            [Controls.Menu] = "11111111111",
            [Controls.Tuning] = "11111111111",
            [Controls.Record] = "11111111111",
            [Controls.Debug] = "11111111111",
        };

        Assert.Equal(Controls.All.Count, works.Count);

        foreach (Control control in Controls.All)
            Assert.True(works[control] == string.Concat(situations.Select(situation => control.Works(situation) ? '1' : '0')),
                $"{control.Keys} ({control.Does}) works in {string.Concat(situations.Select(situation => control.Works(situation) ? '1' : '0'))}, not in {works[control]}");
    }

    // --- The camera's settings ---

    [Fact]
    public void TheSettingsOfTheCameraStandBesideThePocketWithTheirKeys()
    {
        Assert.Equal("X copying | Wheel depth 40 m | F snapping", Controls.Text(Controls.State(cutting: false, depth: 40f, snapping: true)));
        Assert.Equal("X cutting out | Wheel depth 1000 m | F as held", Controls.Text(Controls.State(cutting: true, depth: 1000f, snapping: false)));

        // Cutting out takes from the world: that one stands out
        Assert.True(Controls.State(cutting: true, depth: 40f, snapping: true)[0].Stressed);
        Assert.DoesNotContain(Controls.State(cutting: false, depth: 40f, snapping: false), part => part.Stressed);
    }

    // --- The lists ---

    [Fact]
    public void EveryKeyIsInTheListOfAllKeysOnce()
    {
        Control[] declared = typeof(Controls).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(Control))
            .Select(field => (Control)field.GetValue(null)!)
            .ToArray();

        Assert.Equal(declared.Length, Controls.All.Count);
        Assert.All(declared, control => Assert.Single(Controls.All, listed => ReferenceEquals(listed, control)));

        // Group by group, as the list is drawn
        Assert.Equal(Controls.All.Select(control => control.Group), Controls.All.Select(control => control.Group).OrderBy(group => group));
    }

    [Fact]
    public void EveryKeyIsWrittenTheWayTheGameWritesItsHints()
    {
        foreach (Control control in Controls.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(control.Keys));
            Assert.False(string.IsNullOrWhiteSpace(control.Does));
            Assert.True(char.IsLower(control.Does[0]), $"'{control.Does}' begins with a capital");
            Assert.False(control.Does.EndsWith('.'), $"'{control.Does}' ends with a full stop");

            // One row of the list, in a column 350 pixels wide at eight to a letter
            Assert.True(control.Does.Length <= 43, $"'{control.Does}' is too long for the list");
            Assert.True(control.Keys.Length <= 13, $"'{control.Keys}' is too wide for the column of keys");
        }
    }

    [Fact]
    public void ThePauseMenuNamesTheListAndTheKeysOfTheCameraAndThePrints()
    {
        IReadOnlyList<string> lines = Controls.ForMenu();

        Assert.StartsWith("H while playing", lines[0]);
        Assert.Contains("LMB: hold to aim, let go to photograph", lines);
        Assert.Contains("R: put back what the last photograph cut out", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("WASD"));

        // The menu has room for a dozen lines of some sixty letters
        Assert.InRange(lines.Count, 2, 13);
        Assert.All(lines, line => Assert.True(line.Length <= 62, $"'{line}' is too long for the pause menu"));
    }

    [Fact]
    public void EveryGroupHasAHeadingOfItsOwn()
    {
        ControlGroup[] groups = Enum.GetValues<ControlGroup>();

        Assert.Equal(groups.Length, groups.Select(Controls.Heading).Distinct().Count());
        Assert.All(groups, group => Assert.Contains(Controls.All, control => control.Group == group));
    }
}
