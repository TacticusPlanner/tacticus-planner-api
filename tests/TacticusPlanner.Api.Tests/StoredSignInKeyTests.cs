using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TacticusPlanner.Persistence.Encryption;

namespace TacticusPlanner.Api.Tests;

/// <summary>Keys already in the database must stay readable (<c>sign-in-sessions</c>): each names the class that decrypts
/// it, and losing them signs every player out.</summary>
public sealed class StoredSignInKeyTests
{
    /// <summary>Protected with the key in <c>Fixtures/data-protection-key.xml</c>, a row the API wrote.</summary>
    private const string StoredValue =
        "CfDJ8AvQe_ApD_1PtQC0cGJgyoM9bE22C7xmHmZWiX1L9eEDw1JrceOivzTMslELUNFuOOJqApgtZigNT-a2-L8fSSFsVd-BUSuhjfSJV4O9A2JuU7IxiIdJmxUVDDVoXmCReA";

    private static readonly XElement StoredKey =
        XElement.Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "data-protection-key.xml"));

    [Fact]
    public void AKeyStoredEarlierStillReadsItsCookies() =>
        Assert.Equal("player", Provider(new MemoryRepository(StoredKey)).CreateProtector("cookie").Unprotect(StoredValue));

    [Fact]
    public void ANewKeyNamesTheSameDecryptor()
    {
        var repository = new MemoryRepository();
        Provider(repository).CreateProtector("cookie").Protect("player");

        Assert.Equal(DecryptorOf(StoredKey), DecryptorOf(Assert.Single(repository.Elements)));
    }

    private static string DecryptorOf(XElement key) =>
        key.Descendants().Attributes("decryptorType").Single().Value;

    private static IDataProtectionProvider Provider(IXmlRepository repository)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IColumnEncryptionService>(new AesGcmColumnEncryptionService(Options.Create(
            new ColumnEncryptionOptions
            {
                CurrentKeyVersion = "v1",
                Keys = { ["v1"] = Convert.ToBase64String([.. Enumerable.Range(1, 32).Select(value => (byte)value)]) },
            })));
        services.AddDataProtection().SetApplicationName("tacticus-planner-api");
        services.AddOptions<KeyManagementOptions>().Configure<IColumnEncryptionService>((options, encryption) =>
        {
            options.XmlRepository = repository;
            options.XmlEncryptor = new ColumnKeyXmlEncryptor(encryption);
        });
        return services.BuildServiceProvider().GetRequiredService<IDataProtectionProvider>();
    }

    private sealed class MemoryRepository(params XElement[] elements) : IXmlRepository
    {
        public List<XElement> Elements { get; } = [.. elements];

        public IReadOnlyCollection<XElement> GetAllElements() => Elements;

        public void StoreElement(XElement element, string friendlyName) => Elements.Add(element);
    }
}
