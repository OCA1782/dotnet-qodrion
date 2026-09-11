namespace Qodrion.Api.Data.Entities;

public class User
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public required string DisplayName { get; set; }
    public required string Username { get; set; }

    /// <summary>Yalnızca hash saklanır (QODR-0005); düz metin şifre asla tutulmaz.</summary>
    public required string PasswordHash { get; set; }

    public UserRole Role { get; set; } = UserRole.Viewer;
    public UserStatus Status { get; set; } = UserStatus.Active;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
