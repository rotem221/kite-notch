using System.Text.RegularExpressions;

namespace Kitte.Core;

/// <summary>How much model a request needs. Short, single-step requests ("תלחץ על
/// שמור", "תחשב 12 כפול 7", "כמה סוללה יש לי") go to a faster model with
/// little thinking; long or consequential work (booking, comparing, forms,
/// mail, several steps) gets the strongest model with more thinking. Chosen
/// from the words that open the conversation (often while the user is still
/// talking), and raised when the full request, or a later one, needs more.</summary>
public enum RequestTier { Quick, Standard, Deep }

/// <param name="ImageEdge">Long edge of the screenshots the model gets.</param>
public sealed record RequestTierChoice(string Model, string Effort, int ImageEdge);

public static class RequestTiers
{
    /// <summary>The model, thinking and image size for this tier. <paramref name="config"/> is the
    /// user's own choice in Settings, used for standard work. Codex, with no model chosen: its default
    /// thinks for 3 seconds before each step. The one it calls best at seeing and using a computer takes
    /// half of that, and does the same work as right (measured).</summary>
    public static RequestTierChoice Choice(this RequestTier tier, ProviderConfig config) => tier switch
    {
        RequestTier.Quick => new(config.QuickModel, "low", 1440),
        // Each step is one model turn: less thinking per step is what makes
        // Kitte fast. Everyday work thinks little; weighty work (money, forms,
        // messages) thinks at the user's own level.
        RequestTier.Standard => new(EverydayModel(config), "low", 1920),
        _ => new(EverydayModel(config), config.Effort.Length == 0 ? "medium" : config.Effort, 1920),
    };

    private static string EverydayModel(ProviderConfig config) =>
        config.Kind == ProviderKind.Codex && config.Model.Length == 0 ? config.QuickModel : config.Model;

    /// <summary>How strong: a conversation only goes up, as more is asked in it.</summary>
    public static int Rank(this RequestTier tier) => tier switch { RequestTier.Quick => 0, RequestTier.Standard => 1, _ => 2 };

    /// <summary>Words that mark work worth the strongest model: money, bookings,
    /// comparing, forms, messages to people, documents, research.</summary>
    internal static readonly ValueList<string> DeepCues =
    [
        "טיסה", "טיסות", "מלון", "מלונות", "צימר", "דירה", "הזמנה", "תזמין", "להזמין", "השוואה", "תשווה", "להשוות",
        "הכי זול", "הכי טוב", "זול ביותר", "המלצה", "תמליץ", "מייל", "אימייל", "הודעה ל", "תשלח", "לשלוח", "תענה",
        "טופס", "תמלא", "למלא", "הרשמה", "תירשם", "מצגת", "גיליון", "אקסל", "טבלה", "דוח", "תסכם", "סיכום", "מחקר",
        "תחקור", "קורות חיים", "חוזה", "ביטוח", "בנק", "קנייה", "תקנה", "לקנות", "תשלום", "חשבונית", "החזר",
        "flight", "hotel", "book", "compare", "cheapest", "email", "send", "reply", "form", "sign up", "spreadsheet",
        "presentation", "report", "summarize", "research", "buy", "order", "invoice", "refund",
    ];
    private static readonly ValueList<string> HebrewDeepCues = DeepCues.Where(c => c[0] > '\x7F').ToValueList();
    private static readonly Regex EnglishDeepCues = new(@"\b(?:" + DeepCues.Where(c => c[0] <= '\x7F').Select(Regex.Escape).Joined("|") + @")\b", RegexOptions.CultureInvariant);

    /// <summary>Drawing well takes the strong model, however short the request.</summary>
    internal static readonly ValueList<string> DrawingCues = ["צייר", "ציור", "איור", "לאייר", "תאייר", "שרטט", "סרטט", "תרשים", "סקיצה", "draw", "sketch", "diagram", "illustrat"];

    /// <summary>Joining words that chain steps ("ואז", "אחר כך").</summary>
    internal static readonly ValueList<string> ChainCues = ["ואז", "אחרי זה", "אחר כך", "ובסוף", "then", "after that"];

    private static readonly Regex Marks = new(@"[\u200E\u200F\u202A-\u202E]", RegexOptions.CultureInvariant);

    extension(RequestTier)
    {
        public static RequestTier Classify(string request)
        {
            var text = Marks.Replace(request.Lower(), "");
            if (HebrewDeepCues.Any(text.Has) || EnglishDeepCues.IsMatch(text)) return RequestTier.Deep;
            var words = text.Words().Length;
            var chains = ChainCues.Sum(c => text.Parts(c).Length - 1);
            if (words > 28 || chains >= 2) return RequestTier.Deep;
            if (words <= 9 && chains == 0 && !DrawingCues.Any(text.Has)) return RequestTier.Quick;
            return RequestTier.Standard;
        }
    }
}
