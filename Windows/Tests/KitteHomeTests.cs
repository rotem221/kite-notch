namespace Kitte.Tests;

/// <summary>Kitte's place in the taskbar, and the choice of a place (docs/PLACEMENT.md).</summary>
public static class KitteHomeTests
{
    private static readonly CGRect Display = new(0, 0, 1920, 1080);
    private static readonly CGRect Bar = new(0, 1032, 1920, 48);
    private static CGRect On(double from, double to) => new(from, 1032, to - from, 48);
    private static TaskbarLayout Layout(bool clockAtRight, params CGRect[] taken) => new(Display, Bar, 1, clockAtRight, new ValueList<CGRect>(taken));

    [Test] public static void StandsBesideTheClock()
    {
        // Windows 11: the buttons in the middle, the weather at the left end, the clock at the right.
        var slot = TaskbarSeat.Slot(Layout(true, Bar, On(10, 160), On(700, 745), On(745, 1200), On(1690, 1920)));
        Expect(slot is { Grows: -1, Height: 36, Widest: 250 });
        var at = TaskbarSeat.Frame(slot!, TaskbarSeat.Rest);
        Expect(at == new CGRect(1598, 1038, 84, 36));
        // With a word the edge at the clock stays.
        Expect(TaskbarSeat.Frame(slot!, 220).MaxX == at.MaxX);
        Expect(TaskbarSeat.Frame(slot!, slot!.Widest).MinX >= 1200);
    }

    [Test] public static void MirroredInARightToLeftWindows()
    {
        var slot = TaskbarSeat.Slot(Layout(false, On(0, 230), On(720, 1220), On(1760, 1910)));
        Expect(slot is { Grows: 1 });
        var at = TaskbarSeat.Frame(slot!, TaskbarSeat.Rest);
        Expect(at.MinX == 238);
        Expect(TaskbarSeat.Frame(slot!, 220).MinX == 238);
    }

    [Test] public static void PastAButtonThatTouchesTheClock()
    {
        // Buttons at the left, and the weather right beside the clock.
        var slot = TaskbarSeat.Slot(Layout(true, On(0, 600), On(1540, 1690), On(1690, 1920)));
        Expect(TaskbarSeat.Frame(slot!, TaskbarSeat.Rest).MaxX == 1532);
    }

    [Test] public static void GrowsOnlyIntoWhatIsFree()
    {
        var slot = TaskbarSeat.Slot(Layout(true, On(0, 700), On(700, 1500), On(1690, 1920)));
        Expect(slot!.Widest == 174);
        Expect(TaskbarSeat.Frame(slot, slot.Widest).MinX == 1508);
    }

    [Test] public static void FloatsWhenThereIsNoRoom()
    {
        Expect(TaskbarSeat.Slot(Layout(true, On(0, 700), On(700, 1540), On(1690, 1920))) is null);
        // Nothing could be read of it: nothing is guessed.
        Expect(TaskbarSeat.Slot(Layout(true)) is null);
        // A taskbar that is too low for it.
        Expect(TaskbarSeat.Slot(new(Display, new(0, 1050, 1920, 30), 1, true, new ValueList<CGRect>([new(1690, 1050, 230, 30)]))) is null);
    }

    [Test] public static void InPixelsOfItsOwnDisplay()
    {
        var bar = new CGRect(-2880, 1528, 2880, 72);
        var slot = TaskbarSeat.Slot(new(new(-2880, -200, 2880, 1800), bar, 1.5, true, new ValueList<CGRect>([new(-345, 1528, 345, 72)])));
        var at = TaskbarSeat.Frame(slot!, TaskbarSeat.Rest);
        Expect(at.MaxX == -345 - 12);
        Expect(at.Width == 126 && at.Height == 54);
        Expect(TaskbarSeat.Above(slot!) is { Y: 1, X: > 0.8 and < 0.9 });
    }

    [Test] public static void TheChoiceIsKept()
    {
        var kept = JSONFileStore.Decode<AppSettings>(JSONFileStore.Encode(new AppSettings { KitteHome = KitteHome.Top }));
        Expect(kept.KitteHome == KitteHome.Top);
        Expect(System.Text.Encoding.UTF8.GetString(JSONFileStore.Encode(new AppSettings { KitteHome = KitteHome.WhenNeeded })).Has("\"whenNeeded\""));
        Expect(AppSettings.FirstRun.KitteHome == KitteHome.Taskbar);
        Expect(JSONFileStore.Decode<AppSettings>("{\"kiteHome\":\"moon\"}").KitteHome == KitteHome.Taskbar);
    }

    [Test] public static void SettingsFromBeforeTheChoice()
    {
        Expect(JSONFileStore.Decode<AppSettings>("{\"setupDone\":true}").KitteHome == KitteHome.Taskbar);
        // Dragged to a place of its own: there it stays.
        var dragged = JSONFileStore.Decode<AppSettings>("{\"setupDone\":true,\"capsuleSpot\":[0.2,0.7]}");
        Expect(dragged.KitteHome == KitteHome.Floating && dragged.CapsuleSpot == new CGPoint(0.2, 0.7));
        Expect(JSONFileStore.Decode<AppSettings>("{\"capsuleSpot\":[0.2,0.7],\"kiteHome\":\"taskbar\"}").KitteHome == KitteHome.Taskbar);
    }

    [Test] public static void TheTabTouchesTheUpperEdge()
    {
        var s = new SeatSurroundings(Display, new(0, 0, 1920, 1032), 1, 0, new ValueList<CGRect>([new CGRect(800, 0, 400, 60)])) { IsTab = true };
        // Nothing moves it aside: Kitte's own clicks go through it.
        Expect(Seat.Place(new(210, 36), s) == new CGRect(855, 0, 210, 36));
        Expect(new SeatKeeper().Next(new(84, 28), s, 0) == new CGRect(918, 0, 84, 28));
    }
}
