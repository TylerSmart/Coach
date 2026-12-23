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

    public DbSet<TodoItem> TodoItems => Set<TodoItem>();

    public DbSet<UserCoachPreferences> UserCoachPreferences => Set<UserCoachPreferences>();

    public DbSet<LifeArea> LifeAreas => Set<LifeArea>();

    public DbSet<Goal> Goals => Set<Goal>();

    public DbSet<GoalMilestone> GoalMilestones => Set<GoalMilestone>();

    public DbSet<RoutineStack> RoutineStacks => Set<RoutineStack>();

    public DbSet<Habit> Habits => Set<Habit>();

    public DbSet<HabitLog> HabitLogs => Set<HabitLog>();

    public DbSet<VacationPass> VacationPasses => Set<VacationPass>();

    public DbSet<VacationPassHabit> VacationPassHabits => Set<VacationPassHabit>();

    public DbSet<DailyCheckIn> DailyCheckIns => Set<DailyCheckIn>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
