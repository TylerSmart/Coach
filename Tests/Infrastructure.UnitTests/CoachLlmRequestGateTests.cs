using App.Core.Ai;
using App.Infrastructure.Ai;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Infrastructure.UnitTests;

[TestClass]
public sealed class CoachLlmRequestGateTests
{
    private static EffectiveLlmProfileConfig CreateConfig(
        Guid connectionId,
        Guid modelId,
        int maxConcurrent = 1,
        int? dailyQuota = null
    ) =>
        new(
            ConnectionId: connectionId,
            ModelConfigurationId: modelId,
            ProfileId: Guid.NewGuid(),
            Provider: LlmProvider.Ollama,
            BaseUrl: "http://127.0.0.1:11434",
            ApiKey: null,
            ModelName: "qwen2.5:7b",
            OllamaKeepAlive: "5m",
            OllamaCpuOnly: false,
            EnableThinking: false,
            Temperature: 0.2,
            TopP: null,
            TopK: null,
            ContextWindowTokens: 8192,
            RequestTimeoutSeconds: 60,
            MaxConcurrentRequests: maxConcurrent,
            RequestsPerMinute: null,
            DailyRequestQuota: dailyQuota,
            ModelMaxConcurrentRequests: null,
            ModelRequestsPerMinute: null,
            ModelDailyRequestQuota: null
        );

    [TestMethod]
    public async Task AcquireAsync_WithConcurrencyOne_SerializesConcurrentCallers()
    {
        var gate = new CoachLlmRequestGate();
        var cfg = CreateConfig(Guid.NewGuid(), Guid.NewGuid(), maxConcurrent: 1);

        var firstHandle = await gate.AcquireAsync(cfg);
        var secondTask = gate.AcquireAsync(cfg);

        await Task.Delay(50);
        Assert.IsFalse(secondTask.IsCompleted);

        firstHandle.Dispose();
        using var secondHandle = await secondTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.IsTrue(secondTask.IsCompletedSuccessfully);
    }

    [TestMethod]
    public async Task AcquireAsync_WhenDailyQuotaExhausted_ThrowsQuotaException()
    {
        var gate = new CoachLlmRequestGate();
        var cfg = CreateConfig(Guid.NewGuid(), Guid.NewGuid(), maxConcurrent: 2, dailyQuota: 2);

        using (await gate.AcquireAsync(cfg)) { }
        using (await gate.AcquireAsync(cfg)) { }

        var ex = await Assert.ThrowsExactlyAsync<LlmHostUnavailableException>(() =>
            gate.AcquireAsync(cfg)
        );
        Assert.IsTrue(ex.IsQuotaExhausted);
    }

    [TestMethod]
    public async Task AcquireAsync_WhenRateLimitSafeguardsDisabled_AllowsRequestsBeyondDailyQuota()
    {
        var gate = new CoachLlmRequestGate();
        var cfg = CreateConfig(Guid.NewGuid(), Guid.NewGuid(), maxConcurrent: 1, dailyQuota: 1) with
        {
            EnableRateLimitSafeguards = false,
        };

        using (await gate.AcquireAsync(cfg)) { }
        using (await gate.AcquireAsync(cfg)) { }
        using (await gate.AcquireAsync(cfg)) { }
    }

    [TestMethod]
    public void GetCurrentQuotaDate_HonorsTimeZoneAndResetTimeBoundary()
    {
        // 2026-06-15 07:30 UTC = 2026-06-15 00:30 PDT (America/Los_Angeles, UTC-7)
        // Before 01:00 PDT reset -> still belongs to 2026-06-14 quota day.
        var beforeReset = new DateTimeOffset(2026, 6, 15, 7, 30, 0, TimeSpan.Zero);
        Assert.AreEqual(
            new DateOnly(2026, 6, 14),
            App.Core.Ai.LlmQuotaSchedule.GetCurrentQuotaDate(
                beforeReset,
                "America/Los_Angeles",
                "01:00"
            )
        );

        // 2026-06-15 08:05 UTC = 2026-06-15 01:05 PDT -> rolled over to 2026-06-15 quota day.
        var afterReset = new DateTimeOffset(2026, 6, 15, 8, 5, 0, TimeSpan.Zero);
        Assert.AreEqual(
            new DateOnly(2026, 6, 15),
            App.Core.Ai.LlmQuotaSchedule.GetCurrentQuotaDate(
                afterReset,
                "America/Los_Angeles",
                "01:00"
            )
        );
    }
}
