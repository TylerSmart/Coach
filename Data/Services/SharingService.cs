using App.Core.Coach;
using App.Core.Exceptions;
using App.Core.Notifications;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class SharingService(
    AppDbContext dbContext,
    INotificationService notificationService,
    ICoachRealtimeNotifier realtimeNotifier
) : ISharingService
{
    public async Task<IReadOnlyList<ShareInvitationDto>> GetPendingInvitationsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var goalInvites = await dbContext
            .GoalShares.AsNoTracking()
            .Include(s => s.Goal)
                .ThenInclude(g => g.User)
            .Include(s => s.InvitedByUser)
            .Where(s => s.UserId == userId && s.Status == ShareStatus.Pending)
            .Select(s => new ShareInvitationDto(
                s.Id,
                SharedItemType.Goal,
                s.GoalId,
                s.Goal.Title,
                s.Goal.UserId,
                s.Goal.User.Username,
                s.Role,
                null,
                s.CreatedAt
            ))
            .ToListAsync(cancellationToken);

        var habitInvites = await dbContext
            .HabitShares.AsNoTracking()
            .Include(s => s.Habit)
                .ThenInclude(h => h.User)
            .Include(s => s.InvitedByUser)
            .Where(s => s.UserId == userId && s.Status == ShareStatus.Pending)
            .Select(s => new ShareInvitationDto(
                s.Id,
                SharedItemType.Habit,
                s.HabitId,
                s.Habit.Title,
                s.Habit.UserId,
                s.Habit.User.Username,
                s.Role,
                s.Habit.SharingMode,
                s.CreatedAt
            ))
            .ToListAsync(cancellationToken);

        return goalInvites.Concat(habitInvites).OrderByDescending(i => i.InvitedAt).ToList();
    }

    public async Task<bool> RespondToInvitationAsync(
        Guid userId,
        Guid shareId,
        RespondToShareInvitationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var responder = await dbContext
            .Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        var responderName = responder?.Username ?? "A user";

        if (request.ItemType == SharedItemType.Goal)
        {
            var share =
                await dbContext
                    .GoalShares.Include(s => s.Goal)
                    .FirstOrDefaultAsync(s => s.Id == shareId, cancellationToken)
                ?? throw new NotFoundException($"Invitation '{shareId}' was not found.");

            if (share.UserId != userId)
            {
                throw new ForbiddenException(
                    "You do not have permission to respond to this invitation."
                );
            }

            if (share.Status != ShareStatus.Pending)
            {
                throw new DomainValidationException(
                    "This invitation has already been responded to.",
                    "Invitation already handled"
                );
            }

            share.Status = request.Accept ? ShareStatus.Accepted : ShareStatus.Declined;
            share.RespondedAtUtc = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);

            var actionLabel = request.Accept ? "accepted" : "declined";
            await notificationService.NotifyAsync(
                new CreateNotificationInput(
                    UserId: share.Goal.UserId,
                    Type: NotificationType.TaskActivity,
                    Title: $"{responderName} {actionLabel} your shared Goal",
                    Body: $"\"{share.Goal.Title}\"",
                    ActionUrl: "/goals",
                    DeduplicationKey: $"share-goal-resp-{share.Id:N}-{share.Status}",
                    BridgeToWebPush: true
                ),
                cancellationToken
            );

            await realtimeNotifier.NotifyUsersAsync(
                [share.Goal.UserId, userId],
                CoachRealtimeEvents.ShareInviteUpdated,
                new
                {
                    shareId,
                    itemType = SharedItemType.Goal,
                    accepted = request.Accept,
                },
                cancellationToken
            );
            await realtimeNotifier.NotifyUsersAsync(
                [share.Goal.UserId, userId],
                CoachRealtimeEvents.GoalChanged,
                new { Id = share.GoalId },
                cancellationToken
            );

            return true;
        }
        else
        {
            var share =
                await dbContext
                    .HabitShares.Include(s => s.Habit)
                    .FirstOrDefaultAsync(s => s.Id == shareId, cancellationToken)
                ?? throw new NotFoundException($"Invitation '{shareId}' was not found.");

            if (share.UserId != userId)
            {
                throw new ForbiddenException(
                    "You do not have permission to respond to this invitation."
                );
            }

            if (share.Status != ShareStatus.Pending)
            {
                throw new DomainValidationException(
                    "This invitation has already been responded to.",
                    "Invitation already handled"
                );
            }

            share.Status = request.Accept ? ShareStatus.Accepted : ShareStatus.Declined;
            share.RespondedAtUtc = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);

            var actionLabel = request.Accept ? "accepted" : "declined";
            await notificationService.NotifyAsync(
                new CreateNotificationInput(
                    UserId: share.Habit.UserId,
                    Type: NotificationType.TaskActivity,
                    Title: $"{responderName} {actionLabel} your shared Habit",
                    Body: $"\"{share.Habit.Title}\"",
                    ActionUrl: "/goals",
                    DeduplicationKey: $"share-habit-resp-{share.Id:N}-{share.Status}",
                    BridgeToWebPush: true
                ),
                cancellationToken
            );

            await realtimeNotifier.NotifyUsersAsync(
                [share.Habit.UserId, userId],
                CoachRealtimeEvents.ShareInviteUpdated,
                new
                {
                    shareId,
                    itemType = SharedItemType.Habit,
                    accepted = request.Accept,
                },
                cancellationToken
            );
            await realtimeNotifier.NotifyUsersAsync(
                [share.Habit.UserId, userId],
                CoachRealtimeEvents.HabitChanged,
                new { Id = share.HabitId },
                cancellationToken
            );

            return true;
        }
    }

    public async Task<IReadOnlyList<CollaboratorSuggestionDto>> GetCollaboratorSuggestionsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var goalUsers = await dbContext
            .GoalShares.AsNoTracking()
            .Where(s => s.UserId == userId || s.InvitedByUserId == userId)
            .Select(s =>
                s.UserId == userId
                    ? new CollaboratorSuggestionDto(
                        s.InvitedByUser.Id,
                        s.InvitedByUser.Username,
                        s.InvitedByUser.Email
                    )
                    : new CollaboratorSuggestionDto(s.User.Id, s.User.Username, s.User.Email)
            )
            .ToListAsync(cancellationToken);

        var habitUsers = await dbContext
            .HabitShares.AsNoTracking()
            .Where(s => s.UserId == userId || s.InvitedByUserId == userId)
            .Select(s =>
                s.UserId == userId
                    ? new CollaboratorSuggestionDto(
                        s.InvitedByUser.Id,
                        s.InvitedByUser.Username,
                        s.InvitedByUser.Email
                    )
                    : new CollaboratorSuggestionDto(s.User.Id, s.User.Username, s.User.Email)
            )
            .ToListAsync(cancellationToken);

        return goalUsers
            .Concat(habitUsers)
            .Where(u => u.UserId != userId)
            .GroupBy(u => u.UserId)
            .Select(g => g.First())
            .OrderBy(u => u.Username)
            .ToList();
    }

    public async Task<SharedItemMembersDto> GetGoalMembersAsync(
        Guid userId,
        Guid goalId,
        CancellationToken cancellationToken = default
    )
    {
        var goal =
            await dbContext
                .Goals.AsNoTracking()
                .Include(g => g.User)
                .Include(g => g.Shares)
                    .ThenInclude(s => s.User)
                .FirstOrDefaultAsync(g => g.Id == goalId, cancellationToken)
            ?? throw new NotFoundException($"Goal '{goalId}' was not found.");

        var isOwner = goal.UserId == userId;
        var userShare = goal.Shares.FirstOrDefault(s =>
            s.UserId == userId && s.Status == ShareStatus.Accepted
        );
        if (!isOwner && userShare is null)
        {
            throw new ForbiddenException("You do not have permission to view this goal's members.");
        }

        var accessRole =
            isOwner ? ShareAccessRole.Owner
            : userShare!.Role == ShareRole.Collaborator ? ShareAccessRole.Collaborator
            : ShareAccessRole.Viewer;

        var visibleShares = (
            isOwner ? goal.Shares : goal.Shares.Where(s => s.Status == ShareStatus.Accepted)
        )
            .OrderBy(s => s.Status)
            .ThenBy(s => s.User.Username)
            .Select(MapGoalMember)
            .ToList();

        return new SharedItemMembersDto(
            SharedItemType.Goal,
            goal.Id,
            goal.Title,
            goal.UserId,
            goal.User.Username,
            goal.User.Email,
            accessRole,
            null,
            visibleShares
        );
    }

    public async Task<SharedMemberDto> InviteToGoalAsync(
        Guid userId,
        Guid goalId,
        InviteShareMemberRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var goal =
            await dbContext
                .Goals.Include(g => g.User)
                .Include(g => g.Shares)
                    .ThenInclude(s => s.User)
                .FirstOrDefaultAsync(g => g.Id == goalId, cancellationToken)
            ?? throw new NotFoundException($"Goal '{goalId}' was not found.");

        if (goal.UserId != userId)
        {
            throw new ForbiddenException("Only the goal owner can invite members.");
        }

        var targetUser = await ResolveTargetUserAsync(
            userId,
            request.Identifier,
            cancellationToken
        );

        var existing = goal.Shares.FirstOrDefault(s => s.UserId == targetUser.Id);
        GoalShare share;
        if (existing is not null)
        {
            if (existing.Status is ShareStatus.Pending or ShareStatus.Accepted)
            {
                throw new ConflictException(
                    "This user has already been invited to this goal.",
                    "Already invited"
                );
            }

            existing.Role = request.Role;
            existing.Status = ShareStatus.Pending;
            existing.RespondedAtUtc = null;
            existing.InvitedByUserId = userId;
            share = existing;
        }
        else
        {
            share = new GoalShare
            {
                Id = Guid.NewGuid(),
                GoalId = goalId,
                UserId = targetUser.Id,
                InvitedByUserId = userId,
                Role = request.Role,
                Status = ShareStatus.Pending,
            };
            dbContext.GoalShares.Add(share);
        }

        var linkedHabitsInvited = new List<Habit>();
        if (request.IncludeLinkedHabits)
        {
            var linkedHabits = await dbContext
                .Habits.Include(h => h.Shares)
                .Where(h => h.UserId == userId && h.GoalId == goalId && !h.IsArchived)
                .ToListAsync(cancellationToken);

            foreach (var habit in linkedHabits)
            {
                var existingHabitShare = habit.Shares.FirstOrDefault(s =>
                    s.UserId == targetUser.Id
                );
                if (existingHabitShare is not null)
                {
                    if (existingHabitShare.Status == ShareStatus.Declined)
                    {
                        existingHabitShare.Role = request.Role;
                        existingHabitShare.Status = ShareStatus.Pending;
                        existingHabitShare.RespondedAtUtc = null;
                        existingHabitShare.InvitedByUserId = userId;
                        linkedHabitsInvited.Add(habit);
                    }
                    continue;
                }

                dbContext.HabitShares.Add(
                    new HabitShare
                    {
                        Id = Guid.NewGuid(),
                        HabitId = habit.Id,
                        UserId = targetUser.Id,
                        InvitedByUserId = userId,
                        Role = request.Role,
                        Status = ShareStatus.Pending,
                    }
                );
                linkedHabitsInvited.Add(habit);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var ownerName = goal.User.Username;
        await notificationService.NotifyAsync(
            new CreateNotificationInput(
                UserId: targetUser.Id,
                Type: NotificationType.TaskActivity,
                Title: $"{ownerName} invited you to a shared Goal",
                Body: $"\"{goal.Title}\" as {request.Role}. Open notifications or Goals to accept or decline.",
                ActionUrl: "/goals?invitations=1",
                DeduplicationKey: $"share-goal-inv-{share.Id:N}-{Guid.NewGuid():N}",
                BridgeToWebPush: true
            ),
            cancellationToken
        );

        foreach (var habit in linkedHabitsInvited)
        {
            await notificationService.NotifyAsync(
                new CreateNotificationInput(
                    UserId: targetUser.Id,
                    Type: NotificationType.TaskActivity,
                    Title: $"{ownerName} invited you to a shared Habit",
                    Body: $"\"{habit.Title}\" as {request.Role}. Open notifications or Goals to accept or decline.",
                    ActionUrl: "/goals?invitations=1",
                    DeduplicationKey: $"share-habit-inv-{habit.Id:N}-{targetUser.Id:N}-{Guid.NewGuid():N}",
                    BridgeToWebPush: true
                ),
                cancellationToken
            );
        }

        await realtimeNotifier.NotifyUsersAsync(
            [userId, targetUser.Id],
            CoachRealtimeEvents.ShareInviteUpdated,
            new { itemType = SharedItemType.Goal, itemId = goalId },
            cancellationToken
        );

        return new SharedMemberDto(
            share.Id,
            targetUser.Id,
            targetUser.Username,
            targetUser.Email,
            share.Role,
            share.Status,
            share.CreatedAt == default ? DateTimeOffset.UtcNow : share.CreatedAt,
            share.RespondedAtUtc
        );
    }

    public async Task<SharedMemberDto> UpdateGoalMemberRoleAsync(
        Guid userId,
        Guid goalId,
        Guid memberUserId,
        UpdateShareMemberRoleRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var goal =
            await dbContext
                .Goals.Include(g => g.Shares)
                    .ThenInclude(s => s.User)
                .FirstOrDefaultAsync(g => g.Id == goalId, cancellationToken)
            ?? throw new NotFoundException($"Goal '{goalId}' was not found.");

        if (goal.UserId != userId)
        {
            throw new ForbiddenException("Only the goal owner can update member roles.");
        }

        var share =
            goal.Shares.FirstOrDefault(s => s.UserId == memberUserId)
            ?? throw new NotFoundException("Member was not found on this goal.");

        share.Role = request.Role;
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUsersAsync(
            [userId, memberUserId],
            CoachRealtimeEvents.GoalChanged,
            new { Id = goalId },
            cancellationToken
        );

        return MapGoalMember(share);
    }

    public async Task<bool> RemoveGoalMemberAsync(
        Guid userId,
        Guid goalId,
        Guid memberUserId,
        CancellationToken cancellationToken = default
    )
    {
        var goal = await dbContext
            .Goals.Include(g => g.Shares)
            .FirstOrDefaultAsync(g => g.Id == goalId, cancellationToken);
        if (goal is null)
        {
            return false;
        }

        if (goal.UserId != userId)
        {
            throw new ForbiddenException("Only the goal owner can remove members.");
        }

        var share = goal.Shares.FirstOrDefault(s => s.UserId == memberUserId);
        if (share is null)
        {
            return false;
        }

        dbContext.GoalShares.Remove(share);
        await UnlinkMemberHabitsFromGoalAsync(goalId, memberUserId, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUsersAsync(
            [userId, memberUserId],
            CoachRealtimeEvents.ShareInviteUpdated,
            new { itemType = SharedItemType.Goal, itemId = goalId },
            cancellationToken
        );
        await realtimeNotifier.NotifyUsersAsync(
            [userId, memberUserId],
            CoachRealtimeEvents.GoalChanged,
            new { Id = goalId },
            cancellationToken
        );

        return true;
    }

    public async Task<bool> LeaveGoalAsync(
        Guid userId,
        Guid goalId,
        CancellationToken cancellationToken = default
    )
    {
        var goal = await dbContext
            .Goals.Include(g => g.Shares)
            .FirstOrDefaultAsync(g => g.Id == goalId, cancellationToken);
        if (goal is null)
        {
            return false;
        }

        if (goal.UserId == userId)
        {
            throw new DomainValidationException(
                "The goal owner cannot leave their own goal. Delete it instead.",
                "Owner cannot leave"
            );
        }

        var share = goal.Shares.FirstOrDefault(s =>
            s.UserId == userId && s.Status is ShareStatus.Pending or ShareStatus.Accepted
        );
        if (share is null)
        {
            return false;
        }

        dbContext.GoalShares.Remove(share);
        await UnlinkMemberHabitsFromGoalAsync(goalId, userId, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUsersAsync(
            [goal.UserId, userId],
            CoachRealtimeEvents.ShareInviteUpdated,
            new { itemType = SharedItemType.Goal, itemId = goalId },
            cancellationToken
        );
        await realtimeNotifier.NotifyUsersAsync(
            [goal.UserId, userId],
            CoachRealtimeEvents.GoalChanged,
            new { Id = goalId },
            cancellationToken
        );

        return true;
    }

    public async Task<SharedItemMembersDto> GetHabitMembersAsync(
        Guid userId,
        Guid habitId,
        CancellationToken cancellationToken = default
    )
    {
        var habit =
            await dbContext
                .Habits.AsNoTracking()
                .Include(h => h.User)
                .Include(h => h.Shares)
                    .ThenInclude(s => s.User)
                .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken)
            ?? throw new NotFoundException($"Habit '{habitId}' was not found.");

        var isOwner = habit.UserId == userId;
        var userShare = habit.Shares.FirstOrDefault(s =>
            s.UserId == userId && s.Status == ShareStatus.Accepted
        );
        if (!isOwner && userShare is null)
        {
            throw new ForbiddenException(
                "You do not have permission to view this habit's members."
            );
        }

        var accessRole =
            isOwner ? ShareAccessRole.Owner
            : userShare!.Role == ShareRole.Collaborator ? ShareAccessRole.Collaborator
            : ShareAccessRole.Viewer;

        var visibleShares = (
            isOwner ? habit.Shares : habit.Shares.Where(s => s.Status == ShareStatus.Accepted)
        )
            .OrderBy(s => s.Status)
            .ThenBy(s => s.User.Username)
            .Select(MapHabitMember)
            .ToList();

        return new SharedItemMembersDto(
            SharedItemType.Habit,
            habit.Id,
            habit.Title,
            habit.UserId,
            habit.User.Username,
            habit.User.Email,
            accessRole,
            habit.SharingMode,
            visibleShares
        );
    }

    public async Task<SharedMemberDto> InviteToHabitAsync(
        Guid userId,
        Guid habitId,
        InviteShareMemberRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var habit =
            await dbContext
                .Habits.Include(h => h.User)
                .Include(h => h.Shares)
                    .ThenInclude(s => s.User)
                .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken)
            ?? throw new NotFoundException($"Habit '{habitId}' was not found.");

        if (habit.UserId != userId)
        {
            throw new ForbiddenException("Only the habit owner can invite members.");
        }

        var targetUser = await ResolveTargetUserAsync(
            userId,
            request.Identifier,
            cancellationToken
        );

        var existing = habit.Shares.FirstOrDefault(s => s.UserId == targetUser.Id);
        HabitShare share;
        if (existing is not null)
        {
            if (existing.Status is ShareStatus.Pending or ShareStatus.Accepted)
            {
                throw new ConflictException(
                    "This user has already been invited to this habit.",
                    "Already invited"
                );
            }

            existing.Role = request.Role;
            existing.Status = ShareStatus.Pending;
            existing.RespondedAtUtc = null;
            existing.InvitedByUserId = userId;
            share = existing;
        }
        else
        {
            share = new HabitShare
            {
                Id = Guid.NewGuid(),
                HabitId = habitId,
                UserId = targetUser.Id,
                InvitedByUserId = userId,
                Role = request.Role,
                Status = ShareStatus.Pending,
            };
            dbContext.HabitShares.Add(share);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        await notificationService.NotifyAsync(
            new CreateNotificationInput(
                UserId: targetUser.Id,
                Type: NotificationType.TaskActivity,
                Title: $"{habit.User.Username} invited you to a shared Habit",
                Body: $"\"{habit.Title}\" as {request.Role}. Open notifications or Goals to accept or decline.",
                ActionUrl: "/goals?invitations=1",
                DeduplicationKey: $"share-habit-inv-{share.Id:N}-{Guid.NewGuid():N}",
                BridgeToWebPush: true
            ),
            cancellationToken
        );

        await realtimeNotifier.NotifyUsersAsync(
            [userId, targetUser.Id],
            CoachRealtimeEvents.ShareInviteUpdated,
            new { itemType = SharedItemType.Habit, itemId = habitId },
            cancellationToken
        );

        return new SharedMemberDto(
            share.Id,
            targetUser.Id,
            targetUser.Username,
            targetUser.Email,
            share.Role,
            share.Status,
            share.CreatedAt == default ? DateTimeOffset.UtcNow : share.CreatedAt,
            share.RespondedAtUtc
        );
    }

    public async Task<SharedMemberDto> UpdateHabitMemberRoleAsync(
        Guid userId,
        Guid habitId,
        Guid memberUserId,
        UpdateShareMemberRoleRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var habit =
            await dbContext
                .Habits.Include(h => h.Shares)
                    .ThenInclude(s => s.User)
                .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken)
            ?? throw new NotFoundException($"Habit '{habitId}' was not found.");

        if (habit.UserId != userId)
        {
            throw new ForbiddenException("Only the habit owner can update member roles.");
        }

        var share =
            habit.Shares.FirstOrDefault(s => s.UserId == memberUserId)
            ?? throw new NotFoundException("Member was not found on this habit.");

        share.Role = request.Role;
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUsersAsync(
            [userId, memberUserId],
            CoachRealtimeEvents.HabitChanged,
            new { Id = habitId },
            cancellationToken
        );

        return MapHabitMember(share);
    }

    public async Task<bool> RemoveHabitMemberAsync(
        Guid userId,
        Guid habitId,
        Guid memberUserId,
        CancellationToken cancellationToken = default
    )
    {
        var habit = await dbContext
            .Habits.Include(h => h.Shares)
            .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken);
        if (habit is null)
        {
            return false;
        }

        if (habit.UserId != userId)
        {
            throw new ForbiddenException("Only the habit owner can remove members.");
        }

        var share = habit.Shares.FirstOrDefault(s => s.UserId == memberUserId);
        if (share is null)
        {
            return false;
        }

        dbContext.HabitShares.Remove(share);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUsersAsync(
            [userId, memberUserId],
            CoachRealtimeEvents.ShareInviteUpdated,
            new { itemType = SharedItemType.Habit, itemId = habitId },
            cancellationToken
        );
        await realtimeNotifier.NotifyUsersAsync(
            [userId, memberUserId],
            CoachRealtimeEvents.HabitChanged,
            new { Id = habitId },
            cancellationToken
        );

        return true;
    }

    public async Task<bool> LeaveHabitAsync(
        Guid userId,
        Guid habitId,
        CancellationToken cancellationToken = default
    )
    {
        var habit = await dbContext
            .Habits.Include(h => h.Shares)
            .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken);
        if (habit is null)
        {
            return false;
        }

        if (habit.UserId == userId)
        {
            throw new DomainValidationException(
                "The habit owner cannot leave their own habit. Delete it instead.",
                "Owner cannot leave"
            );
        }

        var share = habit.Shares.FirstOrDefault(s =>
            s.UserId == userId && s.Status is ShareStatus.Pending or ShareStatus.Accepted
        );
        if (share is null)
        {
            return false;
        }

        dbContext.HabitShares.Remove(share);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUsersAsync(
            [habit.UserId, userId],
            CoachRealtimeEvents.ShareInviteUpdated,
            new { itemType = SharedItemType.Habit, itemId = habitId },
            cancellationToken
        );
        await realtimeNotifier.NotifyUsersAsync(
            [habit.UserId, userId],
            CoachRealtimeEvents.HabitChanged,
            new { Id = habitId },
            cancellationToken
        );

        return true;
    }

    public async Task<SharedItemMembersDto> UpdateHabitSharingModeAsync(
        Guid userId,
        Guid habitId,
        UpdateHabitSharingModeRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var habit =
            await dbContext
                .Habits.Include(h => h.Shares)
                .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken)
            ?? throw new NotFoundException($"Habit '{habitId}' was not found.");

        if (habit.UserId != userId)
        {
            throw new ForbiddenException("Only the habit owner can change the sharing mode.");
        }

        habit.SharingMode = request.SharingMode;
        await dbContext.SaveChangesAsync(cancellationToken);

        var recipients = habit
            .Shares.Where(s => s.Status == ShareStatus.Accepted)
            .Select(s => s.UserId)
            .Append(userId)
            .ToList();

        await realtimeNotifier.NotifyUsersAsync(
            recipients,
            CoachRealtimeEvents.HabitChanged,
            new { Id = habitId },
            cancellationToken
        );

        return await GetHabitMembersAsync(userId, habitId, cancellationToken);
    }

    private async Task<User> ResolveTargetUserAsync(
        Guid ownerUserId,
        string identifier,
        CancellationToken cancellationToken
    )
    {
        var trimmed = identifier.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new DomainValidationException(
                "Enter a username or email address to invite.",
                "Invalid recipient"
            );
        }

        var normalized = trimmed.ToUpperInvariant();
        var target =
            await dbContext
                .Users.AsNoTracking()
                .FirstOrDefaultAsync(
                    u => u.NormalizedEmail == normalized || u.NormalizedUsername == normalized,
                    cancellationToken
                )
            ?? throw new NotFoundException("No user found with that username or email.");

        if (target.Id == ownerUserId)
        {
            throw new DomainValidationException(
                "You cannot share an item with yourself.",
                "Invalid recipient"
            );
        }

        return target;
    }

    private async Task UnlinkMemberHabitsFromGoalAsync(
        Guid goalId,
        Guid memberUserId,
        CancellationToken cancellationToken
    )
    {
        var personalHabits = await dbContext
            .Habits.Where(h => h.UserId == memberUserId && h.GoalId == goalId)
            .ToListAsync(cancellationToken);
        foreach (var h in personalHabits)
        {
            h.GoalId = null;
        }
    }

    private static SharedMemberDto MapGoalMember(GoalShare s) =>
        new(
            s.Id,
            s.UserId,
            s.User.Username,
            s.User.Email,
            s.Role,
            s.Status,
            s.CreatedAt,
            s.RespondedAtUtc
        );

    private static SharedMemberDto MapHabitMember(HabitShare s) =>
        new(
            s.Id,
            s.UserId,
            s.User.Username,
            s.User.Email,
            s.Role,
            s.Status,
            s.CreatedAt,
            s.RespondedAtUtc
        );
}
