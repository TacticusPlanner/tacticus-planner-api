using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;

namespace TacticusPlanner.Persistence.Encryption;

/// <summary>Reads what <see cref="ColumnKeyXmlEncryptor"/> wrote. Data Protection creates it from the type name stored
/// with each key, hence the service provider.</summary>
/// <remarks>That makes this class's name, namespace and assembly stored data (<c>data_protection_keys.xml</c>). Renaming
/// or moving it leaves the existing keys unreadable, which signs every player out.</remarks>
public sealed class ColumnKeyXmlDecryptor(IServiceProvider services) : IXmlDecryptor
{
    public XElement Decrypt(XElement encryptedElement) => XElement.Parse(
        services.GetRequiredService<IColumnEncryptionService>().Decrypt(encryptedElement.Value, ColumnKeyXmlEncryptor.Column)!);
}
