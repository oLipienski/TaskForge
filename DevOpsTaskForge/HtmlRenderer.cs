using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HtmlAgilityPack;

namespace AdoMyTasks;

/// <summary>
/// Turns the HTML Azure DevOps stores in descriptions and comments into WPF flow content.
/// Nothing is executed and nothing is fetched, except images attached inside the same organisation.
/// </summary>
public sealed partial class HtmlRenderer(AdoClient? client, Action<string> onLink)
{
    private static readonly Brush LinkBrush = Wi.Frozen("#0078D4");
    private static readonly Brush CodeBrush = Wi.Frozen("#F1F3F5");
    private static readonly Brush RuleBrush = Wi.Frozen("#D5D9E0");
    private static readonly FontFamily Mono = new("Consolas");

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    private struct Fmt
    {
        public bool Bold, Italic, Underline, Strike, Code;
        public double Size;
    }

    private sealed class Ctx(BlockCollection root)
    {
        public readonly Stack<BlockCollection> Blocks = new([root]);
        public Paragraph? Para;
        public InlineCollection? Link;
        public bool Pre;

        public InlineCollection Inlines
        {
            get
            {
                if (Link != null) return Link;
                if (Para == null)
                {
                    Para = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
                    Blocks.Peek().Add(Para);
                }
                return Para.Inlines;
            }
        }

        public bool AtLineStart => Para == null || (Link ?? Para.Inlines).LastInline is null or LineBreak;

        public void End()
        {
            Para = null;
            Link = null;
        }
    }

    public void Append(BlockCollection target, string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return;
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        var before = target.Count;
        try
        {
            WalkChildren(doc.DocumentNode, new Ctx(target), default);
        }
        catch (Exception)
        {
            // Content WPF cannot lay out as written: show its text rather than failing the whole window.
            while (target.Count > before) target.Remove(target.LastBlock);
            AppendPlain(target, HtmlEntity.DeEntitize(doc.DocumentNode.InnerText) ?? "");
        }
    }

    /// <summary>For fields stored as Markdown or plain text: keeps line breaks, no HTML parsing.</summary>
    public static void AppendPlain(BlockCollection target, string text)
    {
        foreach (var block in text.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
            target.Add(new Paragraph(new Run(block.Trim('\n'))) { Margin = new Thickness(0, 0, 0, 8) });
    }

    /// <summary>The readable text of an HTML field, one line per paragraph or list item.</summary>
    public static string ToPlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        var sb = new System.Text.StringBuilder();

        void Visit(HtmlNode node)
        {
            if (node.NodeType == HtmlNodeType.Text)
            {
                sb.Append(Whitespace().Replace(HtmlEntity.DeEntitize(((HtmlTextNode)node).Text) ?? "", " "));
                return;
            }
            if (node.NodeType == HtmlNodeType.Comment) return;
            var name = node.Name.ToLowerInvariant();
            if (name is "script" or "style" or "head") return;
            if (name == "li") sb.Append("\n- ");
            if (name == "img") sb.Append("[image]");
            foreach (var child in node.ChildNodes) Visit(child);
            if (name is "br" or "p" or "div" or "li" or "tr" or "pre" or "blockquote" or "ul" or "ol" or "table"
                or "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
                sb.Append('\n');
            else if (name is "td" or "th") sb.Append(" | ");
        }

        Visit(doc.DocumentNode);
        var lines = sb.ToString().Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l != "-");
        return string.Join("\n", lines);
    }

    private void WalkChildren(HtmlNode node, Ctx ctx, Fmt fmt)
    {
        foreach (var child in node.ChildNodes) Walk(child, ctx, fmt);
    }

    private void Walk(HtmlNode node, Ctx ctx, Fmt fmt)
    {
        if (node.NodeType == HtmlNodeType.Text)
        {
            var text = HtmlEntity.DeEntitize(((HtmlTextNode)node).Text) ?? "";
            if (!ctx.Pre)
            {
                text = Whitespace().Replace(text, " ");
                if (ctx.AtLineStart) text = text.TrimStart();
            }
            if (text.Length > 0) ctx.Inlines.Add(MakeRun(text, fmt));
            return;
        }
        if (node.NodeType != HtmlNodeType.Element) return;

        switch (node.Name.ToLowerInvariant())
        {
            case "script" or "style" or "head" or "title" or "meta" or "link" or "iframe" or "object":
                return;

            case "br":
                ctx.Inlines.Add(new LineBreak());
                return;

            case "b" or "strong":
                fmt.Bold = true;
                break;
            case "i" or "em":
                fmt.Italic = true;
                break;
            case "u" or "ins":
                fmt.Underline = true;
                break;
            case "s" or "strike" or "del":
                fmt.Strike = true;
                break;
            case "code" or "kbd" or "samp" or "tt":
                fmt.Code = true;
                break;

            case "a":
                var href = HtmlEntity.DeEntitize(node.GetAttributeValue("href", "")) ?? "";
                if (ctx.Link != null) break; // a link inside a link is not allowed: keep its text in the outer one
                if (IsWebUrl(href))
                {
                    var link = new Hyperlink { Foreground = LinkBrush, Cursor = Cursors.Hand, ToolTip = href };
                    link.Click += (_, _) => onLink(href);
                    ctx.Inlines.Add(link);
                    var outer = ctx.Link;
                    ctx.Link = link.Inlines;
                    WalkChildren(node, ctx, fmt);
                    if (ReferenceEquals(ctx.Link, link.Inlines)) ctx.Link = outer;
                    if (link.Inlines.Count == 0) link.Inlines.Add(new Run(href));
                    return;
                }
                if (node.Attributes.Contains("data-vss-mention")) fmt.Bold = true; // @person mention
                break;

            case "img":
                AddImage(node, ctx);
                return;

            case "hr":
                ctx.End();
                ctx.Blocks.Peek().Add(new Paragraph
                {
                    FontSize = 1, Margin = new Thickness(0, 4, 0, 10),
                    BorderBrush = RuleBrush, BorderThickness = new Thickness(0, 0, 0, 1),
                });
                return;

            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                fmt.Bold = true;
                fmt.Size = node.Name.ToLowerInvariant() switch { "h1" => 20, "h2" => 17, "h3" => 15, _ => 13.5 };
                Block(node, ctx, fmt);
                return;

            case "p" or "div" or "section" or "article" or "header" or "footer" or "figure" or "figcaption"
                or "details" or "summary" or "dl" or "dt" or "dd" or "address" or "center":
                Block(node, ctx, fmt);
                return;

            case "pre":
                ctx.End();
                ctx.Pre = true;
                fmt.Code = true;
                WalkChildren(node, ctx, fmt);
                ctx.Pre = false;
                ctx.End();
                return;

            case "blockquote":
                ctx.End();
                var quote = new Section
                {
                    BorderBrush = RuleBrush, BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(10, 0, 0, 0), Margin = new Thickness(0, 0, 0, 8),
                };
                ctx.Blocks.Peek().Add(quote);
                ctx.Blocks.Push(quote.Blocks);
                WalkChildren(node, ctx, fmt);
                ctx.End();
                ctx.Blocks.Pop();
                return;

            case "ul" or "ol":
                AddList(node, ctx, fmt);
                return;

            case "table":
                AddTable(node, ctx, fmt);
                return;
        }

        WalkChildren(node, ctx, fmt);
    }

    private void Block(HtmlNode node, Ctx ctx, Fmt fmt)
    {
        ctx.End();
        WalkChildren(node, ctx, fmt);
        ctx.End();
    }

    private void AddList(HtmlNode node, Ctx ctx, Fmt fmt)
    {
        ctx.End();
        var list = new List
        {
            MarkerStyle = node.Name.Equals("ol", StringComparison.OrdinalIgnoreCase)
                ? TextMarkerStyle.Decimal
                : TextMarkerStyle.Disc,
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(24, 0, 0, 0),
        };
        foreach (var child in node.ChildNodes)
        {
            if (child.NodeType != HtmlNodeType.Element) continue;
            var item = new ListItem();
            list.ListItems.Add(item);
            ctx.Blocks.Push(item.Blocks);
            if (child.Name.Equals("li", StringComparison.OrdinalIgnoreCase)) WalkChildren(child, ctx, fmt);
            else Walk(child, ctx, fmt);
            ctx.End();
            ctx.Blocks.Pop();
            foreach (var p in item.Blocks.OfType<Paragraph>()) p.Margin = new Thickness(0, 0, 0, 2);
        }
        if (list.ListItems.Count > 0) ctx.Blocks.Peek().Add(list);
    }

    private void AddTable(HtmlNode node, Ctx ctx, Fmt fmt)
    {
        ctx.End();
        var table = new Table
        {
            CellSpacing = 0, Margin = new Thickness(0, 0, 0, 10),
            BorderBrush = RuleBrush, BorderThickness = new Thickness(1, 1, 0, 0),
        };
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        var columns = 0;

        foreach (var tr in RowsOf(node))
        {
            var row = new TableRow();
            var count = 0;
            foreach (var cellNode in tr.ChildNodes)
            {
                var isHeader = cellNode.Name.Equals("th", StringComparison.OrdinalIgnoreCase);
                if (!isHeader && !cellNode.Name.Equals("td", StringComparison.OrdinalIgnoreCase)) continue;

                var cell = new TableCell
                {
                    BorderBrush = RuleBrush, BorderThickness = new Thickness(0, 0, 1, 1),
                    Padding = new Thickness(6, 4, 6, 0),
                };
                var span = Math.Clamp(cellNode.GetAttributeValue("colspan", 1), 1, 50);
                cell.ColumnSpan = span;
                count += span;

                var cellFmt = fmt;
                if (isHeader) cellFmt.Bold = true;
                ctx.Blocks.Push(cell.Blocks);
                WalkChildren(cellNode, ctx, cellFmt);
                ctx.End();
                ctx.Blocks.Pop();
                if (cell.Blocks.Count == 0) cell.Blocks.Add(new Paragraph());
                foreach (var p in cell.Blocks.OfType<Paragraph>()) p.Margin = new Thickness(0, 0, 0, 4);
                row.Cells.Add(cell);
            }
            if (row.Cells.Count == 0) continue;
            group.Rows.Add(row);
            columns = Math.Max(columns, count);
        }

        if (group.Rows.Count == 0) return;
        for (var i = 0; i < columns; i++) table.Columns.Add(new TableColumn());
        ctx.Blocks.Peek().Add(table);
    }

    /// <summary>The rows of this table only, not of tables nested inside its cells.</summary>
    private static IEnumerable<HtmlNode> RowsOf(HtmlNode table)
    {
        foreach (var child in table.ChildNodes)
        {
            var name = child.Name.ToLowerInvariant();
            if (name == "tr") yield return child;
            else if (name is "thead" or "tbody" or "tfoot")
                foreach (var tr in child.ChildNodes)
                    if (tr.Name.Equals("tr", StringComparison.OrdinalIgnoreCase))
                        yield return tr;
        }
    }

    private void AddImage(HtmlNode node, Ctx ctx)
    {
        var src = HtmlEntity.DeEntitize(node.GetAttributeValue("src", "")) ?? "";
        if (client != null && client.IsOwnUrl(src))
        {
            // Azure DevOps often wraps a pasted image in a link to itself. A link cannot hold an
            // image here, so the image goes next to the link instead of inside it.
            if (ctx.Link != null)
            {
                if (ctx.Link.Count == 0) ctx.Link.Add(new Run("​"));
                ctx.Link = null;
            }
            var image = new Image
            {
                MaxWidth = 640, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 2),
            };
            ctx.Inlines.Add(new InlineUIContainer(image));
            _ = LoadImageAsync(image, src);
        }
        else if (ctx.Link != null)
        {
            ctx.Link.Add(new Run("[image]")); // already inside a link: that link is enough
        }
        else if (IsWebUrl(src))
        {
            // Images hosted elsewhere are not downloaded automatically; offer them as a link instead.
            var link = new Hyperlink(new Run("[image]")) { Foreground = LinkBrush, Cursor = Cursors.Hand, ToolTip = src };
            link.Click += (_, _) => onLink(src);
            ctx.Inlines.Add(link);
        }
    }

    private async Task LoadImageAsync(Image image, string url)
    {
        var bytes = await client!.TryGetBytesAsync(url);
        if (bytes is null) return;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new MemoryStream(bytes);
            bitmap.EndInit();
            bitmap.Freeze();
            image.Source = bitmap;
        }
        catch (Exception)
        {
            // not an image we can decode: leave it out
        }
    }

    private static bool IsWebUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

    private static Run MakeRun(string text, Fmt fmt)
    {
        var run = new Run(text);
        if (fmt.Bold) run.FontWeight = FontWeights.SemiBold;
        if (fmt.Italic) run.FontStyle = FontStyles.Italic;
        if (fmt.Size > 0) run.FontSize = fmt.Size;
        if (fmt.Code)
        {
            run.FontFamily = Mono;
            run.Background = CodeBrush;
        }
        if (fmt.Underline || fmt.Strike)
        {
            var decorations = new TextDecorationCollection();
            if (fmt.Underline) decorations.Add(TextDecorations.Underline);
            if (fmt.Strike) decorations.Add(TextDecorations.Strikethrough);
            run.TextDecorations = decorations;
        }
        return run;
    }
}
