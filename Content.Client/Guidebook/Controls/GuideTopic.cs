using System.Diagnostics.CodeAnalysis;
using Content.Client.Guidebook.Richtext;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Guidebook.Controls;

[UsedImplicitly]
public sealed class GuideTopic : Button, IDocumentTag
{
    public bool TryParseTag(Dictionary<string, string> args, [NotNullWhen(true)] out Control? control)
    {
        control = null;
        if (!args.TryGetValue("Target", out var target) || !args.TryGetValue("Title", out var title))
            return false;

        Text = title;
        ToolTip = title;
        ClipText = true;
        HorizontalExpand = true;
        OnPressed += _ => OpenTopic(target);
        control = this;
        return true;
    }

    private void OpenTopic(string target)
    {
        for (Control? parent = Parent; parent != null; parent = parent.Parent)
        {
            if (parent is not GuidebookWindow book)
                continue;

            book.HandleClick(target);
            return;
        }
    }
}
