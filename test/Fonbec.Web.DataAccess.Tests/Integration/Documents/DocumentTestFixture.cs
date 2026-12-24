using System.Security.Cryptography;
using Fonbec.Web.DataAccess.DataModels.Users;
using Fonbec.Web.DataAccess.DataModels.Users.Output;
using Fonbec.Web.DataAccess.Entities;
using Fonbec.Web.DataAccess.Entities.Enums;
using Fonbec.Web.DataAccess.Options;
using Fonbec.Web.DataAccess.Repositories;
using Fonbec.Web.Logic.Authorization;
using Fonbec.Web.Logic.Email;
using Fonbec.Web.Logic.Constants;
using Fonbec.Web.Logic.Models.Documents;
using Fonbec.Web.Logic.Models.Documents.Input;
using Fonbec.Web.Logic.Options;
using Fonbec.Web.Logic.Services;
using Fonbec.Web.Logic.Util;
using Mapster;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Fonbec.Web.DataAccess.Tests.Integration.Documents;

internal sealed class DocumentTestFixture
{
    private static readonly Lock _mappingLock = new();
    private static bool _mappingsInitialized;

    private readonly string _databaseName = Guid.NewGuid().ToString();

    public int ChapterId { get; private set; }
    public int UploaderId { get; private set; }
    public int OtherUploaderId { get; private set; }
    public int ReviewerId { get; private set; }
    public int ManagerId { get; private set; }
    public int StudentId { get; private set; }
    public int SponsorAId { get; private set; }
    public int SponsorBId { get; private set; }
    public Guid SponsorAToken { get; private set; }
    public int PlanId { get; private set; }

    // Company sponsorship scenario (kept on a separate student so sponsor-share counts elsewhere are unaffected).
    public int CompanyId { get; private set; }
    public Guid CompanyToken { get; private set; }
    public int CompanyStudentId { get; private set; }
    public int CompanyLinkedSponsorId { get; private set; }
    public Guid CompanyLinkedSponsorToken { get; private set; }
    public const string CompanyEmail = "empresa@test.com";
    public const string CompanyLinkedSponsorEmail = "linked@test.com";

    public IDbContextFactory<FonbecWebDbContext> Factory { get; private set; } = null!;
    public IDocumentRepository DocumentRepository { get; private set; } = null!;
    public IPlannedDeliveryRepository PlannedDeliveryRepository { get; private set; } = null!;
    public IDocumentService DocumentService { get; private set; } = null!;
    public IEmailMessageSender EmailSender { get; private set; } = null!;
    public IBlobStorageService BlobStorageService { get; private set; } = null!;

    private readonly Dictionary<string, (byte[] Bytes, string MimeType)> _blobs = new();

    public IReadOnlyCollection<string> UploadedBlobNames => _blobs.Keys.ToList();

    public bool BlobExists(string blobName) => _blobs.ContainsKey(blobName);

    public async Task InitializeAsync(bool includeActivePlan = true, bool grantDigitalImprovement = true)
    {
        Factory = CreateDbContextFactory();
        await SeedAsync(includeActivePlan);

        DocumentRepository = new DocumentRepository(
            Factory,
            TimeProvider.System,
            Microsoft.Extensions.Options.Options.Create(new DocumentQueueOptions()));
        EmailSender = Substitute.For<IEmailMessageSender>();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:BaseUrl"] = "https://fonbec.test",
                ["Email:From"] = "noreply@fonbec.test",
            })
            .Build();

        var pages = new List<PageAccessInfo>
        {
            new("ReviewQueue", "Review queue", ["Reviewer", "Manager"]),
        };

        var userRepository = CreateUserRepositorySubstitute(grantDigitalImprovement);
        var notificationService = new DocumentNotificationService(
            DocumentRepository,
            userRepository,
            EmailSender,
            configuration,
            NullLogger<DocumentNotificationService>.Instance,
            new EmailComposer(new ChapterEmailSettingsRepository(Factory)));
        var userService = new UserService(
            userRepository,
            Substitute.For<IPasswordGeneratorWrapper>(),
            EmailSender,
            pages);

        BlobStorageService = CreateBlobStorageSubstitute();

        var blobOptions = Microsoft.Extensions.Options.Options.Create(new BlobStorageOptions());

        EnsureMappingsInitialized();

        PlannedDeliveryRepository = new PlannedDeliveryRepository(Factory, TimeProvider.System);
        var planCompletionService = new PlanCompletionService(
            new LetterPlanProgressRepository(Factory),
            PlannedDeliveryRepository);

        DocumentService = new DocumentService(
            DocumentRepository,
            new ImmediateDocumentNotificationQueue(notificationService),
            userService,
            BlobStorageService,
            planCompletionService,
            blobOptions,
            Substitute.For<IRecipientMessageNotificationService>(),
            NullLogger<DocumentService>.Instance);
    }

    private static void EnsureMappingsInitialized()
    {
        if (_mappingsInitialized)
            return;

        lock (_mappingLock)
        {
            if (_mappingsInitialized)
                return;

            TypeAdapterConfig.GlobalSettings.Scan(typeof(DocumentService).Assembly);

            _mappingsInitialized = true;
        }
    }

    private IUserRepository CreateUserRepositorySubstitute(bool grantDigitalImprovement)
    {
        var userRepository = Substitute.For<IUserRepository>();

        ConfigureUser(UploaderId, "Uploader", ChapterId);
        ConfigureUser(ReviewerId, "Reviewer", chapterId: null);
        ConfigureUser(ManagerId, "Manager", ChapterId);
        ConfigureUser(OtherUploaderId, "Uploader", ChapterId);

        userRepository.GetChapterManagerContactsAsync(Arg.Any<int>()).Returns(
        [
            new ChapterManagerContactDataModel("manager@fonbec.test", "manager User"),
        ]);

        userRepository.GetUserClaim(Arg.Any<string>(), Arg.Any<string>())
            .Returns(callInfo =>
            {
                var claimType = callInfo.ArgAt<string>(1);
                if (claimType == FonbecGrants.ClaimType && grantDigitalImprovement)
                {
                    return DocumentPermission.DigitalImprovement;
                }

                return (string?)null;
            });

        return userRepository;

        void ConfigureUser(int userId, string role, int? chapterId) =>
            userRepository.GetUserAsync(userId).Returns(new GetUserOutputDataModel
            {
                ChapterId = chapterId,
                UserFullName = $"User {userId}",
                UserRole = role,
            });
    }

    private IBlobStorageService CreateBlobStorageSubstitute()
    {
        var blobStorage = Substitute.For<IBlobStorageService>();

        blobStorage.UploadAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var stream = callInfo.ArgAt<Stream>(0);
                var blobName = callInfo.ArgAt<string>(1);
                var mimeType = callInfo.ArgAt<string>(2);

                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                var bytes = ms.ToArray();
                _blobs[blobName] = (bytes, mimeType);

                return new UploadBlobResult
                {
                    BlobName = blobName,
                    MimeType = mimeType,
                    FileSizeBytes = bytes.LongLength,
                    Sha256 = SHA256.HashData(bytes),
                };
            });

        blobStorage.DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var blobName = callInfo.ArgAt<string>(0);
                if (!_blobs.TryGetValue(blobName, out var blob))
                {
                    return (DownloadBlobResult?)null;
                }

                return new DownloadBlobResult
                {
                    Content = new MemoryStream(blob.Bytes),
                    MimeType = blob.MimeType,
                    FileSizeBytes = blob.Bytes.LongLength,
                };
            });

        blobStorage.DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                _blobs.Remove(callInfo.ArgAt<string>(0));
                return Task.CompletedTask;
            });

        return blobStorage;
    }

    public CreateDocumentUserContext UploaderContext => new(UploaderId, "Uploader", ChapterId, null);

    public CreateDocumentUserContext OtherUploaderUserContext =>
        new(OtherUploaderId, "Uploader", ChapterId, null);

    public CreateDocumentUserContext ManagerContext => new(ManagerId, "Manager", ChapterId, null);

    public CreateDocumentUserContext AdminContext => new(UploaderId, "Admin", ChapterId, null);

    public async Task<Document> GetDocumentAsync(long documentId)
    {
        await using var db = await Factory.CreateDbContextAsync();
        return (await db.Set<Document>().FindAsync(documentId))!;
    }

    public async Task<List<DocumentPage>> GetPagesAsync(long documentId)
    {
        await using var db = await Factory.CreateDbContextAsync();
        return await db.Set<DocumentPage>()
            .Where(p => p.DocumentId == documentId)
            .OrderBy(p => p.PageNumber)
            .ToListAsync();
    }

    public async Task<DocumentQueueItem> GetQueueItemAsync(long documentId)
    {
        await using var db = await Factory.CreateDbContextAsync();
        return await db.Set<DocumentQueueItem>().SingleAsync(q => q.DocumentId == documentId);
    }

    public async Task<int> AddChapterWithStudentAsync(int chapterId, int studentId)
    {
        await using var db = await Factory.CreateDbContextAsync();
        db.Set<Chapter>().Add(new Chapter
        {
            Id = chapterId,
            Name = $"Chapter {chapterId}",
            SenderEmailAddress = "notifications@fonbec.org",
            CreatedById = UploaderId,
            CreatedOnUtc = DateTime.UtcNow,
            IsActive = true,
        });
        db.Set<Student>().Add(new Student
        {
            Id = studentId,
            FirstName = "Student",
            LastName = $"Ch{chapterId}",
            ChapterId = chapterId,
            FacilitatorId = UploaderId,
            CreatedById = UploaderId,
            CreatedOnUtc = DateTime.UtcNow,
            IsActive = true,
        });
        await db.SaveChangesAsync();
        return studentId;
    }

    public async Task<long> EnqueuePendingOtherDocumentAsync(
        int chapterId,
        int studentId,
        DateTime enqueuedAt,
        int priority = 0)
    {
        await using var db = await Factory.CreateDbContextAsync();
        var document = new OtherDocument
        {
            ChapterId = chapterId,
            StudentId = studentId,
            FileKind = FileKind.Text,
            TextContent = "fair-dequeue",
            Description = "fair-dequeue",
            DigitalImprovementStatus = DigitalImprovementStatus.NotApplicable,
            UploadedOn = enqueuedAt,
            UploadedById = UploaderId,
            Status = DocumentStatus.ReviewPending,
            RowVersion = Guid.NewGuid().ToByteArray()[..8],
        };
        db.Set<OtherDocument>().Add(document);
        await db.SaveChangesAsync();

        db.Set<DocumentQueueItem>().Add(new DocumentQueueItem
        {
            DocumentId = document.DocumentId,
            EnqueuedAt = enqueuedAt,
            Priority = priority,
        });
        await db.SaveChangesAsync();
        return document.DocumentId;
    }

    public Task<int?> GetLastServedChapterIdAsync()
    {
        return GetLastServedChapterIdCoreAsync();
    }

    private async Task<int?> GetLastServedChapterIdCoreAsync()
    {
        await using var db = await Factory.CreateDbContextAsync();
        var cursor = await db.Set<ReviewQueueCursor>()
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == ReviewQueueCursor.SingletonId);
        return cursor?.LastServedChapterId;
    }

    /// <summary>Backdates the review lock so it is considered expired (older than the lock timeout).</summary>
    public async Task ExpireReviewLockAsync(long documentId, TimeSpan age)
    {
        await using var db = await Factory.CreateDbContextAsync();
        var queueItem = await db.Set<DocumentQueueItem>().SingleAsync(q => q.DocumentId == documentId);
        queueItem.ReviewLockedAt = DateTime.UtcNow - age;
        await db.SaveChangesAsync();
    }

    /// <summary>Backdates the improvement lock so it is considered expired (older than the lock timeout).</summary>
    public async Task ExpireImprovementLockAsync(long documentId, TimeSpan age)
    {
        await using var db = await Factory.CreateDbContextAsync();
        var document = await db.Set<Document>().SingleAsync(d => d.DocumentId == documentId);
        document.ImprovementLockedAt = DateTime.UtcNow - age;
        await db.SaveChangesAsync();
    }

    private async Task SeedAsync(bool includeActivePlan)
    {
        await using var db = await Factory.CreateDbContextAsync();

        // Applies HasData seed data (rejected reasons, global document description options)
        // for the in-memory provider, which does not seed automatically.
        await db.Database.EnsureCreatedAsync();

        if (!await db.Set<ReviewQueueCursor>().AnyAsync())
        {
            db.Set<ReviewQueueCursor>().Add(new ReviewQueueCursor
            {
                Id = ReviewQueueCursor.SingletonId,
                RowVersion = [1, 0, 0, 0, 0, 0, 0, 0],
            });
            await db.SaveChangesAsync();
        }

        ChapterId = 1;
        UploaderId = 1;
        OtherUploaderId = 4;
        ReviewerId = 2;
        ManagerId = 3;
        StudentId = 1;
        SponsorAId = 1;
        SponsorBId = 2;
        SponsorAToken = Guid.NewGuid();

        var chapter = new Chapter
        {
            Id = ChapterId,
            Name = "Test Chapter",
            SenderEmailAddress = "notifications@fonbec.org",
            CreatedById = UploaderId,
            CreatedOnUtc = DateTime.UtcNow,
            IsActive = true,
        };

        var users = new[]
        {
            CreateUser(UploaderId, "uploader"),
            CreateUser(ReviewerId, "reviewer"),
            CreateUser(ManagerId, "manager"),
            CreateUser(OtherUploaderId, "otheruploader"),
        };

        var student = new Student
        {
            Id = StudentId,
            FirstName = "Maria",
            LastName = "Garcia",
            ChapterId = ChapterId,
            FacilitatorId = UploaderId,
            CreatedById = UploaderId,
            CreatedOnUtc = DateTime.UtcNow,
            IsActive = true,
        };

        var sponsorA = new Sponsor
        {
            Id = SponsorAId,
            FirstName = "John",
            LastName = "Smith",
            Email = "sponsor.a@test.com",
            ChapterId = ChapterId,
            PublicAccessToken = SponsorAToken,
            CreatedById = UploaderId,
            CreatedOnUtc = DateTime.UtcNow,
            IsActive = true,
        };

        var sponsorB = new Sponsor
        {
            Id = SponsorBId,
            FirstName = "Jane",
            LastName = "Doe",
            Email = "sponsor.b@test.com",
            ChapterId = ChapterId,
            PublicAccessToken = Guid.NewGuid(),
            CreatedById = UploaderId,
            CreatedOnUtc = DateTime.UtcNow,
            IsActive = true,
        };

        var utcNow = DateTime.UtcNow;
        var sponsorshipA = new Sponsorship
        {
            Id = 1,
            StudentId = StudentId,
            SponsorId = SponsorAId,
            StartDate = utcNow.AddYears(-1),
            CreatedById = UploaderId,
            CreatedOnUtc = utcNow,
            IsActive = true,
        };

        var sponsorshipB = new Sponsorship
        {
            Id = 2,
            StudentId = StudentId,
            SponsorId = SponsorBId,
            StartDate = utcNow.AddYears(-1),
            CreatedById = UploaderId,
            CreatedOnUtc = utcNow,
            IsActive = true,
        };

        CompanyId = 1;
        CompanyToken = Guid.NewGuid();
        CompanyStudentId = 2;
        CompanyLinkedSponsorId = 3;
        CompanyLinkedSponsorToken = Guid.NewGuid();

        var company = new Company
        {
            Id = CompanyId,
            Name = "Acme SA",
            Email = CompanyEmail,
            PublicAccessToken = CompanyToken,
            CreatedById = UploaderId,
            CreatedOnUtc = utcNow,
            IsActive = true,
        };

        var companyStudent = new Student
        {
            Id = CompanyStudentId,
            FirstName = "Empresa",
            LastName = "Becario",
            ChapterId = ChapterId,
            FacilitatorId = UploaderId,
            CreatedById = UploaderId,
            CreatedOnUtc = utcNow,
            IsActive = true,
        };

        var companyLinkedSponsor = new Sponsor
        {
            Id = CompanyLinkedSponsorId,
            FirstName = "Linked",
            LastName = "Sponsor",
            Email = CompanyLinkedSponsorEmail,
            ChapterId = ChapterId,
            PublicAccessToken = CompanyLinkedSponsorToken,
            CompanyId = CompanyId,
            CreatedById = UploaderId,
            CreatedOnUtc = utcNow,
            IsActive = true,
        };

        var companySponsorship = new Sponsorship
        {
            Id = 3,
            StudentId = CompanyStudentId,
            CompanyId = CompanyId,
            StartDate = utcNow.AddYears(-1),
            CreatedById = UploaderId,
            CreatedOnUtc = utcNow,
            IsActive = true,
        };

        db.Set<Chapter>().Add(chapter);
        db.Users.AddRange(users);
        db.Set<Company>().Add(company);
        db.Set<Student>().AddRange(student, companyStudent);
        db.Set<Sponsor>().AddRange(sponsorA, sponsorB, companyLinkedSponsor);
        db.Set<Sponsorship>().AddRange(sponsorshipA, sponsorshipB, companySponsorship);

        if (includeActivePlan)
        {
            var plan = new PlannedDelivery
            {
                Id = 1,
                ChapterId = ChapterId,
                StartsOn = utcNow.AddDays(-7),
                Completed = false,
                CreatedById = UploaderId,
                CreatedOnUtc = utcNow,
                IsActive = true,
            };
            db.Set<PlannedDelivery>().Add(plan);
            PlanId = plan.Id;
        }

        await db.SaveChangesAsync();
    }

    private static FonbecWebUser CreateUser(int id, string name) => new()
    {
        Id = id,
        UserName = name,
        NormalizedUserName = name.ToUpperInvariant(),
        Email = $"{name}@fonbec.test",
        NormalizedEmail = $"{name}@fonbec.test".ToUpperInvariant(),
        FirstName = name,
        LastName = "User",
        SecurityStamp = Guid.NewGuid().ToString(),
        ChapterId = id is 1 or 3 or 4 ? 1 : null,
    };

    /// <summary>
    /// Runs notification inline so acceptance tests can assert mail and timestamps
    /// before <see cref="IDocumentService.ApproveLetterAsync"/> returns.
    /// The web app uses <see cref="DocumentNotificationQueue"/> instead.
    /// </summary>
    private sealed class ImmediateDocumentNotificationQueue(IDocumentNotificationService notifications)
        : IDocumentNotificationQueue
    {
        public Task EnqueueSponsorNotificationAsync(long documentId) =>
            notifications.NotifySponsorsAsync(documentId);

        public Task EnqueuePlanReadyNotificationAsync(int chapterId, int planId, DateTime planStartsOn) =>
            notifications.NotifyChapterManagersPlanReadyAsync(chapterId, planId, planStartsOn);

        public Task EnqueueFacilitatorRejectionNotificationAsync(long documentId) =>
            notifications.NotifyFacilitatorOfDocumentRejectionAsync(documentId);

        public Task EnqueueHeldRejectionManagerNotificationAsync(long documentId) =>
            notifications.NotifyManagersOfHeldRejectionAsync(documentId);
    }

    private IDbContextFactory<FonbecWebDbContext> CreateDbContextFactory() =>
        new TestDbContextFactory(_databaseName);

    private sealed class TestDbContextFactory(string databaseName) : IDbContextFactory<FonbecWebDbContext>
    {
        public FonbecWebDbContext CreateDbContext() => new(CreateOptions());

        public Task<FonbecWebDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());

        private DbContextOptions<FonbecWebDbContext> CreateOptions() =>
            new DbContextOptionsBuilder<FonbecWebDbContext>()
                .UseInMemoryDatabase(databaseName)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
    }
}