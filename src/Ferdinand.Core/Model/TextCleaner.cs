using System.Text;
using System.Xml;

namespace Ferdinand.Core.Model;

/// <summary>
/// Bereinigt Texteingaben von Steuerzeichen, die im XML (ZUGFeRD) nicht zulässig sind – z. B. aus Word kopierte
/// Zeilenumbrüche (U+000B). Tab → Leerzeichen, U+000B/U+000C → Zeilenumbruch, übrige ungültige Zeichen entfallen.
/// Zeilenumbrüche (\r, \n) bleiben unverändert.
/// </summary>
public static class TextCleaner
{
    public static string? Clean(string? text)
    {
        if (string.IsNullOrEmpty(text) || !NeedsCleaning(text)) return text;

        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\t') sb.Append(' ');
            else if (c is '\v' or '\f') sb.Append('\n');
            else if (char.IsHighSurrogate(c) && i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], c))
            {
                sb.Append(c).Append(text[i + 1]);
                i++;
            }
            else if (XmlConvert.IsXmlChar(c)) sb.Append(c);
            // sonst: ungültiges Zeichen (Steuerzeichen, einzelnes Surrogat, U+FFFE/U+FFFF) entfällt
        }
        return sb.ToString();
    }

    private static bool NeedsCleaning(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\t') return true;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], c)) { i++; continue; }
            if (!XmlConvert.IsXmlChar(c)) return true;
        }
        return false;
    }
}
