using ReunionLiterary.Data.Services;

namespace ReunionLiterary.UI.Model;

/// <summary>
/// A drag in progress (F-13). Dragging uses pointer events handled in C#, not HTML5 drag-drop, which the app
/// hosts' web views break (Phase 0): a mouse sends pointer events to whatever is under it, so each row's drop
/// zones report where the node would land. Touch sends every event to the starting element instead, so touch
/// devices use the move buttons.
/// </summary>
public sealed class DragState
{
    /// <summary>The node being dragged, or null.</summary>
    public NodeSnapshot? Dragged { get; private set; }

    /// <summary>The row and zone under the pointer, if any.</summary>
    public (Guid Target, DropPosition Position)? Hover { get; private set; }

    public bool IsDragging => Dragged is not null;

    /// <summary>Starts dragging <paramref name="node"/>; pointers other than a mouse or pen are ignored.</summary>
    public bool Start(NodeSnapshot node, string pointerType)
    {
        if (pointerType == "touch")
        {
            return false;
        }

        Dragged = node;
        Hover = null;
        return true;
    }

    public void Over(Guid target, DropPosition position)
    {
        if (Dragged is not null)
        {
            Hover = (target, position);
        }
    }

    /// <summary>Ends the drag and returns the node that was dragged (null if none).</summary>
    public NodeSnapshot? End()
    {
        var dragged = Dragged;
        Dragged = null;
        Hover = null;
        return dragged;
    }

    /// <summary>The CSS class of a drop zone: shown while hovered, red when the structure refuses the drop (F-13.3).</summary>
    public string ZoneClass(UniverseModel model, NodeSnapshot target, DropPosition position)
    {
        if (Dragged is null || Hover is not { } h || h.Target != target.NodeId || h.Position != position)
        {
            return "";
        }

        return model.MoveFor(Dragged, target, position) is null ? "drop-invalid" : "drop-valid";
    }
}
