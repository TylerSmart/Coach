using System.Text.Json.Serialization;

namespace App.Core.Ai;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LlmProvider
{
    Ollama = 0,
    OpenAiCompatible = 1,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CoachLlmWorkflow
{
    Fast = 0,
    Reasoning = 1,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CoachAiJobType
{
    GoalArchitect = 0,
    WeeklyBrief = 1,
    ScheduleAdvice = 2,
    MorningBriefing = 3,
    EveningBriefing = 4,
    SosPepTalk = 5,
    ChatReply = 6,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CoachAiJobStatus
{
    Queued = 0,
    WaitingForLlmHost = 1,
    Processing = 2,
    Succeeded = 3,
    Failed = 4,
    Cancelled = 5,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CoachProposalType
{
    UpdateHabitTarget = 0,
    AdjustHabitWindow = 1,
    SetMinimumViable = 2,
    CreateHabit = 3,
    RescheduleBlock = 4,
    RampTargetUp = 5,
    RampTargetDown = 6,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CoachProposalStatus
{
    Pending = 0,
    Accepted = 1,
    Dismissed = 2,
}
