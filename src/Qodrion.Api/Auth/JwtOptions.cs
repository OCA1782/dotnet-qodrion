namespace Qodrion.Api.Auth;

public class JwtOptions
{
    public const string SectionName = "Jwt";

    public required string Issuer { get; set; }
    public required string Secret { get; set; }
    public int ExpiryMinutes { get; set; } = 60;

    /// <summary>"Beni Hatırla" ile giriş yapıldığında kullanılan uzun ömürlü token süresi.</summary>
    public int RememberMeExpiryDays { get; set; } = 30;
}
