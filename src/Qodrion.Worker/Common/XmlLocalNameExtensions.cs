using System.Xml.Linq;

namespace Qodrion.Worker.Common;

/// <summary>
/// QODR-0179 — XML ad uzayından BAĞIMSIZ sorgular. Klasik .NET Framework <c>.csproj</c> dosyaları
/// <c>xmlns="http://schemas.microsoft.com/developer/msbuild/2003"</c> taşır; <c>Descendants("TargetFrameworkVersion")</c> bu yüzden HİÇBİR ŞEY bulmazdı
/// (EOL framework ve WCF referansı sessizce kaçıyordu). Aynı sorun ad uzaylı <c>app.config</c>/<c>web.config</c> için de geçerlidir.
/// </summary>
public static class XmlLocalNameExtensions
{
    public static IEnumerable<XElement> DescendantsLocal(this XContainer container, string localName) =>
        container.Descendants().Where(e => e.Name.LocalName == localName);

    public static IEnumerable<XElement> DescendantsLocal(this IEnumerable<XElement> elements, string localName) =>
        elements.SelectMany(e => e.Descendants()).Where(e => e.Name.LocalName == localName);

    public static XElement? ElementLocal(this XContainer container, string localName) =>
        container.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
}
