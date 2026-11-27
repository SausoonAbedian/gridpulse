namespace GridPulse.Processing.Storage;

/// <summary>Short trace span names for SQL commands: "INSERT readings", "SELECT", ...</summary>
public static class SqlSpanName
{
    public static string From(string? commandText)
    {
        if (string.IsNullOrWhiteSpace(commandText))
        {
            return "postgresql";
        }

        var tokens = commandText.Split((char[]?)null, 4, StringSplitOptions.RemoveEmptyEntries);
        var verb = tokens[0].ToUpperInvariant();

        // INSERT INTO <table> ...  /  DELETE FROM <table> ...
        if (verb is "INSERT" or "DELETE" && tokens.Length >= 3)
        {
            return $"{verb} {tokens[2]}";
        }

        // UPDATE <table> ...
        if (verb == "UPDATE" && tokens.Length >= 2)
        {
            return $"{verb} {tokens[1]}";
        }

        return verb;
    }
}
