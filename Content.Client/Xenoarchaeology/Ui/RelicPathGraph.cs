using System.Linq;
using System.Numerics;
using Content.Client._ReclamationProject.ScribeResearch;
using Content.Shared.Xenoarchaeology.Equipment;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Xenoarchaeology.Ui;

public sealed class RelicPathGraph : LayoutContainer
{
    private static readonly Vector2 Card = new(178, 58);
    private static readonly Vector2 Gap = new(24, 32);
    private readonly Dictionary<int, Button> _buttons = new();
    private readonly List<(int Parent, int Child, Vector2 From, Vector2 To)> _edges = new();
    private RelicNodeInfo[] _nodes = [];
    private int? _current;
    public event Action<int>? Selected;

    private readonly Dictionary<string, ScribeBubbleStyle> _styles = new();
    private readonly Dictionary<int, string> _status = new();
    private Font? _font;
    private int? _selected;

    public void SetStyles(Texture mask, Font font)
    {
        _font = font;
        _styles["current"] = new ScribeBubbleStyle(mask, "#674D32", "#EAC68C", 27, 16, 8);
        _styles["extracted"] = new ScribeBubbleStyle(mask, "#263835", "#526E65", 27, 16, 8);
        _styles["done"] = new ScribeBubbleStyle(mask, "#29483D", "#739C85", 27, 16, 8);
        _styles["open"] = new ScribeBubbleStyle(mask, "#295052", "#82BCB7", 27, 16, 8);
        _styles["locked"] = new ScribeBubbleStyle(mask, "#29363C", "#5A6C75", 27, 16, 8);
        _styles["selected"] = new ScribeBubbleStyle(mask, "#465354", "#DCE8D7", 27, 16, 8);
    }

    public void SetNodes(RelicNodeInfo[] nodes, int? current)
    {
        if (_current == current && _nodes.SequenceEqual(nodes))
            return;

        _current = current;
        _nodes = nodes;
        RemoveAllChildren();
        _buttons.Clear();
        _status.Clear();
        _edges.Clear();
        var centers = new Dictionary<int, Vector2>();
        var leaf = 0;
        var maxDepth = 0;

        // Give each leaf its own column and center each parent over its children.
        float Place(RelicNodeInfo node, int depth)
        {
            maxDepth = Math.Max(maxDepth, depth);
            var branches = nodes.Where(child => child.Parent == node.Id).Select(n => Place(n, depth + 1)).ToArray();
            var column = branches.Length == 0 ? leaf++ : (branches[0] + branches[^1]) / 2;
            centers[node.Id] = new(column, depth);
            return column;
        }

        foreach (var root in nodes.Where(n => n.Parent == null))
            Place(root, 0);

        foreach (var node in nodes)
        {
            if (!centers.TryGetValue(node.Id, out var center))
                continue;
            Vector2 Position(Vector2 p) => new(4 + p.X * (Card.X + Gap.X), 4 + (maxDepth - p.Y) * (Card.Y + Gap.Y));
            var pos = Position(center);
            var status = node.Extracted ? "extracted" : node.Id == current ? "current"
                : node.Triggered && (node.Scanned || !node.Available) ? "done" : node.Available ? "open" : "locked";
            _status[node.Id] = status;
            var button = new ScribeBubbleButton
            {
                SetSize = Card, ToggleMode = true,
                Text = Loc.GetString("bos-relic-graph-" + status, ("id", node.Id)),
                ToolTip = Describe(node),
            };
            button.StyleBoxOverride = _styles[status];
            button.Label.FontOverride = _font;
            button.OnPressed += _ => Selected?.Invoke(node.Id);
            AddChild(button);
            SetPosition(button, pos);
            _buttons.Add(node.Id, button);
            if (node.Parent is {} parent)
                _edges.Add((parent, node.Id, Position(centers[parent]) + new Vector2(Card.X / 2, 0), pos + new Vector2(Card.X / 2, Card.Y)));
        }

        MinSize = new(8 + leaf * (Card.X + Gap.X) - Gap.X, 8 + maxDepth * (Card.Y + Gap.Y) + Card.Y);
    }

    internal static string Describe(RelicNodeInfo node)
    {
        return Loc.GetString("bos-relic-activation", ("action", node.Activation)) + "\n" +
               Loc.GetString("bos-relic-reaction", ("effect", node.Reaction));
    }

    public void Highlight(int id)
    {
        _selected = id;
        foreach (var (node, button) in _buttons)
        {
            button.Pressed = node == id;
            button.StyleBoxOverride = _styles[node == id && node != _current ? "selected" : _status[node]];
        }
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        var transform = handle.GetTransform();
        handle.SetTransform(Matrix3x2.CreateScale(UIScale) * transform);
        foreach (var (parent, child, from, to) in _edges)
        {
            var y = (from.Y + to.Y) / 2;
            var a = new Vector2(from.X, y);
            var b = new Vector2(to.X, y);
            var color = parent == _selected || child == _selected ? Color.Wheat : Color.CadetBlue;
            Stroke(handle, from, a, color);
            Stroke(handle, a, b, color);
            Stroke(handle, b, to, color);
            handle.DrawCircle(from, 4, color);
            handle.DrawCircle(to, 4, color);
        }
        handle.SetTransform(transform);
    }
    private static void Stroke(DrawingHandleScreen handle, Vector2 start, Vector2 end, Color color)
    {
        var pad = new Vector2(1.5f);
        handle.DrawRect(new UIBox2(Vector2.Min(start, end) - pad, Vector2.Max(start, end) + pad), color);
    }

}
