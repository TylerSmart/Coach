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
}
