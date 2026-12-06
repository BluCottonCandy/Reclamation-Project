using System.Linq;
using System.Numerics;
using Content.Shared.Xenoarchaeology.Equipment;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Xenoarchaeology.Ui;

public sealed class RelicPathGraph : LayoutContainer
{
    private static readonly Vector2 Card = new(126, 34);
    private static readonly Vector2 Gap = new(14, 16);
    private readonly Dictionary<int, Button> _buttons = new();
    private readonly List<(Vector2 From, Vector2 To)> _edges = new();
    private RelicNodeInfo[] _nodes = [];
    private int? _current;
    public event Action<int>? Selected;

    public void SetNodes(RelicNodeInfo[] nodes, int? current)
    {
        if (_current == current && _nodes.SequenceEqual(nodes))
            return;

        _current = current;
        _nodes = nodes;
        RemoveAllChildren();
        _buttons.Clear();
        _edges.Clear();
        var children = nodes.ToLookup(n => n.Parent);
        var centers = new Dictionary<int, Vector2>();
        var leaf = 0;
        var maxDepth = 0;

        // Give each leaf its own column and center each parent over its children.
        float Place(RelicNodeInfo node, int depth)
        {
            maxDepth = Math.Max(maxDepth, depth);
            var branches = children[node.Id].Select(n => Place(n, depth + 1)).ToArray();
            var column = branches.Length == 0 ? leaf++ : (branches[0] + branches[^1]) / 2;
            centers[node.Id] = new(column, depth);
            return column;
        }

        foreach (var root in children[null])
            Place(root, 0);

        foreach (var node in nodes)
        {
            if (!centers.TryGetValue(node.Id, out var center))
                continue;
            Vector2 Position(Vector2 p) => new(4 + p.X * (Card.X + Gap.X), 4 + (maxDepth - p.Y) * (Card.Y + Gap.Y));
            var pos = Position(center);
            var status = node.Id == current ? "current" : node.Scanned ? "done" : node.Available ? "open" : "locked";
            var button = new Button
            {
                SetSize = Card, ToggleMode = true,
                Text = Loc.GetString("bos-relic-graph-" + status, ("id", node.Id)),
            };
            button.OnPressed += _ => Selected?.Invoke(node.Id);
            AddChild(button);
            SetPosition(button, pos);
            _buttons.Add(node.Id, button);
            if (node.Parent is {} parent)
                _edges.Add((Position(centers[parent]) + new Vector2(Card.X / 2, 0), pos + new Vector2(Card.X / 2, Card.Y)));
        }

        MinSize = new(8 + leaf * (Card.X + Gap.X) - Gap.X, 8 + maxDepth * (Card.Y + Gap.Y) + Card.Y);
    }

    public void Highlight(int id)
    {
        foreach (var (node, button) in _buttons)
            button.Pressed = node == id;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        var transform = handle.GetTransform();
        handle.SetTransform(Matrix3x2.CreateScale(UIScale) * transform);
        foreach (var (from, to) in _edges)
        {
            var y = (from.Y + to.Y) / 2;
            var a = new Vector2(from.X, y);
            var b = new Vector2(to.X, y);
            handle.DrawLine(from, a, Color.LightSteelBlue);
            handle.DrawLine(a, b, Color.LightSteelBlue);
            handle.DrawLine(b, to, Color.LightSteelBlue);
        }
        handle.SetTransform(transform);
    }
}
