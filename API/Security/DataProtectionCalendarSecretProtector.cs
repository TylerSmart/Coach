using App.Core.Scheduling;
using Microsoft.AspNetCore.DataProtection;

namespace App.API.Security;

public sealed class DataProtectionCalendarSecretProtector(IDataProtectionProvider provider)
    : ICalendarSecretProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector(
        "Coach.CalendarSecrets.v1"
    );

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string Unprotect(string ciphertext) => _protector.Unprotect(ciphertext);
}
