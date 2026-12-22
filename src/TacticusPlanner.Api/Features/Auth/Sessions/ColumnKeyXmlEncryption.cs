using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using TacticusPlanner.Persistence.Encryption;

namespace TacticusPlanner.Api.Features.Auth.Sessions;

/// <summary>Encrypts the Data Protection keys in the database with the column encryption key, which lives in Key
/// Vault: a leaked database must not hold usable keys.</summary>
public sealed class ColumnKeyXmlEncryptor(IColumnEncryptionService encryption) : IXmlEncryptor
{
    internal const string Column = "data_protection_keys.xml";

    public EncryptedXmlInfo Encrypt(XElement plaintextElement) => new(
        new XElement("encryptedKey", encryption.Encrypt(plaintextElement.ToString(SaveOptions.DisableFormatting), Column)),
        typeof(ColumnKeyXmlDecryptor));
}

/// <summary>Created by Data Protection from the type name stored with the key, hence the service provider.</summary>
public sealed class ColumnKeyXmlDecryptor(IServiceProvider services) : IXmlDecryptor
{
    public XElement Decrypt(XElement encryptedElement) => XElement.Parse(
        services.GetRequiredService<IColumnEncryptionService>().Decrypt(encryptedElement.Value, ColumnKeyXmlEncryptor.Column)!);
}
