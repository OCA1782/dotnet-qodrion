using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Qodrion.Tests.Shared;

/// <summary>
/// QODR-0164 — her test SÜRECİ kendi RabbitMQ kuyruk önekini kullanır (<c>QODRION_QUEUE_PREFIX</c>).
/// Üretim kodundaki kuyruk adları sabit olduğundan eskiden testler paylaşılan kuyruklarda birbirinin
/// mesajını tüketebiliyor, eşzamanlı iki koşu (veya `-m:1` olmadan üç test projesi) çakışıyordu.
/// Modül başlatıcı, üretim assembly'leri kuyruk adlarını hesaplamadan ÖNCE çalışır. Önek zaten verilmişse dokunmaz.
/// </summary>
internal static class QueueIsolation
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("QODRION_QUEUE_PREFIX")))
        {
            Environment.SetEnvironmentVariable(
                "QODRION_QUEUE_PREFIX", $"t{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..6]}.");
        }
    }
}
