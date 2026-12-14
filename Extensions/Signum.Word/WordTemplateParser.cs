using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;
using D = DocumentFormat.OpenXml.Drawing;
using S = DocumentFormat.OpenXml.Spreadsheet;
using Signum.Utilities.DataStructures;
using System.Text.RegularExpressions;
using Signum.Templating;
using Signum.DynamicQuery.Tokens;
using Signum.Word.Spreedsheet;

namespace Signum.Word;

public class WordTemplateParser : ITemplateParser
{
    public List<TemplateError> Errors = new List<TemplateError>();
    public QueryDescription? QueryDescription { get; private set; }
    public ScopedDictionary<string, ValueProviderBase> Variables { get; private set; } = null!;
    public Type? ModelType { get; private set; }

    public IDisposable NewVariableScope()
    {
        Variables = new ScopedDictionary<string, ValueProviderBase>(Variables);
        return new Disposable(() => Variables = Variables.Previous!);
    }

    // Row-level @foreach blocks found in spreadsheets, captured before the block is collapsed so the
    // finalizer can renumber rows and fix formula ranges. Each block remembers its worksheet.
    public List<SpreadsheetForeachBlock> SpreadsheetForeachBlocks = new();

    OpenXmlPackage document;
    WordTemplateEntity template;

    public QueryDescription AssertQueryDescription(string action) => QueryDescription ?? throw new InvalidOperationException("No Query selected! Unable to {0}".FormatWith(action));


    public WordTemplateParser(OpenXmlPackage document, WordTemplateEntity template, QueryDescription? queryDescription, Type? modelType)
    {
        this.document = document;
        this.template = template;
        this.QueryDescription = queryDescription;
        this.ModelType = modelType;
    }

    public void ParseDocument()
    {
        if (document is SpreadsheetDocument ssd && ssd.WorkbookPart is { } wb)
        {
            // Shared formulas would duplicate their shared index/range when a template row is cloned,
            // corrupting the workbook; expand them to standalone formulas up front.
            SpreadsheetUtils.DeshareFormulas(wb);

            // Spreadsheets store cell text in a shared, deduplicated string pool (sharedStrings.xml)
            // that is detached from the sheet's row/cell structure. Move token-bearing strings into
            // the cells as inline strings first, so tokens (and specially @foreach/@if blocks) can be
            // resolved against the worksheet rows instead of the flat string pool.
            SpreadsheetUtils.InlineTokens(wb);

            // Tokens can also be carried in a cell note (e.g. for cells with date validation); move a
            // note's token into its anchored cell and drop the note.
            SpreadsheetUtils.InlineNoteTokens(wb);
        }

        foreach (var part in document.AllParts().Where(p => p.RootElement != null))
        {
            foreach (var item in part.RootElement!.Descendants())
            {
                if (item is W.Paragraph wp)
                    ReplaceRuns(wp, new WordprocessingNodeProvider());

                if (item is D.Paragraph dp)
                    ReplaceRuns(dp, new DrawingNodeProvider());

                if (item is S.InlineString istr)
                    ReplaceRuns(istr, new SpreadsheetNodeProvider());
            }


            TableBinder.ValidateTables(part, this.template, this.Errors);
        }
    }

    private void ReplaceRuns(OpenXmlCompositeElement par, INodeProvider nodeProvider)
    {
        FixNakedText(par, nodeProvider);

        string text = par.ChildElements.Where(a => nodeProvider.IsRun(a)).ToString(r => nodeProvider.GetText(r), "");

        var matches = TemplateUtils.KeywordsRegex.Matches(text).Cast<Match>().ToList();

        if (matches.Any())
        {
            List<ElementInfo> infos = GetElementInfos(par.ChildElements, nodeProvider);

            par.RemoveAllChildren();

            var stack = new Stack<ElementInfo>(infos.AsEnumerable().Reverse());

            foreach (var m in matches)
            {
                var interval = new Interval<int>(m.Index, m.Index + m.Length);

                //  [Before][Start][Ignore][Ignore][End]...[Remaining]
                //              [        Match       ]

                ElementInfo start = stack.Pop(); //Start
                while (start.Interval.Max <= interval.Min) //Before
                {
                    par.Append(start.Element);
                    start = stack.Pop();
                }

                var startRun = (OpenXmlCompositeElement)nodeProvider.CastRun(start.Element);

                if (start.Interval.Min < interval.Min)
                {
                    var firstRunPart = nodeProvider.NewRun(
                        (OpenXmlCompositeElement?)nodeProvider.GetRunProperties(startRun)?.CloneNode(true),
                         start.Text!.Substring(0, m.Index - start.Interval.Min),
                         SpaceProcessingModeValues.Preserve
                        );
                    par.Append(firstRunPart);
                }

                par.Append(new MatchNode(nodeProvider, m) { RunProperties = (OpenXmlCompositeElement?)nodeProvider.GetRunProperties(startRun)?.CloneNode(true) });

                ElementInfo end = start;
                while (end.Interval.Max < interval.Max) //Ignore
                    end = stack.Pop();

                if (interval.Max < end.Interval.Max) //End
                {
                    var endRun = (OpenXmlCompositeElement)end.Element;

                    var textPart = end.Text!.Substring(interval.Max - end.Interval.Min);
                    var endRunPart = nodeProvider.NewRun(
                        nodeProvider.GetRunProperties(startRun)?.Let(r => (OpenXmlCompositeElement)r.CloneNode(true)),
                        textPart,
                         SpaceProcessingModeValues.Preserve
                        );

                    stack.Push(new ElementInfo(endRunPart, textPart)
                    {
                        Interval = new Interval<int>(interval.Max, end.Interval.Max)
                    });
                }
            }

            while (!stack.IsEmpty()) //Remaining
            {
                var pop = stack.Pop();
                par.Append(pop.Element);
            }
        }
    }

    private void FixNakedText(OpenXmlCompositeElement par, INodeProvider nodeProvider) //Simple Spreadsheets cells
    {
        if (par.ChildElements.Count != 1)
            return;

        var only = par.ChildElements.Only();

        if (!nodeProvider.IsText(only))
            return;

        var text = nodeProvider.GetText(only!);
        if (!TemplateUtils.KeywordsRegex.IsMatch(text))
            return;

        par.RemoveChild(only!);
        par.AppendChild(nodeProvider.WrapInRun(only!));
    }

    private static List<ElementInfo> GetElementInfos(IEnumerable<OpenXmlElement> childrens, INodeProvider nodeProvider)
    {
        var infos = childrens.Select(c => new ElementInfo(c, nodeProvider.IsRun(c) ? nodeProvider.GetText(c) : null)).ToList();

        int currentPosition = 0;
        foreach (ElementInfo ri in infos)
        {
            ri.Interval = new Interval<int>(currentPosition, currentPosition + (ri.Text == null ? 0 : ri.Text.Length));
            currentPosition = ri.Interval.Max;
        }

        return infos;
    }

    class ElementInfo
    {
        public readonly OpenXmlElement Element;
        public readonly string? Text;
        public Interval<int> Interval;

        public ElementInfo(OpenXmlElement element, string? text)
        {
            Element = element;
            Text = text;
        }

        public override string ToString()
        {
            return Interval + " " + Element.LocalName + (Text == null ? null : (": '" + Text + "'"));
        }
    }


    Stack<BlockContainerNode> stack = new Stack<BlockContainerNode>();

    public void CreateNodes()
    {
        foreach (var root in document.AllRootElements())
        {
            using (NewScope())
            {
                var lists = root.Descendants<MatchNode>().ToList();

                foreach (var matchNode in lists)
                {
                    var m = matchNode.Match;

                    var expr = m.Groups["expr"].Value;
                    var keyword = m.Groups["keyword"].Value;
                    var variable = m.Groups["dec"].Value;

                    switch (keyword)
                    {
                        case "":
                            var s = TemplateUtils.SplitToken(expr);
                            if (s == null)
                                AddError(true, "{0} has invalid format".FormatWith(expr));
                            else
                            {
                                var vp = ValueProviderBase.TryParse(s.Value.Token, variable, this);

                                matchNode.Parent!.ReplaceChild(new TokenNode(matchNode.NodeProvider, vp!, s.Value.Format!)
                                {
                                    RunProperties = (OpenXmlCompositeElement?)matchNode.RunProperties?.CloneNode(true)
                                }, matchNode);

                                DeclareVariable(vp);
                            }
                            break;
                        case "declare":
                            {
                                var vp = ValueProviderBase.TryParse(expr, variable, this);
                                matchNode.Parent!.ReplaceChild(new DeclareNode(matchNode.NodeProvider, vp!, this.AddError)
                                {
                                    RunProperties = (OpenXmlCompositeElement?)matchNode.RunProperties?.CloneNode(true)
                                }, matchNode);

                                DeclareVariable(vp);
                            }
                            break;
                        case "any":
                            {
                                AddError(true, TemplateUtils.QuantifierInsteadOfAnyMessage("any", expr));
                                break;
                            }
                        case "notany":
                        case "endany":
                            {
                                //The error on @any already said what to do; saying it again for every part
                                //of the block only buries it.
                                break;
                            }
                        case "if":
                            {
                                var cond = TemplateUtils.ParseCondition(expr, variable, this);
                                IfNode ifn = new IfNode(matchNode.NodeProvider, cond)
                                {
                                    IfToken = matchNode
                                };
                                PushBlock(ifn);

                                if (cond is ConditionCompare cc)
                                    DeclareVariable(cc.ValueProvider);

                                break;
                            }
                        case "elseif":
                            {
                                var ifn = PeekBlock<IfNode>(matchNode);
                                if (ifn != null)
                                {
                                    var cond = TemplateUtils.ParseCondition(expr, variable, this);
                                    ifn.ElseIfBranches.Add((matchNode, cond, null));
                                    if (cond is ConditionCompare cc)
                                        DeclareVariable(cc.ValueProvider);
                                }
                                break;
                            }
                        case "else":
                            {
                                var an = PeekBlock<IfNode>(matchNode);
                                if (an != null)
                                {
                                    an.ElseToken = matchNode;
                                }
                                break;
                            }
                        case "endif":
                            {
                                var ifn = PopBlock<IfNode>(matchNode);
                                if (ifn != null)
                                {
                                    ifn.EndIfToken = matchNode;

                                    ifn.ReplaceBlock();
                                }
                                break;
                            }
                        case "foreach":
                            {
                                var vp = ValueProviderBase.TryParse(expr, variable, this);
                                if (vp is TokenValueProvider tvp && tvp.ParsedToken.QueryToken != null && QueryToken.IsCollection(tvp.ParsedToken.QueryToken.Type))
                                    AddError(false, $"@foreach[{expr}] is a collection, missing 'Element' token at the end");

                                var fn = new ForeachNode(matchNode.NodeProvider, vp!) { ForeachToken = matchNode };
                                PushBlock(fn);

                                DeclareVariable(vp);
                                break;
                            }
                        case "endforeach":
                            {
                                var fn = PopBlock<ForeachNode>(matchNode);
                                if (fn != null)
                                {
                                    fn.EndForeachToken = matchNode;

                                    if (fn.NodeProvider is SpreadsheetNodeProvider)
                                    {
                                        var ws = fn.ForeachToken.Ancestors<S.Worksheet>().FirstOrDefault();
                                        var rf = fn.ForeachToken.Ancestors<S.Row>().FirstOrDefault()?.RowIndex?.Value;
                                        var re = matchNode.Ancestors<S.Row>().FirstOrDefault()?.RowIndex?.Value;
                                        if (ws != null && rf != null && re != null)
                                            SpreadsheetForeachBlocks.Add(new SpreadsheetForeachBlock(ws, (int)rf.Value, (int)re.Value));
                                    }

                                    fn.ReplaceBlock();
                                }
                                break;
                            }
                        default:
                            AddError(true, "'{0}' is deprecated".FormatWith(keyword));
                            break;
                    }
                }
            }
        }
    }


    IDisposable NewScope()
    {
        if (!stack.IsEmpty())
            throw new InvalidOperationException("Stack should be empty");

            Variables = new ScopedDictionary<string, ValueProviderBase>(null);

        return new Disposable(() =>
        {
            //One error for every block left open, naming its opening token and where it is: a document can
            //have several @if with the same condition, and "Missing @endif" alone does not say which one.
            foreach (var block in stack)
            {
                var (token, end) =
                    block is IfNode ifn ? (ifn.IfToken, "@endif") :
                    block is ForeachNode fn ? (fn.ForeachToken, "@endforeach") :
                    throw new UnexpectedValueException(block);

                AddError(true, $"Missing {end} for {token.Match.Value}{WhereIs(token)}");
            }

            //Already reported: the next part (header, footer...) starts with an empty stack instead of
            //failing with "Stack should be empty".
            stack.Clear();
        });
    }

    /// <summary>
    /// The nearest text around a token, to find it in the document: the rest of its own paragraph, or else
    /// the closest paragraphs with text, skipping the empty ones that usually surround a block token.
    /// </summary>
    static string WhereIs(MatchNode token)
    {
        var np = token.NodeProvider;
        var paragraph = ((OpenXmlElement)token).Follow(a => a.Parent).FirstOrDefault(np.IsParagraph);
        var root = ((OpenXmlElement)token).Follow(a => a.Parent).Last();

        string? before, after;
        if (paragraph == null)
        {
            before = token.Before()?.InnerText.Trim();
            after = token.After()?.InnerText.Trim();
        }
        else
        {
            var paragraphs = root.Descendants().Where(np.IsParagraph).ToList();
            var index = paragraphs.IndexOf(paragraph);

            //The rest of the token's own paragraph, in reading order.
            string? Own(Func<OpenXmlElement, OpenXmlElement?> sibling, bool reverse)
            {
                var texts = new List<string>();
                for (var e = sibling(token); e != null; e = sibling(e))
                    texts.Add(e.InnerText);

                if (reverse)
                    texts.Reverse();
                var text = texts.ToString("").Trim();
                return text.HasText() ? text : null;
            }

            before = Own(e => e.PreviousSibling(), reverse: true) ??
                paragraphs.Take(index).Reverse().Select(p => p.InnerText.Trim()).FirstOrDefault(t => t.HasText());
            after = Own(e => e.NextSibling(), reverse: false) ??
                paragraphs.Skip(index + 1).Select(p => p.InnerText.Trim()).FirstOrDefault(t => t.HasText());
        }

        //The end of the text before is the part next to the token.
        before = before is { Length: > 60 } ? "…" + before.Substring(before.Length - 59) : before;

        return
            before.HasText() && after.HasText() ? $" (between \"{before}\" and \"{after.Etc(60)}\")" :
            before.HasText() ? $" (after \"{before}\")" :
            after.HasText() ? $" (before \"{after.Etc(60)}\")" :
            "";
    }

    void PushBlock(BlockContainerNode node)
    {
        stack.Push(node);
        Variables = new ScopedDictionary<string, ValueProviderBase>(Variables);
    }

    T? PopBlock<T>(MatchNode token) where T : BlockContainerNode
    {
        if (stack.IsEmpty())
        {
            AddError(true, "{0} without @{1}{2}".FormatWith(token.Match.Value, BlockContainerNode.UserString(typeof(T)), WhereIs(token)));
            return null;
        }

        BlockContainerNode n = stack.Pop();
        if (n == null || !(n is T))
        {
            AddError(true, "{0} belongs to an @{1}, but the block open at that point is an @{2}{3}".FormatWith(token.Match.Value, BlockContainerNode.UserString(typeof(T)), BlockContainerNode.UserString(n?.GetType()), WhereIs(token)));
            return null;
        }

        Variables = Variables.Previous!;
        return (T)n;
    }

    T? PeekBlock<T>(MatchNode token) where T : BlockContainerNode
    {
        if (stack.IsEmpty())
        {
            AddError(true, "{0} without @{1}{2}".FormatWith(token.Match.Value, BlockContainerNode.UserString(typeof(T)), WhereIs(token)));
            return null;
        }

        BlockContainerNode n = stack.Peek();
        if (n == null || !(n is T))
        {
            AddError(true, "{0} belongs to an @{1}, but the block open at that point is an @{2}{3}".FormatWith(token.Match.Value, BlockContainerNode.UserString(typeof(T)), BlockContainerNode.UserString(n?.GetType()), WhereIs(token)));
            return null;
        }


        Variables = Variables.Previous!;
        Variables = new ScopedDictionary<string, ValueProviderBase>(Variables);
        return (T)n;
    }

    
    public void AddError(bool fatal, string message)
    {
        this.Errors.Add(new TemplateError(fatal, message));
    }


    void DeclareVariable(ValueProviderBase? token)
    {
        if (token?.Variable.HasText() == true)
        {
            if (Variables.TryGetValue(token!.Variable!, out ValueProviderBase? t))
            {
                if (!t.Equals(token))
                    AddError(true, "There is already a variable '{0}' defined in this scope".FormatWith(token.Variable));
            }
            else
            {
                Variables.Add(token!.Variable!, token);
            }
        }
    }

    public void AssertClean()
    {
        foreach (var root in this.document.AllRootElements())
        {
            var list = root.Descendants<MatchNode>().ToList();

            if (list.Any())
                throw new InvalidOperationException("{0} unexpected MatchNode instances found: \n{1}".FormatWith(list.Count, 
                    list.ToString(d => 
@$"{d.Before()?.InnerText ?? "- None - "}
{d.InnerText} <-- Unexpected
{d.After()?.InnerText ?? "-- None --"}", "\n\n").Indent(2)));
        }
    }

   
}

static class OpenXmlExtensions
{
    public static OpenXmlElement? Before(this OpenXmlElement element)
    {
        return element.Follow(a => a.Parent).Select(p => p.PreviousSibling()).FirstOrDefault(e => e != null && e.InnerText.HasText());
    }

    public static OpenXmlElement? After(this OpenXmlElement element)
    {
        return element.Follow(a => a.Parent).Select(p => p.NextSibling()).FirstOrDefault(e => e != null && e.InnerText.HasText());
    }
}
