using System.Xml;
using System.Xml.Linq;

namespace AICompass.Api.Services.Acquisition.Adapters;

public static class XmlSecurityHelper
{
    private const long MaxDocumentCharacters = 10_000_000;

    public static XDocument ParseSecureXml(byte[] content)
    {
        using var stream = new MemoryStream(content, writable: false);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersFromEntities = 0,
            MaxCharactersInDocument = MaxDocumentCharacters,
            IgnoreComments = true,
            IgnoreWhitespace = true,
        };

        using var reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader, LoadOptions.None);
    }
}
