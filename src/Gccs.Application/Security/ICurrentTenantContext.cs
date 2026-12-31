namespace Gccs.Application.Security;

public interface ICurrentTenantContext
{
    bool CanViewSensitiveEmployeeData => false;
    bool IsBackgroundOperation => false;
    Guid TenantId { get; }
    Guid UserId { get; }
    string UserEmail { get; }
}
