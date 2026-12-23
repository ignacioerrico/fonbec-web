using FluentAssertions;
using Fonbec.Web.DataAccess.Entities;
using Fonbec.Web.DataAccess.Repositories;
using Fonbec.Web.Logic.Email;
using Fonbec.Web.Logic.Models.Chapters.Input;
using Fonbec.Web.Logic.Services;
using Mapster;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Fonbec.Web.DataAccess.Tests.Repositories;

public class ChapterSenderAddressTests
{
    [Fact]
    public async Task StartupBackfillsOnlyMissingSenders_IsRepeatable_AndRebuildsCache()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var factory = new Factory(connection);
        await using (var db = factory.CreateDbContext())
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TABLE Chapters (Id INTEGER PRIMARY KEY, SenderEmailAddress TEXT NULL)", cancellationToken: TestContext.Current.CancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO Chapters VALUES (1, NULL), (2, 'documents@fonbec.org'), (3, '')", cancellationToken: TestContext.Current.CancellationToken);
        }

        var domains = Domains(defaultAddress: "notifications@fonbec.org");
        var cache = Cache(domains);
        var initializer = new ChapterSenderAddressInitializer(factory, domains, cache,
            NullLogger<ChapterSenderAddressInitializer>.Instance);
        await initializer.InitializeAsync(cancellationToken: TestContext.Current.CancellationToken);
        await initializer.InitializeAsync(cancellationToken: TestContext.Current.CancellationToken);

        cache.GetSenderAddress(1).Should().Be("notifications@fonbec.org");
        cache.GetSenderAddress(2).Should().Be("documents@fonbec.org");
        cache.GetSenderAddress(3).Should().Be("notifications@fonbec.org");
        await using var verification = factory.CreateDbContext();
        (await verification.Set<Chapter>().Select(ch => ch.SenderEmailAddress).ToListAsync(cancellationToken: TestContext.Current.CancellationToken))
            .Should().BeEquivalentTo(["notifications@fonbec.org", "documents@fonbec.org", "notifications@fonbec.org"]);
        var restartedCache = Cache(domains);
        await new ChapterSenderAddressInitializer(factory, domains, restartedCache,
            NullLogger<ChapterSenderAddressInitializer>.Instance).InitializeAsync(cancellationToken: TestContext.Current.CancellationToken);
        restartedCache.GetSenderAddress(2).Should().Be("documents@fonbec.org");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("documents@removed.org")]
    public async Task StartupRejectsMissingDefaultOrRemovedDomainWithoutReplacingExistingAddress(string? address)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var factory = new Factory(connection);
        await using (var db = factory.CreateDbContext())
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TABLE Chapters (Id INTEGER PRIMARY KEY, SenderEmailAddress TEXT NULL)", cancellationToken: TestContext.Current.CancellationToken);
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Chapters VALUES (1, {address})", cancellationToken: TestContext.Current.CancellationToken);
        }

        var domains = Domains();
        var cache = Cache(domains);
        var initialize = () => new ChapterSenderAddressInitializer(factory, domains, cache,
            NullLogger<ChapterSenderAddressInitializer>.Instance).InitializeAsync(cancellationToken: TestContext.Current.CancellationToken);

        await initialize.Should().ThrowAsync<InvalidOperationException>();
        var lookup = () => cache.GetSenderAddress(1);
        lookup.Should().Throw<InvalidOperationException>();
        await using var verification = connection.CreateCommand();
        verification.CommandText = "SELECT SenderEmailAddress FROM Chapters WHERE Id = 1";
        (await verification.ExecuteScalarAsync(TestContext.Current.CancellationToken))
            .Should().Be(address is null ? DBNull.Value : address);
    }

    [Fact]
    public async Task CreateUpdateAndDeletePersistAndSynchronize_AndFailedSavePreservesBoth()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var factory = new Factory(connection);
        await using (var db = factory.CreateDbContext())
        {
            await db.Database.EnsureCreatedAsync(cancellationToken: TestContext.Current.CancellationToken);
            db.Users.Add(new FonbecWebUser
            {
                Id = 1, FirstName = "Test", LastName = "Admin", CreatedOnUtc = DateTime.UtcNow,
            });
            await db.SaveChangesAsync(cancellationToken: TestContext.Current.CancellationToken);
        }

        var domains = Domains();
        var cache = Cache(domains);
        var service = new ChapterService(new ChapterRepository(factory), Substitute.For<IUserRepository>(),
            domains, cache, NullLogger<ChapterService>.Instance);
        TypeAdapterConfig.GlobalSettings.Scan(typeof(ChapterService).Assembly);
        (await service.CreateChapterAsync(new CreateChapterInputModel("Chapter", "", 1,
            "notifications", "fonbec.org"))).AnyAffectedRows.Should().BeTrue();
        await using var verification = factory.CreateDbContext();
        var id = await verification.Set<Chapter>().Select(ch => ch.Id).SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        cache.GetSenderAddress(id).Should().Be("notifications@fonbec.org");
        (await service.UpdateChapterAsync(new UpdateChapterInputModel(id, "Chapter", "", 1,
            "documents", "fonbec.org"))).AnyAffectedRows.Should().BeTrue();
        cache.GetSenderAddress(id).Should().Be("documents@fonbec.org");

        var failedSave = () => service.UpdateChapterAsync(new UpdateChapterInputModel(id, "Chapter", "", 999,
            "must-not-persist", "fonbec.org"));
        await failedSave.Should().ThrowAsync<DbUpdateException>();
        cache.GetSenderAddress(id).Should().Be("documents@fonbec.org");
        (await verification.Set<Chapter>().Select(ch => ch.SenderEmailAddress).SingleAsync(cancellationToken: TestContext.Current.CancellationToken))
            .Should().Be("documents@fonbec.org");

        (await service.DeleteChapterAsync(id)).AnyAffectedRows.Should().BeTrue();
        var deleted = () => cache.GetSenderAddress(id);
        deleted.Should().Throw<InvalidOperationException>();
        (await verification.Set<Chapter>().ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Should().BeEmpty();
    }

    private static ProvisionedEmailDomains Domains(string? defaultAddress = null) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:ProvisionedDomains:0"] = "fonbec.org",
            ["Email:DefaultSenderAddress"] = defaultAddress,
        }).Build());

    private static ChapterSenderAddressProvider Cache(ProvisionedEmailDomains domains) =>
        new(domains, NullLogger<ChapterSenderAddressProvider>.Instance);

    private sealed class Factory(SqliteConnection connection) : IDbContextFactory<FonbecWebDbContext>
    {
        public FonbecWebDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<FonbecWebDbContext>().UseSqlite(connection).Options);
    }
}