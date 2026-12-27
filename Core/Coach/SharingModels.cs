using System.ComponentModel.DataAnnotations;

namespace App.Core.Coach;

public sealed record SharedMemberDto(
    Guid ShareId,
    Guid UserId,
    string Username,
    string Email,
    ShareRole Role,
    ShareStatus Status,
    DateTimeOffset InvitedAt,
    DateTimeOffset? RespondedAtUtc
);

public sealed record HabitParticipantStatusDto(
    Guid UserId,
    string Username,
    ShareAccessRole AccessRole,
    HabitLogStatus? TodayStatus,
    decimal? TodayLoggedValue,
    int CurrentStreak,
    double Rolling30DayConsistency,
    bool IsOnVacationToday
);

public sealed record ShareInvitationDto(
    Guid ShareId,
    SharedItemType ItemType,
    Guid ItemId,
    string ItemTitle,
    Guid OwnerUserId,
    string OwnerUsername,
    ShareRole Role,
    HabitSharingMode? HabitSharingMode,
    DateTimeOffset InvitedAt
);

public sealed record CollaboratorSuggestionDto(Guid UserId, string Username, string Email);

public sealed record SharedItemMembersDto(
    SharedItemType ItemType,
    Guid ItemId,
    string ItemTitle,
    Guid OwnerUserId,
    string OwnerUsername,
    string OwnerEmail,
    ShareAccessRole CurrentUserRole,
    HabitSharingMode? HabitSharingMode,
    IReadOnlyList<SharedMemberDto> Members
);

public sealed record InviteShareMemberRequest(
    [Required, MaxLength(256)] string Identifier,
    ShareRole Role = ShareRole.Collaborator,
    bool IncludeLinkedHabits = false
);

public sealed record UpdateShareMemberRoleRequest(ShareRole Role);

public sealed record RespondToShareInvitationRequest(SharedItemType ItemType, bool Accept);

public sealed record UpdateHabitSharingModeRequest(HabitSharingMode SharingMode);

public interface ISharingService
{
    Task<IReadOnlyList<ShareInvitationDto>> GetPendingInvitationsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<bool> RespondToInvitationAsync(
        Guid userId,
        Guid shareId,
        RespondToShareInvitationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<CollaboratorSuggestionDto>> GetCollaboratorSuggestionsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<SharedItemMembersDto> GetGoalMembersAsync(
        Guid userId,
        Guid goalId,
        CancellationToken cancellationToken = default
    );

    Task<SharedMemberDto> InviteToGoalAsync(
        Guid userId,
        Guid goalId,
        InviteShareMemberRequest request,
        CancellationToken cancellationToken = default
    );

    Task<SharedMemberDto> UpdateGoalMemberRoleAsync(
        Guid userId,
        Guid goalId,
        Guid memberUserId,
        UpdateShareMemberRoleRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> RemoveGoalMemberAsync(
        Guid userId,
        Guid goalId,
        Guid memberUserId,
        CancellationToken cancellationToken = default
    );

    Task<bool> LeaveGoalAsync(
        Guid userId,
        Guid goalId,
        CancellationToken cancellationToken = default
    );

    Task<SharedItemMembersDto> GetHabitMembersAsync(
        Guid userId,
        Guid habitId,
        CancellationToken cancellationToken = default
    );

    Task<SharedMemberDto> InviteToHabitAsync(
        Guid userId,
        Guid habitId,
        InviteShareMemberRequest request,
        CancellationToken cancellationToken = default
    );

    Task<SharedMemberDto> UpdateHabitMemberRoleAsync(
        Guid userId,
        Guid habitId,
        Guid memberUserId,
        UpdateShareMemberRoleRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> RemoveHabitMemberAsync(
        Guid userId,
        Guid habitId,
        Guid memberUserId,
        CancellationToken cancellationToken = default
    );

    Task<bool> LeaveHabitAsync(
        Guid userId,
        Guid habitId,
        CancellationToken cancellationToken = default
    );

    Task<SharedItemMembersDto> UpdateHabitSharingModeAsync(
        Guid userId,
        Guid habitId,
        UpdateHabitSharingModeRequest request,
        CancellationToken cancellationToken = default
    );
}
