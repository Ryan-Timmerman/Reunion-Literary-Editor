using ReunionLiterary.Core.Access;

namespace ReunionLiterary.Data.Services;

/// <summary>One current grant of a universe, with its audience named (W-03).</summary>
public sealed record GrantInfo(
    Guid Id, GrantAudienceType AudienceType, Guid? AudienceId, string AudienceName, UniverseRole Role, bool IsAdminSelfGrant, DateTime GrantedAt, Guid GrantedBy);

/// <summary>A universe's sharing: its owner, its current grants and the label admins see (W-03, Q-12).</summary>
/// <summary>A person who can be picked as the audience of a grant or the new owner.</summary>
public sealed record PersonInfo(Guid Id, string DisplayName);

public sealed record UniverseSharing(Guid UniverseId, Guid OwnerUserId, string OwnerName, string? AdminLabel, IReadOnlyList<GrantInfo> Grants);

/// <summary>One row of the access audit log (W-03.6): a grant as it was, with when it started and ended.</summary>
public sealed record GrantHistoryEntry(
    Guid Id, GrantAudienceType AudienceType, Guid? AudienceId, string AudienceName, UniverseRole Role,
    bool IsAdminSelfGrant, DateTime ValidFrom, DateTime? ValidTo, Guid EditedBy, string EditedByName);

/// <summary>Why a user has the access they have (W-03.7): the effective role and a sentence per fact.</summary>
public sealed record AccessExplanation(Guid UserId, string UserName, UniverseRole Role, AccessSource Source, IReadOnlyList<string> Lines);

/// <summary>A group, with how many members it has and the current user's place in it.</summary>
public sealed record GroupInfo(Guid Id, string Name, string Description, int MemberCount, GroupRole? MyRole);

/// <summary>One member of a group.</summary>
public sealed record GroupMemberInfo(Guid UserId, string DisplayName, GroupRole Role, DateTime Since);

/// <summary>A group and the role an invite gives in it (W-02.4).</summary>
public sealed record GroupAssignment(Guid GroupId, GroupRole Role);

/// <summary>An invite or password-reset link as listed. The token itself is shown once, when it is created.</summary>
public sealed record InviteInfo(
    Guid Id, Entities.InviteKind Kind, Guid? TargetUserId, IReadOnlyList<GroupAssignment> Groups, DateTime ExpiresAt, DateTime CreatedAt,
    Guid CreatedBy, DateTime? UsedAt, Guid? UsedBy);

/// <summary>A newly made invite and the one-time token that goes in its link.</summary>
public sealed record CreatedInvite(InviteInfo Invite, string Token);

/// <summary>A universe as an administrator sees it (W-03.6): metadata only, never content.</summary>
public sealed record AdminUniverseInfo(
    Guid Id, string? AdminLabel, Guid OwnerUserId, string OwnerName, DateTime CreatedAt, DateTime? ArchivedAt, IReadOnlyList<GrantInfo> Grants);

/// <summary>A user as an administrator sees them.</summary>
public sealed record UserInfo(Guid Id, string DisplayName, DateTime CreatedAt, IReadOnlyList<string> Groups);

/// <summary>One universe a user can reach, for the per-user access report (W-03.7).</summary>
public sealed record UserAccessEntry(Guid UniverseId, string? AdminLabel, UniverseRole Role, string OwnerName);

/// <summary>One row of the membership history in the audit log.</summary>
public sealed record MembershipHistoryEntry(
    Guid GroupId, string GroupName, Guid UserId, string UserName, GroupRole Role, DateTime ValidFrom, DateTime? ValidTo, Guid EditedBy, string EditedByName);

/// <summary>One change of a universe's owner (W-03.1), for the audit (W-03.6).</summary>
public sealed record OwnerChangeEntry(
    Guid Id, string PreviousOwnerName, string NewOwnerName, Guid ChangedBy, string ChangedByName, DateTime ChangedAt, bool IsAdminSelfGrant);
