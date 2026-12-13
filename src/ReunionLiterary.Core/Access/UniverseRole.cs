namespace ReunionLiterary.Core.Access;

/// <summary>
/// A user's effective role in a universe (W-03, <c>UniverseAccess.Role</c>). Stored as integers,
/// so never renumber. Higher values include everything lower values allow.
/// </summary>
public enum UniverseRole
{
    None = 0,
    Viewer = 1,
    Editor = 2,
    Manager = 3,
    Owner = 4,
}
