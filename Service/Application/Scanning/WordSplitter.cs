using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace PdfMasterIndex.Service.Application.Scanning;

public static class WordSplitter
{
    public static void SplitWords(IEnumerable<Page> pages, WordHandler wordHandler)
    {
        SplitWords(pages.Select(page => (page.Number, ContentOrderTextExtractor.GetText(page))), wordHandler);
    }

    public static void SplitWords(IEnumerable<(int Page, string Text)> pages, WordHandler wordHandler)
    {
        var prefix = "";
        uint positionInDocument = 0;
        uint wordPositionInDocument = 0;
        uint wordPositionInPage = 0;
        var wordPage = 0;
        var wordLine = 0;

        foreach (var page in pages)
        {
            var text = page.Text.ToLowerInvariant().AsSpan();
            uint positionInPage = 0;
            var line = 1;
            var i = 0;
            while (i < text.Length)
            {
                if (!char.IsLetter(text[i]))
                {
                    if (text[i] == '\r')
                    {
                        line++;
                        if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                    }
                    else if (text[i] == '\n') line++;
                    i++;
                    continue;
                }

                if (prefix.Length == 0)
                {
                    wordPage = page.Page;
                    wordLine = line;
                    wordPositionInPage = positionInPage++;
                    wordPositionInDocument = positionInDocument++;
                }

                var start = i;
                while (i < text.Length && char.IsLetter(text[i])) i++;
                if (i < text.Length && text[i] == '-' && (i == text.Length - 1 || FollowedByNewLine(text, i)))
                {
                    prefix += text[start..i].ToString();
                    i++;
                    continue;
                }

                if (prefix.Length == 0)
                {
                    wordHandler(text[start..i], wordPage, wordLine, wordPositionInPage, wordPositionInDocument);
                }
                else
                {
                    var word = prefix + text[start..i].ToString();
                    wordHandler(word.AsSpan(), wordPage, wordLine, wordPositionInPage, wordPositionInDocument);
                    prefix = "";
                }
            }
        }

        if (prefix.Length > 0)
            wordHandler(prefix.AsSpan(), wordPage, wordLine, wordPositionInPage, wordPositionInDocument);
    }

    /// <summary>
    /// Returns true if the character at the given index is followed by a CRLF, LF, or CR line break.
    /// </summary>
    private static bool FollowedByNewLine(ReadOnlySpan<char> text, int index)
    {
        // Skip current character
        index++;

        // Skip potential spaces after hyphen before newline
        while (index < text.Length && text[index] == ' ')
        {
            index++;
        }

        if (index >= text.Length)
        {
            return false;
        }

        // Check for \r\n, \n, or \r
        if (text[index] == '\n' || text[index] == '\r')
        {
            return true;
        }

        return false;
    }

    public delegate void WordHandler(ReadOnlySpan<char> word, int page, int line, uint positionInPage, uint positionInDocument);
}