using System.Linq;
using Content.Client.Stylesheets;
using System.Numerics;
using Content.Shared.Research.Prototypes;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._ReclamationProject.ScribeResearch;

internal sealed class ScribeResearchGraph : LayoutContainer
{
    private static readonly Vector2 Card = new(204, 78);
    private static readonly Vector2 Spacing = new(226, 122);
    private static readonly Color Available = Color.FromHex("#E5BF81");
    private static readonly Color Complete = Color.FromHex("#8BCEA5");
    private static readonly Color Locked = Color.FromHex("#868B93");
    private readonly Dictionary<string, (ContainerButton Button, Label Status, Vector2 Position)> _nodes = new();
    private readonly List<(string Parent, string Child, Vector2[] Stroke)> _edges = new();
    private string? _selected;
    private ScribeBubbleStyle _available = default!, _complete = default!, _locked = default!, _focus = default!, _iconWell = default!;
    private static readonly Color Trace = Color.FromHex("#566A70");

    public void SetStyles(Texture mask)
    {
        _available = new ScribeBubbleStyle(mask, "#413930", "#AE895E", 21, 10, 5);
        _complete = new ScribeBubbleStyle(mask, "#243F3B", "#659E8A", 21, 10, 5);
        _locked = new ScribeBubbleStyle(mask, "#2A383F", "#52646E", 21, 10, 5);
        _focus = new ScribeBubbleStyle(mask, "#534431", "#F1C688", 21, 10, 5);
        _iconWell = new ScribeBubbleStyle(mask, "#18262A", "#566A6C", 19, 4, 4);
    }
    private readonly HashSet<string> _unlocked = new();

    public void Build(TechnologyPrototype[] projects, SpriteSystem sprites, Action<TechnologyPrototype> select)
    {
        RemoveAllChildren();
        _nodes.Clear();
        _edges.Clear();
        var remaining = projects.ToHashSet();
        var rows = new List<TechnologyPrototype[]>();
        while (remaining.Count > 0)
        {
            var row = remaining.Where(t => t.TechnologyPrerequisites.All(p => _nodes.ContainsKey(p)))
                .OrderBy(t => t.TechnologyPrerequisites.Count == 0 ? 0 :
                    t.TechnologyPrerequisites.Average(p => _nodes[p].Position.X))
                .ThenBy(t => t.ID, StringComparer.Ordinal).ToArray();
            if (row.Length == 0)
                break;

            for (var col = 0; col < row.Length; col++)
            {
                var tech = row[col];
                var name = Loc.GetString(tech.Name);
                var button = new ScribeBubbleButton { MinSize = Card, MaxSize = Card, ToolTip = name, StyleBoxOverride = _locked };
                button.Label.Visible = false;
                var contents = new BoxContainer { SeparationOverride = 7 };
                var icon = new TextureRect { Texture = sprites.Frame0(tech.Icon), CanShrink = true,
                    Stretch = TextureRect.StretchMode.KeepAspectCentered };
                contents.AddChild(new PanelContainer
                {
                    SetSize = new Vector2(38), PanelOverride = _iconWell, VerticalAlignment = VAlignment.Center,
                    Children = { icon },
                });
                var text = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical,
                    VerticalAlignment = VAlignment.Center, HorizontalExpand = true };
                var title = new RichTextLabel { HorizontalExpand = true };
                title.SetMessage(name, Color.FromHex("#F1F1E8"));
                text.AddChild(title);
                var status = new Label { ClipText = true };
                status.AddStyleClass(StyleBase.StyleClassLabelSubText);
                text.AddChild(status);
                contents.AddChild(text);
                button.AddChild(contents);
                button.OnPressed += _ => select(tech);
                AddChild(button);
                var pos = new Vector2(8 + col * Spacing.X, 8 + rows.Count * Spacing.Y);
                SetPosition(button, pos);
                _nodes.Add(tech.ID, (button, status, pos));
                remaining.Remove(tech);
            }
            rows.Add(row);
        }

        var columns = rows.Count == 0 ? 0 : rows.Max(r => r.Length);
        var graphWidth = 16 + columns * Spacing.X;
        var rails = 0;
        foreach (var row in rows)
        foreach (var tech in row)
        foreach (var parent in tech.TechnologyPrerequisites)
        {
            var from = _nodes[parent].Position + new Vector2(Card.X / 2, Card.Y);
            var to = _nodes[tech.ID].Position + new Vector2(Card.X / 2, 0);
            Vector2[] path;
            if (to.Y - from.Y > Spacing.Y)
            {
                // Route links that skip rows outside the cards.
                var side = graphWidth + rails++ * 6;
                path = [from, new(from.X, from.Y + 16), new(side, from.Y + 16),
                    new(side, to.Y - 16), new(to.X, to.Y - 16), to];
            }
            else if (from.X == to.X)
                path = [from, to];
            else
            {
                var mid = (from.Y + to.Y) / 2;
                path = [from, new(from.X, mid), new(to.X, mid), to];
            }
            _edges.Add((parent, tech.ID, MakeStroke(path)));
        }
        MinSize = new Vector2(graphWidth + rails * 6, 16 + Math.Max(0, rows.Count - 1) * Spacing.Y + Card.Y);
    }

    public void SetStatus(List<string>? unlocked, HashSet<string> available, string? selected)
    {
        _selected = selected;
        _unlocked.Clear();
        if (unlocked != null)
            _unlocked.UnionWith(unlocked);
        foreach (var (id, node) in _nodes)
        {
            var done = _unlocked.Contains(id);
            var ready = available.Contains(id);
            node.Status.Text = Loc.GetString(done ? "bos-scribe-tree-complete" : ready ? "bos-scribe-tree-ready" : "bos-scribe-tree-pending");
            node.Status.FontColorOverride = done ? Complete : ready ? Available : Locked;
            node.Button.StyleBoxOverride = id == selected ? _focus : done ? _complete : ready ? _available : _locked;
        }
    }

    // Build rounded elbows and a two-pixel-wide strip once per path, at layout time.
    private static Vector2[] MakeStroke(Vector2[] path)
    {
        var points = new List<Vector2> { path[0] };
        for (var i = 1; i < path.Length - 1; i++)
        {
            var corner = path[i];
            var back = path[i - 1] - corner;
            var next = path[i + 1] - corner;
            var radius = MathF.Min(13, MathF.Min(back.Length(), next.Length()) * 0.45f);
            var start = corner + Vector2.Normalize(back) * radius;
            var end = corner + Vector2.Normalize(next) * radius;
            for (var step = 0; step <= 6; step++)
            {
                var t = step / 6f;
                points.Add(Vector2.Lerp(Vector2.Lerp(start, corner, t), Vector2.Lerp(corner, end, t), t));
            }
        }
        points.Add(path[^1]);

        var strip = new Vector2[points.Count * 2];
        for (var i = 0; i < points.Count; i++)
        {
            var tangent = points[Math.Min(i + 1, points.Count - 1)] - points[Math.Max(i - 1, 0)];
            var normal = Vector2.Normalize(new Vector2(-tangent.Y, tangent.X));
            strip[i * 2] = points[i] + normal;
            strip[i * 2 + 1] = points[i] - normal;
        }
        return strip;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        var previous = handle.GetTransform();
        handle.SetTransform(Matrix3x2.CreateScale(UIScale) * previous);
        for (var pass = 0; pass < 2; pass++)
        foreach (var (parent, child, stroke) in _edges)
        {
            var focused = parent == _selected || child == _selected;
            if (focused != (pass == 1))
                continue;

            var color = focused ? Available : _unlocked.Contains(parent) ? Complete : Trace;
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleStrip, stroke, color);
            if (focused)
            {
                handle.DrawCircle(_nodes[parent].Position + new Vector2(Card.X / 2, Card.Y), 3.5f, color);
                handle.DrawCircle(_nodes[child].Position + new Vector2(Card.X / 2, 0), 3.5f, color);
            }
        }
        handle.SetTransform(previous);
    }
}
