using System.Text;

namespace Shantiri.Assets.Database;

/// <summary>
/// Element XML odczytany tak jak w grze. Zwykły czytnik z .NET odrzuca pliki, które gra przyjmuje, na przykład
/// ze śmieciami przed pierwszym znacznikiem albo z inną nazwą zamknięcia.
/// </summary>
// H5-Render: docs/pseudocode/xdb.md, sekcje 1 i 2, VA 00B83F30, 00B83E50, 00B83D30, 00B83AE0.
internal sealed class XmlNode
{
    // Gra nie ma granicy. Tu chroni program przed plikiem, który przepełniłby stos.
    private const int MaxDepth = 256;

    private List<XmlNode>? _children;

    public string Name { get; private set; } = "";

    /// <summary>Ostatni kawałek tekstu, jeszcze z encjami.</summary>
    public string Text { get; private set; } = "";
    public string? Href { get; private set; }
    public string? Id { get; private set; }
    /// <summary>Miejsce elementu w tekście: od znaku &lt; do znaku za zamknięciem.</summary>
    public (int Start, int End) Span { get; private set; }

    /// <summary>Początek znacznika zamykającego albo -1, gdy element jest zapisany jednym znacznikiem.</summary>
    public int CloseStart { get; private set; } = -1;

    /// <summary>Początek wartości atrybutu href w tekście.</summary>
    public int HrefStart { get; private set; }

    public IReadOnlyList<XmlNode> Children => _children ?? (IReadOnlyList<XmlNode>)[];

    /// <summary>Korzeń dokumentu. Dla pustego pliku ma pustą nazwę.</summary>
    public static XmlNode Parse(string text)
    {
        var root = new XmlNode();
        var reader = new Reader(text);
        reader.SkipTo('<');
        if (reader.Current == '?')
            reader.SkipTo('<'); // tylko jeden prolog
        reader.ReadElement(root, 0);
        return root;
    }

    // VA 00B623C0. Zapis &#xHH; gra zamienia na dwa bajty. W danych gry go nie ma, więc zostaje bez zmian.
    public static string Decode(string text) => !text.Contains('&') ? text
        : new StringBuilder(text).Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&apos;", "'")
            .Replace("&amp;", "&").ToString();

    private struct Reader(string text)
    {
        private int _at;

        /// <summary>Znak pod kursorem albo zero na końcu pliku.</summary>
        public readonly char Current => _at < text.Length ? text[_at] : '\0';
        private readonly bool AtEnd => _at >= text.Length;

        public void SkipTo(char last)
        {
            var found = AtEnd ? -1 : text.IndexOf(last, _at);
            _at = found < 0 ? text.Length : found + 1;
        }

        // Kursor stoi za znakiem <.
        public void ReadElement(XmlNode node, int depth)
        {
            if (depth > MaxDepth)
                throw new InvalidDataException("Plik XDB ma zbyt wiele zagnieżdżonych poziomów.");
            SkipMarkup();
            var start = _at - 1;
            SkipSpaces();
            node.Name = ReadName();
            ReadAttributes(node);
            var isClosed = Current == '/';
            _at += isClosed ? 2 : 1;
            if (!isClosed)
                ReadContent(node, depth);
            node.Span = (start, Math.Min(_at, text.Length));
        }

        private void ReadContent(XmlNode node, int depth)
        {
            for (SkipSpaces(); !AtEnd; SkipSpaces())
            {
                if (Current != '<')
                {
                    var start = _at;
                    var end = text.IndexOf('<', _at);
                    _at = end < 0 ? text.Length : end;
                    node.Text = text[start.._at];
                    continue;
                }
                _at++;
                if (Current == '/')
                {
                    node.CloseStart = _at - 1;
                    SkipTo('>'); // nazwa zamknięcia nie jest sprawdzana
                    return;
                }
                if (Current == '!')
                {
                    SkipMarkup();
                    _at--; // z powrotem na znak <
                    continue;
                }
                var child = new XmlNode();
                (node._children ??= []).Add(child);
                ReadElement(child, depth + 1);
            }
        }

        private void ReadAttributes(XmlNode node)
        {
            while (true)
            {
                SkipSpaces();
                if (AtEnd || Current is '>' or '/')
                    return;
                var name = ReadName();
                SkipSpaces();
                if (Current != '=')
                    return;
                _at++;
                SkipSpaces();
                if (Current != '"') // apostrofów gra nie przyjmuje
                    return;
                var start = ++_at;
                SkipTo('"');
                var value = text[start..Math.Max(start, _at - 1)];
                if (name == "href")
                    (node.Href, node.HrefStart) = (value, start);
                else if (name == "id")
                    node.Id = value;
            }
        }

        // Komentarz i każdy inny zapis <!...>. Gra zawsze szuka końca -->.
        private void SkipMarkup()
        {
            while (Current == '!')
            {
                var end = text.IndexOf("-->", _at, StringComparison.Ordinal);
                _at = end < 0 ? text.Length : end + 3;
                SkipSpaces();
                _at++;
            }
        }

        private string ReadName()
        {
            var start = _at;
            while (!AtEnd && !IsSpace(Current) && Current is not ('>' or '/' or '=' or '<'))
                _at++;
            return text[start.._at];
        }

        private void SkipSpaces()
        {
            while (!AtEnd && IsSpace(Current))
                _at++;
        }

        private static bool IsSpace(char c) => c is ' ' or (>= '\t' and <= '\r');
    }
}
