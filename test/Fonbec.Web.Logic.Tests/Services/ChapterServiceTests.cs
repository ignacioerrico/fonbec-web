using FluentAssertions;
using Fonbec.Web.DataAccess.Constants;
using Fonbec.Web.DataAccess.DataModels.Chapters;
using Fonbec.Web.DataAccess.Entities;
using Fonbec.Web.DataAccess.Repositories;
using Fonbec.Web.Logic.Constants;
using Fonbec.Web.Logic.Services;
using NSubstitute;
using Fonbec.Web.Logic.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Fonbec.Web.Logic.Models.Chapters.Input;
using Fonbec.Web.DataAccess.DataModels.Chapters.Input;
using Mapster;

namespace Fonbec.Web.Logic.Tests.Services;

public class ChapterServiceTests
{
    private readonly IChapterRepository _chapterRepository;
    private readonly ChapterService _chapterService;

    public ChapterServiceTests()
    {
        _chapterRepository = Substitute.For<IChapterRepository>();
        var userRepository = Substitute.For<IUserRepository>();
        userRepository.GetUserClaimsOfTypeAsync(Arg.Any<string>())
            .Returns([]);
        _chapterService = CreateService(userRepository);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SenderCacheChangesOnlyAfterSuccessfulDatabaseSave(bool succeeds)
    {
        var domains = new ProvisionedEmailDomains(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Email:ProvisionedDomains:0"] = "fonbec.org" }).Build());
        var cache = new ChapterSenderAddressProvider(domains, NullLogger<ChapterSenderAddressProvider>.Instance);
        cache.SetSenderAddress(1, "original@fonbec.org");
        var repository = Substitute.For<IChapterRepository>();
        repository.UpdateChapterAsync(Arg.Any<UpdateChapterInputDataModel>()).Returns(_ =>
        {
            cache.GetSenderAddress(1).Should().Be("original@fonbec.org");
            if (!succeeds)
            {
                throw new InvalidOperationException("Database save failed");
            }

            return 1;
        });
        var service = new ChapterService(repository, Substitute.For<IUserRepository>(), domains, cache,
            NullLogger<ChapterService>.Instance);
        TypeAdapterConfig.GlobalSettings.Scan(typeof(ChapterService).Assembly);
        var save = () => service.UpdateChapterAsync(new UpdateChapterInputModel(1, "Chapter", "", 1,
            "updated", "fonbec.org"));

        if (succeeds)
        {
            (await save()).AnyAffectedRows.Should().BeTrue();
            cache.GetSenderAddress(1).Should().Be("updated@fonbec.org");
        }
        else
        {
            await save.Should().ThrowAsync<InvalidOperationException>();
            cache.GetSenderAddress(1).Should().Be("original@fonbec.org");
        }
    }

    [Fact]
    public async Task InvalidSenderDoesNotReachDatabase()
    {
        var result = await _chapterService.CreateChapterAsync(new CreateChapterInputModel(
            "Chapter", "", 1, "documents", "other.org"));

        result.Errors.Should().Contain("SenderEmailAddressInvalid");
        await _chapterRepository.DidNotReceive().CreateChapterAsync(Arg.Any<CreateChapterInputDataModel>());
    }

    [Fact]
    public async Task CacheSynchronizationFailureReloadsTheCommittedAddress()
    {
        var domains = new ProvisionedEmailDomains(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Email:ProvisionedDomains:0"] = "fonbec.org" }).Build());
        var cache = Substitute.For<IChapterSenderAddressProvider>();
        var calls = 0;
        cache.When(provider => provider.SetSenderAddress(1, "updated@fonbec.org"))
            .Do(_ =>
            {
                if (++calls == 1)
                {
                    throw new InvalidOperationException("Cache synchronization failed");
                }
            });
        _chapterRepository.UpdateChapterAsync(Arg.Any<UpdateChapterInputDataModel>()).Returns(1);
        _chapterRepository.GetSenderAddressesAsync().Returns(
            new Dictionary<int, string> { [1] = "updated@fonbec.org" });
        var service = new ChapterService(_chapterRepository, Substitute.For<IUserRepository>(),
            domains, cache, NullLogger<ChapterService>.Instance);
        TypeAdapterConfig.GlobalSettings.Scan(typeof(ChapterService).Assembly);

        var result = await service.UpdateChapterAsync(new UpdateChapterInputModel(
            1, "Chapter", "", 1, "updated", "fonbec.org"));

        result.AnyAffectedRows.Should().BeTrue();
        await _chapterRepository.Received(1).GetSenderAddressesAsync();
        cache.Received(2).SetSenderAddress(1, "updated@fonbec.org");
    }

    [Fact]
    public async Task GetChapterNameAsync_Returns_ChapterName_When_Found()
    {
        // Arrange
        const int chapterId = 1;
        const string expectedName = "Test Chapter";
        _chapterRepository.GetChapterNameAsync(chapterId).Returns(expectedName);

        // Act
        var result = await _chapterService.GetChapterNameAsync(chapterId);

        // Assert
        result.Should().Be(expectedName);
    }

    [Fact]
    public async Task GetChapterNameAsync_Returns_Null_When_NotFound()
    {
        // Arrange
        const int chapterId = 2;
        _chapterRepository.GetChapterNameAsync(chapterId).Returns((string?)null);

        // Act
        var result = await _chapterService.GetChapterNameAsync(chapterId);

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public async Task GetChaptersForAdminListAsync_GroupsStaffByRole_AndAttachesCounts()
    {
        var auditable = new Chapter
        {
            SenderEmailAddress = "notifications@fonbec.org",
            Notes = "nota",
            CreatedBy = new FonbecWebUser { FirstName = "Ada", LastName = "Lovelace" },
        };
        _chapterRepository.GetAllChaptersAsync().Returns(
        [
            new AllChaptersDataModel(auditable)
            {
                ChapterId = 1,
                ChapterName = "Norte",
                SenderEmailAddress = "notifications@fonbec.org",
                IsChapterActive = true,
            },
            new AllChaptersDataModel(auditable)
            {
                ChapterId = 2,
                ChapterName = "Sur",
                SenderEmailAddress = "notifications@fonbec.org",
                IsChapterActive = true,
            },
        ]);
        _chapterRepository.GetChapterDirectoryAsync().Returns(new ChapterDirectoryDataModel
        {
            Staff =
            [
                Member(1, 20, FonbecRole.Uploader, "Nico", "Bazan", "   ", hasLinkedStudents: true),
                Member(1, 11, FonbecRole.Manager, "Ana", "Zapata", "111", nickName: "   "),
                Member(1, 10, FonbecRole.Manager, "Luis", "Alvarez", null, nickName: "Lucho"),
                Member(1, 40, FonbecRole.Reviewer, "Eva", "Ruiz", "555"),
                Member(1, 99, FonbecRole.Admin, "No", "Mostrar", null),
                Member(2, 16, FonbecRole.Manager, "Sur", "Jefe", "777"),
            ],
            StudentCounts = new Dictionary<int, int> { [1] = 4 },
            SponsorCounts = new Dictionary<int, int> { [1] = 2, [2] = 1 },
        });
        var userRepository = Substitute.For<IUserRepository>();
        userRepository.GetUserClaimsOfTypeAsync(FonbecGrants.ClaimType).Returns(new Dictionary<int, string>
        {
            [10] = DocumentPermission.DigitalImprovement,
            [20] = DocumentPermission.DigitalImprovement,
        });
        var chapterService = CreateService(userRepository);

        var chapters = await chapterService.GetChaptersForAdminListAsync();

        var north = chapters.Single(chapter => chapter.ChapterId == 1);
        north.Managers.Select(person => person.UserId).Should().Equal(10, 11);
        north.Managers[0].CanImproveImages.Should().BeTrue();
        north.Managers[1].CanImproveImages.Should().BeFalse();
        north.Managers[0].PhoneNumber.Should().BeNull();
        north.Managers[0].NickName.Should().Be("Lucho");
        north.Managers[1].PhoneNumber.Should().Be("111");
        north.Managers[1].NickName.Should().BeNull();
        north.Facilitators.Should().ContainSingle();
        north.Facilitators[0].UserId.Should().Be(20);
        north.Facilitators[0].PhoneNumber.Should().BeNull();
        north.Facilitators[0].HasLinkedStudents.Should().BeTrue();
        north.Facilitators[0].CanImproveImages.Should().BeFalse();
        north.Reviewers.Should().ContainSingle().Which.UserId.Should().Be(40);
        north.Reviewers[0].CanImproveImages.Should().BeFalse();
        north.StudentCount.Should().Be(4);
        north.SponsorCount.Should().Be(2);

        var south = chapters.Single(chapter => chapter.ChapterId == 2);
        south.Managers.Should().ContainSingle().Which.UserId.Should().Be(16);
        south.Facilitators.Should().BeEmpty();
        south.Reviewers.Should().BeEmpty();
        south.StudentCount.Should().Be(0);
        south.SponsorCount.Should().Be(1);
    }

    private static ChapterStaffMemberDataModel Member(
        int chapterId,
        int userId,
        string role,
        string firstName,
        string lastName,
        string? phone,
        bool hasLinkedStudents = false,
        string? nickName = null) =>
        new()
        {
            ChapterId = chapterId,
            UserId = userId,
            Role = role,
            FirstName = firstName,
            LastName = lastName,
            NickName = nickName,
            Email = $"{firstName}@fonbec.org",
            PhoneNumber = phone,
            IsActive = true,
            CanBeLockedOut = true,
            HasLinkedStudents = hasLinkedStudents,
        };

    private ChapterService CreateService(IUserRepository users)
    {
        var domains = new ProvisionedEmailDomains(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Email:ProvisionedDomains:0"] = "fonbec.org" }).Build());
        return new ChapterService(_chapterRepository, users, domains,
            new ChapterSenderAddressProvider(domains, NullLogger<ChapterSenderAddressProvider>.Instance),
            NullLogger<ChapterService>.Instance);
    }
}