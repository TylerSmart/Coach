using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<PersonalAccessToken> PersonalAccessTokens => Set<PersonalAccessToken>();

    public DbSet<McpOAuthClient> McpOAuthClients => Set<McpOAuthClient>();

    public DbSet<McpOAuthAuthorizationCode> McpOAuthAuthorizationCodes =>
        Set<McpOAuthAuthorizationCode>();

    public DbSet<McpOAuthToken> McpOAuthTokens => Set<McpOAuthToken>();

    public DbSet<UserInvite> UserInvites => Set<UserInvite>();

    public DbSet<PushVapidConfiguration> PushVapidConfigurations => Set<PushVapidConfiguration>();

    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();

    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();

    public DbSet<UserNotificationPreference> UserNotificationPreferences =>
        Set<UserNotificationPreference>();

    public DbSet<UserCoachPreferences> UserCoachPreferences => Set<UserCoachPreferences>();

    public DbSet<LifeArea> LifeAreas => Set<LifeArea>();

    public DbSet<Goal> Goals => Set<Goal>();

    public DbSet<GoalMilestone> GoalMilestones => Set<GoalMilestone>();

    public DbSet<GoalShare> GoalShares => Set<GoalShare>();

    public DbSet<RoutineStack> RoutineStacks => Set<RoutineStack>();

    public DbSet<Habit> Habits => Set<Habit>();

    public DbSet<HabitShare> HabitShares => Set<HabitShare>();

    public DbSet<HabitLog> HabitLogs => Set<HabitLog>();

    public DbSet<VacationPass> VacationPasses => Set<VacationPass>();

    public DbSet<VacationPassHabit> VacationPassHabits => Set<VacationPassHabit>();

    public DbSet<DailyCheckIn> DailyCheckIns => Set<DailyCheckIn>();

    public DbSet<DataProtectionKeyRecord> DataProtectionKeys => Set<DataProtectionKeyRecord>();

    public DbSet<CalendarConnection> CalendarConnections => Set<CalendarConnection>();

    public DbSet<IcsSubscription> IcsSubscriptions => Set<IcsSubscription>();

    public DbSet<ExternalCalendarEvent> ExternalCalendarEvents => Set<ExternalCalendarEvent>();

    public DbSet<ScheduledBlock> ScheduledBlocks => Set<ScheduledBlock>();

    public DbSet<LlmConnection> LlmConnections => Set<LlmConnection>();

    public DbSet<LlmModelConfiguration> LlmModelConfigurations => Set<LlmModelConfiguration>();

    public DbSet<LlmModelProfile> LlmModelProfiles => Set<LlmModelProfile>();

    public DbSet<LlmWorkflowAssignment> LlmWorkflowAssignments => Set<LlmWorkflowAssignment>();

    public DbSet<CoachAiJob> CoachAiJobs => Set<CoachAiJob>();

    public DbSet<WeeklyCoachingBrief> WeeklyCoachingBriefs => Set<WeeklyCoachingBrief>();

    public DbSet<CoachConversation> CoachConversations => Set<CoachConversation>();

    public DbSet<CoachMessage> CoachMessages => Set<CoachMessage>();

    public DbSet<CoachProposal> CoachProposals => Set<CoachProposal>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
