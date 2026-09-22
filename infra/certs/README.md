# infra/certs/

Kurumsal ağınızda TLS inceleme yapan bir proxy (ör. Netskope, Zscaler,
Forcepoint) varsa, container build aşamasındaki `dotnet restore`/`npm
install` gibi adımlar kurumsal kök sertifika container içinde güvenilir
olmadığı için `UntrustedRoot`/`certificate signed by unknown authority`
hatasıyla başarısız olabilir. Bu, host makinenizin (Podman/Docker VM)
sertifikayı tanıması yetmez — her container image'ının **kendi** sertifika
deposu vardır.

**QODR-0112 — kapsam genişletildi**: aynı sorun artık RUNTIME'da da
geçerli. `Qodrion.Api`/`Qodrion.Worker` container'ları çalışırken
kendileri de dışarı HTTPS çağrısı yapabiliyor (AI sağlayıcı entegrasyonu
— Anthropic/OpenAI; canlı CVE sorgusu — OSV.dev). Bu yüzden Dockerfile'lar
artık sertifikayı hem **build** hem **runtime** aşamasının güven
deposuna ekliyor — yalnızca `dotnet restore`/`npm install` için değil,
process'in kendi çalışma zamanı HTTP istemcileri için de.

## Kullanım

Kurumsal kök sertifikanızı (`.crt` veya `.pem` uzantılı, DER değil PEM
formatında) bu klasöre koyun:

```
infra/certs/your-corporate-root-ca.crt
```

Dockerfile'lar bu klasördeki sertifikaları build VE runtime aşamalarında
otomatik olarak container'ın güven deposuna ekler. Klasör boşsa
(varsayılan, committed durum) hiçbir şey değişmez — bu mekanizma
tamamen opsiyoneldir.

## Güvenlik notu

Bu klasördeki gerçek sertifika dosyaları (`*.crt`, `*.pem`) `.gitignore`
ile hariç tutulmuştur — yalnızca bu `README.md` ve `.gitkeep` repoya
commit edilir. Kurumsal sertifikanızı **asla** commit etmeyin; bu,
makineye/organizasyona özgü yerel bir yapılandırmadır.
