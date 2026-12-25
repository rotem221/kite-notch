namespace Kitte.Tests;

/// <summary>The drawing tool is general: a smiley is circles and a curved path in the
/// colours asked for, not a special case. The log holds no words. A free place on the screen.</summary>
public sealed class DrawingAndPrivacyTests
{
    private readonly ScreenshotGeometry geo = new(FakeScreen.Display, 1000, 500);

    [Test] public void ASmileyIsBuiltFromGeneralShapes()
    {
        var input = Require(JSONValue.Parse("""
            {"shapes": [
                {"kind": "circle", "region": [400, 150, 600, 350], "color": "black", "fill": "yellow", "width": 6},
                {"kind": "circle", "region": [450, 200, 470, 220], "fill": "black", "color": "black"},
                {"kind": "path", "points": [[440, 280], [470, 305], [500, 312], [530, 305], [560, 280]], "color": "#000000", "width": 8}
            ]}
            """));
        var marks = AgentLoop.Annotations(input, geo);
        Same(marks.Count, 3);
        Expect(marks[0].Kind == AnnotationKind.Circle && marks[0].FillHex == "#FFCC00" && marks[0].ColorHex == "#000000" && marks[0].LineWidth == 6);
        Expect(marks[2].Kind == AnnotationKind.Freehand && marks[2].Points.Count == 5 && marks[2].LineWidth == 8);
        // Screenshot pixels map to global points on the display (x offset 100).
        Same(marks[2].Points[0], new CGPoint(540, 280));
    }

    [Test] public void BadShapesAreDroppedNotCrashing()
    {
        // One point is not a line; an unknown kind; a width and a colour that are not right.
        var input = Require(JSONValue.Parse("""
            {"shapes": [
                {"kind": "path", "points": [[1, 2]]},
                {"kind": "spiral", "region": [0, 0, 10, 10]},
                {"kind": "line", "points": [[0, 0], [10, 10]], "width": 500, "color": "no-such-colour"}
            ]}
            """));
        var marks = AgentLoop.Annotations(input, geo);
        Same(marks.Count, 1);
        Same(marks[0].LineWidth, 30);          // clamped
        Same(marks[0].ColorHex, "#FF2D55");    // unknown colour keeps the default
    }

    // The voice log keeps timings and decisions, never the words (synthetic text only).

    [Test] public void SpokenTextBecomesALength()
    {
        Same(LogPrivacy.Spoken("\u200Fתשלח לדני שאני מאחר", debug: false), "[4 words]");
        Same(LogPrivacy.Spoken("תשלח לדני", debug: true), "תשלח לדני");
    }

    [Test] public void DecisionsKeepTheirKindButNotTheText()
    {
        var logged = LogPrivacy.Described(new AddressVerdict.Addressed("תפתח את המייל של אמא"), debug: false);
        Expect(logged.Has("addressed"), logged);
        Expect(!logged.Has("אמא"), logged);
        // Quote marks in what was said do not let the rest out.
        foreach (var said in new[] { "סיסמה 1234", "הוא אמר \"שלום\" 1234", "\"1234" })
        {
            var step = LogPrivacy.Described(new UtteranceTracker.Step.Complete(said), debug: false);
            Expect(!step.Has("1234") && step.Lower().Has("complete"), step);
        }
    }

    [Test] public void ActionsKeepTheirKindButNotTypedText()
    {
        Same(LogPrivacy.Action("לחיצה (284, 1200)", debug: false), "לחיצה (284, 1200)");
        Expect(!LogPrivacy.Action("הקלדה: שלום דני, מצורף החוזה", debug: false).Has("דני"));
        Expect(!LogPrivacy.Action("הקלדה ״הכתובת שלי״", debug: false).Has("הכתובת"));
    }

    // A free place

    private static readonly CGRect Display = new(0, 0, 1800, 1100);

    [Test] public void AnswerGoesBesideTheWindowInUse()
    {
        var calculator = new CGRect(700, 300, 240, 400);
        var o = FreeSpot.Origin(new(300, 120), Display, [calculator], new(670, 400));
        Expect(!new CGRect(o.X, o.Y, 300, 120).Intersects(calculator));
    }

    [Test] public void FreeSpotStaysWhereItWasAsked() =>
        Same(FreeSpot.Origin(new(300, 100), Display, [new CGRect(1200, 600, 400, 300)], new(100, 100)), new CGPoint(100, 100));

    [Test] public void AMarkSnapsToTheButtonUnderIt()
    {
        var button = new CGRect(500, 500, 60, 40);
        Same(FreeSpot.Snap(new(510, 495, 70, 40), [button], pad: 6), button.InsetBy(-6, -6));
    }

    [Test] public void ABigDrawingDoesNotSnap()
    {
        var face = new CGRect(550, 300, 300, 300);
        Same(FreeSpot.Snap(face, [new CGRect(400, 400, 600, 40)]), face);
    }
}
