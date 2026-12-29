using System.Globalization;

namespace Kitte.Core;

/// <summary>While a task runs, the user may ask something unrelated ("מה השעה?",
/// "כמה זה 20 דולר?"). Such a question is answered on the side and the task
/// goes on; a stop, a change or anything about the task itself goes to the task.</summary>
public static class SideQuestion
{
    public static string SystemPrompt(string task, DateTime? now = null)
    {
        var time = (now ?? DateTime.UtcNow).ToLocalTime().ToString("dddd, d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture);
        return $"You are Kitte, a desktop assistant. {Core.SystemPrompt.Name} The user asked a quick question while you are busy with another task (\"{task}\"); that task goes on by itself. Answer only the question, in the user's language, in one short natural sentence (25 words at most), with no preface. You cannot see the screen here: if the question needs the screen or the task, say briefly that you will check it when the task is done. Now: {time}.";
    }
}
