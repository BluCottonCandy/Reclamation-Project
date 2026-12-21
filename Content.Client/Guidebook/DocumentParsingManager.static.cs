using Robust.Client.UserInterface.RichText;
using Content.Client.Guidebook.RichText;
using Robust.Client.Graphics;
using System.Linq;
using Content.Client._Misfits.Guidebook;
using Pidgin;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;
using static Pidgin.Parser;
using static Pidgin.Parser<char>;
using static Robust.Client.UserInterface.Control;
using static Robust.Client.UserInterface.Controls.BoxContainer;

namespace Content.Client.Guidebook;

public sealed partial class DocumentParsingManager
{
    private static readonly Type[] GuideTags = [
        typeof(BoldItalicTag), typeof(BoldTag), typeof(BulletTag), typeof(ColorTag),
        typeof(HeadingTag), typeof(ItalicTag), typeof(TextLinkTag)
    ];

    private const string ListBullet = GuidebookTheme.DefaultListBullet + " ";

    #region Text Parsing
    #region Basic Text Parsing
    // Try look for an escaped character. If found, skip the escaping slash and return the character.
    private static readonly Parser<char, char> TryEscapedChar = Try(Char('\\').Then(OneOf(
     Try(Char('<')),
     Try(Char('>')),
     Try(Char('\\')),
     Try(Char('-')),
     Try(Char('=')),
     Try(Char('"')),
     Try(Char(' ')),
     Try(Char('n')).ThenReturn('\n'),
     Try(Char('t')).ThenReturn('\t')
     )));

    private static readonly Parser<char, Unit> SkipNewline = Whitespace.SkipUntil(Char('\n'));

    private static readonly Parser<char, char> TrySingleNewlineToSpace = Try(SkipNewline).Then(SkipWhitespaces).ThenReturn(' ');

    private static readonly Parser<char, char> TextChar = OneOf(
        TryEscapedChar, // consume any backslashed being used to escape text
        TrySingleNewlineToSpace, // turn single newlines into spaces
        Any // just return the character.
        );

    // like TextChar, but not skipping whitespace around newlines
    private static readonly Parser<char, char> QuotedTextChar = OneOf(TryEscapedChar, Any);

    // Quoted text
    private static readonly Parser<char, string> QuotedText = Char('"').Then(QuotedTextChar.Until(Try(Char('"'))).Select(string.Concat)).Labelled("quoted text");
    #endregion

    #region rich text-end markers
    private static readonly Parser<char, Unit> TryStartList = Try(SkipNewline.Then(SkipWhitespaces).Then(Char('-'))).Then(SkipWhitespaces);
    private static readonly Parser<char, Unit> TryStartTag = Try(Char('<')).Then(SkipWhitespaces);
    private static readonly Parser<char, Unit> TryStartParagraph = Try(SkipNewline.Then(SkipNewline)).Then(SkipWhitespaces);
    private static readonly Parser<char, Unit> TryLookTextEnd = Lookahead(OneOf(TryStartTag, TryStartList, TryStartParagraph, Try(Whitespace.SkipUntil(End))));
    #endregion

    // parses text characters until it hits a text-end
    private static readonly Parser<char, string> TextParser = TextChar.AtLeastOnceUntil(TryLookTextEnd).Select(string.Concat);

    private static readonly Parser<char, Control> TextControlParser = Try(Map(text =>
    {
        var rt = new RichTextLabel()
        {
            // #Misfits Tweak - Use shared guidebook spacing for body copy.
            HorizontalExpand = true,
        };

        GuidebookTheme.ApplyBodyLabel(rt);

        var msg = new FormattedMessage();
        // #Misfits Tweak - Keep body text on the shared guidebook foreground color.
        msg.PushColor(GuidebookTheme.BodyTextColor);
        msg.AddMarkup(text);
        msg.Pop();
        rt.SetMessage(msg, GuideTags);
        return rt;
    }, TextParser).Cast<Control>()).Labelled("richtext");
    #endregion

    #region Headers
    private static Control Heading(string text, bool page)
    {
        var accent = Color.FromHex(page ? "#E6BE77" : "#76C9C3");
        var title = new Label { Text = text.Replace("&amp;", "&").Trim() };
        if (page)
            GuidebookTheme.ApplyPageTitle(title);
        else
            GuidebookTheme.ApplySectionTitle(title);

        title.FontColorOverride = page ? GuidebookTheme.TitleColor : accent;
        title.Margin = new Thickness(12, page ? 8 : 4, 6, page ? 8 : 4);
        return new PanelContainer
        {
            HorizontalExpand = true,
            Margin = new Thickness(0, page ? 0 : 6, 0, 4),
            PanelOverride = new StyleBoxFlat
            {
                BackgroundColor = Color.FromHex(page ? "#30313A" : "#1C303A"),
                BorderColor = accent,
                BorderThickness = new Thickness(3, 0, 0, 0),
            },
            Children = { title }
        };
    }

    private static readonly Parser<char, Control> HeaderControlParser = Try(Char('#')).Then(SkipWhitespaces.Then(Map(text =>
    {
        return Heading(text, true);
    }, AnyCharExcept('\n').AtLeastOnceString()))).Labelled("header");

    private static readonly Parser<char, Control> SubHeaderControlParser = Try(String("##")).Then(SkipWhitespaces.Then(Map(text =>
    {
        return Heading(text, false);
    }, AnyCharExcept('\n').AtLeastOnceString()))).Labelled("subheader");

    private static readonly Parser<char, Control> TryHeaderControl = OneOf(SubHeaderControlParser, HeaderControlParser);
    #endregion

    // Parser that consumes a - and then just parses normal rich text with some prefix text (a bullet point).
    private static readonly Parser<char, Control> ListControlParser = Try(Char('-')).Then(SkipWhitespaces).Then(Map(
        control =>
        {
            if (control is RichTextLabel rt)
                rt.Margin = new Thickness(0);

            return new BoxContainer()
            {
                Children =
                {
                    new Label()
                    {
                        Text = ListBullet,
                        FontColorOverride = GuidebookTheme.SubSectionColor,
                        Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VAlignment.Top,
                    },
                    control,
                },
                HorizontalExpand = true,
                Margin = new Thickness(GuidebookTheme.ListIndent, 0, 0, GuidebookTheme.ListItemBottomMargin),
                Orientation = LayoutOrientation.Horizontal,
            };
        }, TextControlParser).Cast<Control>()).Labelled("list");

    #region Tag Parsing
    // closing brackets for tags
    private static readonly Parser<char, Unit> TagEnd = Char('>').Then(SkipWhitespaces);
    private static readonly Parser<char, Unit> ImmediateTagEnd = String("/>").Then(SkipWhitespaces);

    private static readonly Parser<char, Unit> TryLookTagEnd = Lookahead(OneOf(Try(TagEnd), Try(ImmediateTagEnd)));

    //parse tag argument key. any normal text character up until we hit a "="
    private static readonly Parser<char, string> TagArgKey = LetterOrDigit.Until(Char('=')).Select(string.Concat).Labelled("tag argument key");

    // parser for a singular tag argument. Note that each TryQuoteOrChar will consume a whole quoted block before the Until() looks for whitespace
    private static readonly Parser<char, (string, string)> TagArgParser = Map((key, value) => (key, value), TagArgKey, QuotedText).Before(SkipWhitespaces);

    // parser for all tag arguments
    private static readonly Parser<char, IEnumerable<(string, string)>> TagArgsParser = TagArgParser.Until(TryLookTagEnd);

    // parser for an opening tag.
    private static readonly Parser<char, string> TryOpeningTag =
        Try(Char('<'))
        .Then(SkipWhitespaces)
        .Then(TextChar.Until(OneOf(Whitespace.SkipAtLeastOnce(), TryLookTagEnd)))
        .Select(string.Concat).Labelled($"opening tag");

    private static Parser<char, Dictionary<string, string>> ParseTagArgs(string tag)
    {
        return TagArgsParser.Labelled($"{tag} arguments")
            .Select(x => x.ToDictionary(y => y.Item1, y => y.Item2))
            .Before(SkipWhitespaces);
    }

    private static Parser<char, Unit> TryTagTerminator(string tag)
    {
        return Try(String("</"))
            .Then(SkipWhitespaces)
            .Then(String(tag))
            .Then(SkipWhitespaces)
            .Then(TagEnd)
            .Labelled($"closing {tag} tag");
    }
    #endregion
}
