using ReunionLiterary.Data.Services;

namespace ReunionLiterary.UI.Model;

/// <summary>A create button was pressed: a new node of <paramref name="Type"/> under <paramref name="Parent"/>, at the end.</summary>
public sealed record CreateRequest(NodeSnapshot Parent, NodeTypeInfo Type);
