namespace Kitte.Tests;

/// <summary>Where the capsule sits, and what it moves aside for (docs/PLACEMENT.md).</summary>
public static class SeatTests
{
    private static readonly CGRect Display = new(0, 0, 1920, 1080);
    private static readonly CGRect Free = new(0, 0, 1920, 1032);
    private static readonly CGSize Size = new(210, 36);
    private static SeatSurroundings Around(params CGRect[] inTheWay) => new(Display, Free, 1, 0, new ValueList<CGRect>(inTheWay));

    [Test] public static void SitsJustAboveTheTaskbarInTheMiddle() =>
        Expect(Seat.Place(Size, Around()) == new CGRect(855, 984, 210, 36));

    [Test] public static void LeavesRoomForATaskbarThatHidesItself()
    {
        var s = new SeatSurroundings(Display, Display, 1, 48, new ValueList<CGRect>([]));
        Expect(Seat.Place(Size, s).MaxY == 1080 - 48 - 12);
    }

    [Test] public static void AnotherDisplayAndScale()
    {
        // At the left of the main one, at 150%, with the taskbar on its left side.
        var s = new SeatSurroundings(new(-2880, -200, 2880, 1800), new(-2784, -200, 2784, 1800), 1.5, 0, new ValueList<CGRect>([]));
        var seat = Seat.Place(new(315, 54), s);
        Expect(seat.MaxY == 1600 - 18);
        Expect(Math.Abs(seat.MidX - (-2784 + 2784 / 2.0)) <= 1);
    }

    [Test] public static void GoesAboveTheLineOfAChat()
    {
        // The field to write in, at the bottom of a chat that fills the screen.
        var field = new CGRect(420, 960, 1300, 56);
        var seat = Seat.Place(Size, Around(field));
        Expect(seat.MidX == 960);
        Expect(seat.MaxY == field.MinY - 12);
    }

    [Test] public static void GoesPastTwoThingsOneAfterAnother()
    {
        var field = new CGRect(420, 960, 1300, 56);
        var volume = new CGRect(864, 900, 192, 48);
        var seat = Seat.Place(Size, Around(field, volume));
        Expect(seat.MaxY == volume.MinY - 12);
        Expect(Seat.Free(seat, Around(field, volume)));
    }

    [Test] public static void BesideWhenUpWouldBeTooHigh()
    {
        // A tall text area that reaches the middle of the screen, on the right half.
        var page = new CGRect(900, 200, 1000, 830);
        var seat = Seat.Place(Size, Around(page));
        Expect(seat.MaxX == page.MinX - 12);
        Expect(seat.MaxY == 1020);
    }

    [Test] public static void StaysHomeWhenThereIsNowhereToGo() =>
        Expect(Seat.Place(Size, Around(new CGRect(0, 0, 1920, 1032))) == Seat.Home(Size, Around()));

    [Test] public static void AWindowOverTheWholeDisplayDoesNotCount()
    {
        Expect(!Seat.Counts(Display, Display));
        Expect(!Seat.Counts(new(10, 10, 0, 40), Display));
        Expect(Seat.Counts(new(864, 972, 192, 48), Display));
    }

    [Test] public static void MovesAtOnceAndGoesBackSlowly()
    {
        var keeper = new SeatKeeper();
        var click = new CGRect(940, 980, 40, 40);
        var home = keeper.Next(Size, Around(), 0);
        var aside = keeper.Next(Size, Around(click), 0.1);
        Expect(aside != home && Seat.Free(aside, Around(click)));
        Expect(keeper.Next(Size, Around(), 0.5) == aside);
        // Something new in the way of home: the wait starts again only if it is in the way of the seat.
        Expect(keeper.Next(Size, Around(), 1.9) == aside);
        Expect(keeper.Next(Size, Around(), 2.0) == home);
    }

    [Test] public static void SitsAtEveryNamedPlace()
    {
        var names = Seat.Named;
        Expect(names.Count == 6 && names[0].Spot == Seat.Usual && names.Select(n => n.Title).Distinct().Count() == 6);
        foreach (var (spot, _) in names)
        {
            var s = Around() with { Spot = spot };
            var seat = Seat.Place(Size, s);
            Expect(seat.MinX == (spot.X == 0 ? 12 : spot.X == 1 ? 1920 - 12 - 210 : 855));
            Expect(seat.MinY == (spot.Y == 0 ? 12 : 984));
            // Dropped there, it is the same place again.
            Expect(Seat.Dropped(seat, s) == spot);
        }
    }

    [Test] public static void StaysWhereItWasDropped()
    {
        foreach (var at in new CGPoint[] { new(300, 250), new(1400, 700), new(700, 520), new(60, 600) })
        {
            var dropped = new CGRect(at, Size);
            var spot = Seat.Dropped(dropped, Around());
            Expect(Seat.IsSpot(spot) && Seat.HangsDown(spot) == dropped.MidY < 516);
            var seat = Seat.Place(Size, Around() with { Spot = spot });
            Expect(Math.Abs(seat.MinX - dropped.MinX) <= 1 && Math.Abs(seat.MinY - dropped.MinY) <= 1);
        }
        // Close to an edge or to the middle it is exactly there.
        Expect(Seat.Dropped(new(18, 975, 210, 36), Around()) == new CGPoint(0, 1));
        Expect(Seat.Dropped(new(866, 20, 210, 36), Around()) == new CGPoint(0.5, 0));
        // Never outside.
        Expect(Seat.Held(new(-500, 2000, 210, 36), Around()) == new CGRect(12, 984, 210, 36));
    }

    [Test] public static void FromTheTopItMovesAsideDownwards()
    {
        var s = Around(new CGRect(600, 0, 700, 80)) with { Spot = new(0.5, 0) };
        var seat = Seat.Place(Size, s);
        Expect(seat.MidX == 960 && seat.MinY == 92);
    }

    [Test] public static void AtASideItGrowsInwards()
    {
        var keeper = new SeatKeeper();
        var s = Around() with { Spot = new(1, 0) };
        var small = keeper.Next(Size, s, 0);
        var big = keeper.Next(new(420, 120), s, 0.1);
        Expect(small.MaxX == 1908 && big.MaxX == 1908 && small.MinY == 12 && big.MinY == 12);
        Expect(keeper.Next(Size, s, 0.2) == small);
    }

    [Test] public static void AChosenPlaceIsKeptAndABrokenOneIsNot()
    {
        var kept = JSONFileStore.Decode<AppSettings>(JSONFileStore.Encode(new AppSettings { CapsuleSpot = new(0.25, 0) }));
        Expect(kept.CapsuleSpot == new CGPoint(0.25, 0));
        Expect(JSONFileStore.Decode<AppSettings>("{\"capsuleSpot\":[7,-1]}").CapsuleSpot == Seat.Usual);
        Expect(JSONFileStore.Decode<AppSettings>("{}").CapsuleSpot == Seat.Usual);
    }

    [Test] public static void CardsKeepClearOfAChosenPlace()
    {
        Expect(ScreenCard.CapsuleRoom(Free, 1, new(0, 0)) == new CGRect(0, 0, 460, 140));
        Expect(ScreenCard.CapsuleRoom(Free, 1, new(1, 1)) == new CGRect(1460, 892, 460, 140));
    }

    [Test] public static void GrowsAroundTheSameMiddle()
    {
        var keeper = new SeatKeeper();
        var small = keeper.Next(Size, Around(), 0);
        var big = keeper.Next(new(420, 120), Around(), 0.1);
        Expect(big.MidX == small.MidX && big.MaxY == small.MaxY);
    }
}
