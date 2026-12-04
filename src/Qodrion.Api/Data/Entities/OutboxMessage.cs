namespace Qodrion.Api.Data.Entities;

/// <summary>
/// QODR-0160 — transactional outbox. RabbitMQ'ya gidecek mesajlar önce burada
/// DAYANIKLI olarak saklanır; <c>OutboxDispatcher</c> broker'a başarıyla
/// (publisher confirm ile) teslim edince satırı SİLER. Broker erişilemezse
/// mesaj kaybolmaz: üstel geri çekilmeyle yeniden denenir.
///
/// Güvenlik: mesajlar kimlik doğrulamalı Git URL'si (token) taşıyabilir ve
/// "token DB'ye düz metin yazılmaz" ilkesi geçerlidir. Bu yüzden payload
/// DataProtection ile şifrelenir (<see cref="ProtectedPayload"/>) ve satır teslimden
/// ya da vazgeçmeden sonra payload'u temizlenir.
/// </summary>
public class OutboxMessage
{
    public Guid Id { get; set; }

    /// <summary>Hedef RabbitMQ kuyruğu (RabbitMqOptions sabitleri).</summary>
    public string Queue { get; set; } = string.Empty;

    /// <summary>DataProtection ile korunmuş JSON gövde. Vazgeçilince null'lanır.</summary>
    public string? ProtectedPayload { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public int Attempts { get; set; }

    /// <summary>Bu zamandan önce yeniden denenmez (geri çekilme).</summary>
    public DateTime NextAttemptAtUtc { get; set; }

    public string? LastError { get; set; }

    /// <summary>QODR-0165 — isteği başlatan korelasyon kimliği; mesaj başlığına (<c>x-correlation-id</c>) yazılır.</summary>
    public string? CorrelationId { get; set; }

    /// <summary>Azami deneme aşılınca set edilir; satır teşhis için kalır, payload silinir.</summary>
    public DateTime? AbandonedAtUtc { get; set; }
}
