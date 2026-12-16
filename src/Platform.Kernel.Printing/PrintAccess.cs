using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

namespace Platform.Kernel.Printing;

/// <summary>打印的准入：登录、对象可打印、持有对象声明的打印权限。Scoped。</summary>
internal sealed class PrintAccess(PrintCatalog catalog, IPermissionService permissions, ITenantContext tenantContext)
{
    public async Task<Result<PrintObjectDefinition>> AuthorizeAsync(string? objectCode, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved || tenantContext.UserId is null)
        {
            return AuthErrors.SessionExpired;
        }

        if (catalog.Find(objectCode) is not { } printObject)
        {
            return PrintErrors.ObjectNotPrintable;
        }

        if (printObject.PrintPermission is { } permission && !(await permissions.GetAsync(cancellationToken).ConfigureAwait(false)).Has(permission))
        {
            return PermErrors.FunctionDenied;
        }

        return printObject;
    }
}
