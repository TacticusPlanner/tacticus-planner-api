using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;

namespace TacticusPlanner.Persistence.Encryption;

/// <summary>Encrypts the Data Protection keys in the database with the column encryption key, which lives in Key
/// Vault: a leaked database must not hold usable keys.</summary>
public sealed class ColumnKeyXmlEncryptor(IColumnEncryptionService encryption) : IXmlEncryptor
{
    internal const string Column = "data_protection_keys.xml";

    public EncryptedXmlInfo Encrypt(XElement plaintextElement) => new(
        new XElement("encryptedKey", encryption.Encrypt(plaintextElement.ToString(SaveOptions.DisableFormatting), Column)),
        typeof(ColumnKeyXmlDecryptor));
}
