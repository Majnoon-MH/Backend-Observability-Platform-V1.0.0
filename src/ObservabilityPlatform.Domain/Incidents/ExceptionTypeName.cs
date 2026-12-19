using System.Text;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Domain.Incidents;

/// <summary>Normalizes reported exception type names for the incident fingerprint (ARCHITECTURE section 7.2).</summary>
public static class ExceptionTypeName
{
    public const int MaxLength = 256;

    /// <summary>
    /// Removes what varies without changing the failure: assembly qualification (<c>, Assembly, Version=…</c>),
    /// generic arity (<c>List`1</c> → <c>List</c>), generic arguments (<c>[[…]]</c>, <c>&lt;…&gt;</c>) and whitespace.
    /// The result is at most <see cref="MaxLength"/> characters and may be empty.
    /// </summary>
    public static string Normalize(string type)
    {
        ArgumentNullException.ThrowIfNull(type);

        var builder = new StringBuilder(type.Length);
        var depth = 0;
        for (var index = 0; index < type.Length; index++)
        {
            var character = type[index];
            if (character is '[' or '<')
            {
                depth++;
            }
            else if (character is ']' or '>')
            {
                depth = Math.Max(0, depth - 1);
            }
            else if (depth == 0)
            {
                if (character == ',')
                {
                    break;
                }

                if (character == '`')
                {
                    while (index + 1 < type.Length && char.IsAsciiDigit(type[index + 1]))
                    {
                        index++;
                    }
                }
                else if (!char.IsWhiteSpace(character) && character != '|')
                {
                    builder.Append(character);
                }
            }
        }

        var normalized = builder.ToString().Trim('.');
        return normalized.Length > MaxLength ? TextRules.Cut(normalized, MaxLength).TrimEnd('.') : normalized;
    }

    /// <summary>The type name without its namespace, for titles: <c>Npgsql.PostgresException</c> → <c>PostgresException</c>.</summary>
    public static string ShortName(string normalizedType)
    {
        ArgumentNullException.ThrowIfNull(normalizedType);
        var lastDot = normalizedType.LastIndexOf('.');
        return lastDot < 0 ? normalizedType : normalizedType[(lastDot + 1)..];
    }
}
