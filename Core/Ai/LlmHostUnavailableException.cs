namespace App.Core.Ai;

public sealed class LlmHostUnavailableException : Exception
{
    public bool IsQuotaExhausted { get; }

    public LlmHostUnavailableException(string message, bool isQuotaExhausted = false)
        : base(message)
    {
        IsQuotaExhausted = isQuotaExhausted;
    }

    public LlmHostUnavailableException(
        string message,
        Exception innerException,
        bool isQuotaExhausted = false
    )
        : base(message, innerException)
    {
        IsQuotaExhausted = isQuotaExhausted;
    }
}
