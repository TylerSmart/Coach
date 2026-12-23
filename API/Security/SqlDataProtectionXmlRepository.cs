using System.Xml.Linq;
using App.Data;
using App.Data.Entities;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.EntityFrameworkCore;

namespace App.API.Security;

public sealed class SqlDataProtectionXmlRepository(
    IServiceScopeFactory scopeFactory,
    ILogger<SqlDataProtectionXmlRepository> logger
) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var records = db
                .DataProtectionKeys.AsNoTracking()
                .Where(k => k.Xml != null)
                .OrderBy(k => k.Id)
                .ToList();

            var elements = new List<XElement>(records.Count);
            foreach (var rec in records)
            {
                if (!string.IsNullOrWhiteSpace(rec.Xml))
                {
                    elements.Add(XElement.Parse(rec.Xml));
                }
            }
            return elements;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Could not read Data Protection keys from SQL storage (falling back to empty key ring during startup)."
            );
            return [];
        }
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.DataProtectionKeys.Add(
            new DataProtectionKeyRecord
            {
                FriendlyName = friendlyName,
                Xml = element.ToString(SaveOptions.DisableFormatting),
            }
        );
        db.SaveChanges();
    }
}
