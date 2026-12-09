using System.Globalization;
using System.Text;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// MSBuild item escaping (<c>%XX</c>, the hex code of the character) as the XAE writes it into <c>Include</c>
/// attributes of a <c>.splcproj</c>: a file '+01-A1.21 (EL1918).sds' is registered as '+01-A1.21 %28EL1918%29.sds'
/// (issue #126). Include paths are unescaped when read and escaped when written.
/// </summary>
internal static class MsBuildEscaping
{
    // The characters MSBuild escapes in item specs.
    private const string Special = "%*?@$();'";

    /// <summary>Decodes every valid <c>%XX</c>; a '%' not followed by two hex digits stays as it is.</summary>
    public static string Unescape(string value)
    {
        if (value.IndexOf('%', StringComparison.Ordinal) < 0) return value;
        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '%' && i + 2 < value.Length
                && int.TryParse(value.AsSpan(i + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code))
            {
                sb.Append((char)code);
                i += 2;
            }
            else
            {
                sb.Append(value[i]);
            }
        }
        return sb.ToString();
    }

    /// <summary>Escapes the characters MSBuild treats specially (<c>%*?@$();'</c>) as <c>%XX</c>.</summary>
    public static string Escape(string value)
    {
        if (value.IndexOfAny(Special.ToCharArray()) < 0) return value;
        var sb = new StringBuilder(value.Length + 8);
        foreach (char c in value)
        {
            if (Special.IndexOf(c, StringComparison.Ordinal) >= 0)
                sb.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            else
                sb.Append(c);
        }
        return sb.ToString();
    }
}
