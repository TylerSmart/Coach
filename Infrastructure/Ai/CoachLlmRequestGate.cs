using App.Core.Ai;

namespace App.Infrastructure.Ai;

public sealed class CoachLlmRequestGate : ICoachLlmRequestGate
{
    private readonly object _lock = new();
    private readonly Dictionary<string, GateBucketState> _states = new(StringComparer.Ordinal);

    public async Task<IDisposable> AcquireAsync(
        EffectiveLlmProfileConfig config,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(config);

        var connectionKey = $"conn:{config.ConnectionId:N}";
        var modelKey = $"model:{config.ModelConfigurationId:N}";

        GateBucketState connectionState;
        GateBucketState modelState;
        lock (_lock)
        {
            connectionState = GetOrCreateBucket(connectionKey);
            modelState = GetOrCreateBucket(modelKey);
        }

        // 1. Atomic Dual Daily Quota Check (Connection RPD + Model RPD)
        var enforceSafeguards = config.EnableRateLimitSafeguards;
        var connRpd =
            enforceSafeguards && config.DailyRequestQuota is int cRpd && cRpd > 0
                ? cRpd
                : (int?)null;
        var modelRpd =
            enforceSafeguards && config.ModelDailyRequestQuota is int mRpd && mRpd > 0
                ? mRpd
                : (int?)null;

        DateOnly? connIncrementedDay = null;
        DateOnly? modelIncrementedDay = null;

        if (connRpd.HasValue || modelRpd.HasValue)
        {
            lock (_lock)
            {
                var nowUtc = DateTimeOffset.UtcNow;
                var connToday = LlmQuotaSchedule.GetCurrentQuotaDate(
                    nowUtc,
                    config.DailyQuotaResetTimezone,
                    config.DailyQuotaResetTime
                );
                var modelToday = LlmQuotaSchedule.GetCurrentQuotaDate(
                    nowUtc,
                    config.ModelDailyQuotaResetTimezone ?? config.DailyQuotaResetTimezone,
                    config.ModelDailyQuotaResetTime ?? config.DailyQuotaResetTime
                );

                if (connRpd.HasValue)
                {
                    if (connectionState.CurrentQuotaDay != connToday)
                    {
                        connectionState.CurrentQuotaDay = connToday;
                        connectionState.RequestsToday = 0;
                    }
                    if (connectionState.RequestsToday >= connRpd.Value)
                    {
                        throw new LlmHostUnavailableException(
                            $"Daily connection request quota reached ({connectionState.RequestsToday}/{connRpd.Value}).",
                            isQuotaExhausted: true
                        );
                    }
                }

                if (modelRpd.HasValue)
                {
                    if (modelState.CurrentQuotaDay != modelToday)
                    {
                        modelState.CurrentQuotaDay = modelToday;
                        modelState.RequestsToday = 0;
                    }
                    if (modelState.RequestsToday >= modelRpd.Value)
                    {
                        throw new LlmHostUnavailableException(
                            $"Daily request quota reached for model '{config.ModelName}' ({modelState.RequestsToday}/{modelRpd.Value}).",
                            isQuotaExhausted: true
                        );
                    }
                }

                if (connRpd.HasValue)
                {
                    connectionState.RequestsToday++;
                    connIncrementedDay = connToday;
                }

                if (modelRpd.HasValue)
                {
                    modelState.RequestsToday++;
                    modelIncrementedDay = modelToday;
                }
            }
        }

        try
        {
            // 2. Dual Sliding-Window RPM Pacing
            var connRpm =
                enforceSafeguards && config.RequestsPerMinute is int cRpm && cRpm > 0
                    ? cRpm
                    : (int?)null;
            var modelRpm =
                enforceSafeguards && config.ModelRequestsPerMinute is int mRpm && mRpm > 0
                    ? mRpm
                    : (int?)null;

            if (connRpm.HasValue || modelRpm.HasValue)
            {
                while (true)
                {
                    TimeSpan delay;
                    lock (_lock)
                    {
                        var now = DateTimeOffset.UtcNow;
                        var connDelay = connRpm.HasValue
                            ? ComputeRpmDelayLocked(connectionState, connRpm.Value, now)
                            : TimeSpan.Zero;
                        var modDelay = modelRpm.HasValue
                            ? ComputeRpmDelayLocked(modelState, modelRpm.Value, now)
                            : TimeSpan.Zero;

                        delay = connDelay >= modDelay ? connDelay : modDelay;
                        if (delay <= TimeSpan.Zero)
                        {
                            if (connRpm.HasValue)
                            {
                                connectionState.RecentRequestTimestamps.Enqueue(now);
                            }
                            if (modelRpm.HasValue)
                            {
                                modelState.RecentRequestTimestamps.Enqueue(now);
                            }
                            break;
                        }
                    }

                    await Task.Delay(delay, cancellationToken);
                }
            }

            // 3. Hierarchical Concurrency Semaphores (Connection first, then optional Model cap)
            var connLimit = Math.Clamp(config.MaxConcurrentRequests, 1, 5);
            await AcquireConcurrencySlotAsync(connectionState, connLimit, cancellationToken);

            var acquiredModelSlot = false;
            if (config.ModelMaxConcurrentRequests is int mConc)
            {
                var modelLimit = Math.Clamp(mConc, 1, 5);
                try
                {
                    await AcquireConcurrencySlotAsync(modelState, modelLimit, cancellationToken);
                    acquiredModelSlot = true;
                }
                catch
                {
                    ReleaseBucket(connectionState);
                    throw;
                }
            }

            return new GateReleaser(this, connectionState, acquiredModelSlot ? modelState : null);
        }
        catch
        {
            if (connIncrementedDay.HasValue || modelIncrementedDay.HasValue)
            {
                lock (_lock)
                {
                    if (
                        connIncrementedDay.HasValue
                        && connectionState.CurrentQuotaDay == connIncrementedDay.Value
                        && connectionState.RequestsToday > 0
                    )
                    {
                        connectionState.RequestsToday--;
                    }
                    if (
                        modelIncrementedDay.HasValue
                        && modelState.CurrentQuotaDay == modelIncrementedDay.Value
                        && modelState.RequestsToday > 0
                    )
                    {
                        modelState.RequestsToday--;
                    }
                }
            }
            throw;
        }
    }

    private GateBucketState GetOrCreateBucket(string key)
    {
        if (!_states.TryGetValue(key, out var state))
        {
            state = new GateBucketState();
            _states[key] = state;
        }
        return state;
    }

    private static TimeSpan ComputeRpmDelayLocked(
        GateBucketState state,
        int rpm,
        DateTimeOffset now
    )
    {
        var windowStart = now.AddSeconds(-60);
        while (
            state.RecentRequestTimestamps.Count > 0
            && state.RecentRequestTimestamps.Peek() < windowStart
        )
        {
            state.RecentRequestTimestamps.Dequeue();
        }

        if (state.RecentRequestTimestamps.Count >= rpm)
        {
            var oldest = state.RecentRequestTimestamps.Peek();
            var required = oldest.AddSeconds(60);
            if (required > now)
            {
                return required - now;
            }
        }

        return TimeSpan.Zero;
    }

    private Task AcquireConcurrencySlotAsync(
        GateBucketState state,
        int limit,
        CancellationToken cancellationToken
    )
    {
        lock (_lock)
        {
            if (state.ActiveCount < limit)
            {
                state.ActiveCount++;
                return Task.CompletedTask;
            }

            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (cancellationToken.CanBeCanceled)
            {
                var reg = cancellationToken.Register(() =>
                {
                    lock (_lock)
                    {
                        tcs.TrySetCanceled(cancellationToken);
                    }
                });
                tcs.Task.ContinueWith(_ => reg.Dispose(), TaskScheduler.Default);
            }

            state.Waiters.Enqueue((tcs, limit));
            return tcs.Task;
        }
    }

    private void Release(GateBucketState connectionState, GateBucketState? modelState)
    {
        lock (_lock)
        {
            if (modelState is not null)
            {
                ReleaseBucketLocked(modelState);
            }
            ReleaseBucketLocked(connectionState);
        }
    }

    private void ReleaseBucket(GateBucketState state)
    {
        lock (_lock)
        {
            ReleaseBucketLocked(state);
        }
    }

    private static void ReleaseBucketLocked(GateBucketState state)
    {
        state.ActiveCount--;
        while (state.Waiters.Count > 0)
        {
            var (waiter, limit) = state.Waiters.Dequeue();
            if (waiter.Task.IsCompleted)
            {
                continue;
            }

            if (state.ActiveCount < limit)
            {
                state.ActiveCount++;
                waiter.TrySetResult();
                return;
            }

            state.Waiters.Enqueue((waiter, limit));
            return;
        }
    }

    private sealed class GateBucketState
    {
        public int ActiveCount { get; set; }
        public Queue<(TaskCompletionSource Tcs, int Limit)> Waiters { get; } = new();
        public Queue<DateTimeOffset> RecentRequestTimestamps { get; } = new();
        public DateOnly CurrentQuotaDay { get; set; }
        public int RequestsToday { get; set; }
    }

    private sealed class GateReleaser(
        CoachLlmRequestGate gate,
        GateBucketState connectionState,
        GateBucketState? modelState
    ) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                gate.Release(connectionState, modelState);
            }
        }
    }
}
