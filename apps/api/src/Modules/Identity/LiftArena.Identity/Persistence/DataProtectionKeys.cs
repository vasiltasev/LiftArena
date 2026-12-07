using System.Xml.Linq;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Identity.Persistence;

/// <summary>One key of ASP.NET Data Protection's key ring (an XML document), stored in the database.</summary>
internal sealed class DataProtectionKey : Entity, INotTenantScoped
{
    public DataProtectionKey(string friendlyName, string xml)
    {
        FriendlyName = friendlyName;
        Xml = xml;
    }

    public string FriendlyName { get; private set; }

    public string Xml { get; private set; }
}

/// <summary>
/// Where Data Protection keeps its keys. Confirmation and reset tokens are signed with them; the worker creates tokens
/// (in the email handlers) and the API checks them, possibly on other machines, so every instance must share the same
/// keys. Storing them in the database shares them with no extra infrastructure (Microsoft's EF store would add a table
/// that breaks this project's conventions: integer IDs, no audit columns). In Azure they get encrypted with Key Vault (#12).
/// </summary>
internal sealed class DatabaseXmlRepository(IServiceScopeFactory scopes) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>();
        return db.DataProtectionKeys.AsNoTracking().Select(k => k.Xml).ToList().Select(XElement.Parse).ToList();
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>();
        db.DataProtectionKeys.Add(new DataProtectionKey(friendlyName, element.ToString(SaveOptions.DisableFormatting)));
        db.SaveChanges();
    }
}
