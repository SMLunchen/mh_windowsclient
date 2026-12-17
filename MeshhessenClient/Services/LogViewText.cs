namespace MeshhessenClient.Services;

/// <summary>Text handling for the log view of the Debug tab.</summary>
public static class LogViewText
{
    /// <summary>Returns <paramref name="text"/> without its oldest lines so that about
    /// <paramref name="keepLines"/> remain. <paramref name="lineCount"/> is what the caller counted; a log
    /// line that spans several lines (a stack trace) counts as one there, so the cut follows line breaks
    /// and never splits a line.</summary>
    public static string KeepLastLines(string text, int lineCount, int keepLines)
    {
        if (string.IsNullOrEmpty(text) || lineCount <= keepLines) return text;
        int drop = lineCount - keepLines;
        int index = 0;
        for (int i = 0; i < drop; i++)
        {
            int next = text.IndexOf('\n', index);
            if (next < 0) return string.Empty;   // fewer line breaks than counted lines: nothing worth keeping
            index = next + 1;
        }
        return text.Substring(index);
    }
}
