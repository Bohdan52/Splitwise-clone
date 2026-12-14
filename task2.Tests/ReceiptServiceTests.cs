using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using task2.Configuration;
using task2.Data;
using task2.Domain.Entities;
using task2.Domain.Enums;
using task2.Domain.Storage;
using task2.Exceptions;
using task2.Services.Implementations;
using task2.Services.Implemetations;

namespace task2.Tests;

public class ReceiptServiceTests
{
    private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01 };

    private sealed class TrackingDbContext : SplitwiseDbContext
    {
        public bool FailSave { get; set; }
        public int SaveCalls { get; private set; }

        public TrackingDbContext(DbContextOptions<SplitwiseDbContext> options) : base(options) { }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCalls++;
            if (FailSave) throw new DbUpdateException("save failed");
            return base.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed record SeedData(Guid ExpenseId, Guid Author, Guid Participant, Guid GroupMember, Guid Stranger);

    private static DbContextOptions<SplitwiseDbContext> NewOptions() =>
        new DbContextOptionsBuilder<SplitwiseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

    private static SeedData Seed(DbContextOptions<SplitwiseDbContext> options, bool withReceipt = false)
    {
        using var ctx = new SplitwiseDbContext(options);

        var author = Guid.NewGuid();
        var participant = Guid.NewGuid();
        var member = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var expenseId = Guid.NewGuid();

        ctx.GroupMembers.Add(new GroupMember
        {
            Id = Guid.NewGuid(),
            GroupId = groupId,
            UserId = member,
            Role = MemberRole.Member
        });

        ctx.Expenses.Add(new Expense
        {
            Id = expenseId,
            GroupId = groupId,
            PaidById = author,
            CreatedById = author,
            Amount = 100,
            Description = "Dinner",
            Currency = "USD",
            OriginalAmount = 100,
            OriginalCurrency = "USD",
            Date = DateOnly.FromDateTime(DateTime.UtcNow),
            ReceiptKey = withReceipt ? $"receipts/{expenseId}/old.png" : null,
            ReceiptContentType = withReceipt ? "image/png" : null,
            ReceiptFileName = withReceipt ? "old.png" : null,
            Splits = new List<ExpenseSplit>
            {
                new() { Id = Guid.NewGuid(), ExpenseId = expenseId, UserId = participant, AmountOwed = 50 }
            }
        });

        ctx.SaveChanges();
        return new SeedData(expenseId, author, participant, member, Guid.NewGuid());
    }

    private static Expense Reload(DbContextOptions<SplitwiseDbContext> options, Guid expenseId)
    {
        using var ctx = new SplitwiseDbContext(options);
        return ctx.Expenses.Single(e => e.Id == expenseId);
    }

    private static Mock<IFileStorageService> Storage() => new(MockBehavior.Strict);

    private static void AllowUpload(Mock<IFileStorageService> s) =>
        s.Setup(x => x.UploadAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
         .Returns(Task.CompletedTask);

    private static void AllowDelete(Mock<IFileStorageService> s) =>
        s.Setup(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
         .Returns(Task.CompletedTask);

    private static void AllowUrl(Mock<IFileStorageService> s) =>
        s.Setup(x => x.GetDownloadUrl(It.IsAny<string>()))
         .Returns(new PresignedUrl("https://signed.example/receipt", DateTimeOffset.UtcNow.AddMinutes(15)));

    private static ReceiptService CreateService(SplitwiseDbContext context, Mock<IFileStorageService> storage) =>
        new(context, storage.Object, Options.Create(new StorageOptions()), NullLogger<ReceiptService>.Instance);

    private static MemoryStream JpegStream() => new(Jpeg);

    // ---------- Upload ----------

    [Fact]
    public async Task Upload_ShouldStoreFileUnderServerKey_AndSaveMetadata()
    {
        var options = NewOptions();
        var data = Seed(options);
        var storage = Storage();
        AllowUpload(storage);
        AllowUrl(storage);
        var service = CreateService(new TrackingDbContext(options), storage);

        var result = await service.UploadAsync(data.ExpenseId, data.Author, JpegStream(), Jpeg.Length, "../my receipt.jpg");

        Assert.Equal("my receipt.jpg", result.FileName);
        Assert.Equal("image/jpeg", result.ContentType);
        Assert.Equal("https://signed.example/receipt", result.Url);

        var saved = Reload(options, data.ExpenseId);
        Assert.StartsWith($"receipts/{data.ExpenseId}/", saved.ReceiptKey);
        Assert.EndsWith(".jpg", saved.ReceiptKey);
        Assert.DoesNotContain("my receipt", saved.ReceiptKey);
        Assert.Equal("image/jpeg", saved.ReceiptContentType);
        Assert.Equal("my receipt.jpg", saved.ReceiptFileName);
        storage.Verify(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("author")]
    [InlineData("participant")]
    [InlineData("groupMember")]
    public async Task Upload_ShouldBeAllowed_ForAuthorParticipantAndGroupMember(string role)
    {
        var options = NewOptions();
        var data = Seed(options);
        var storage = Storage();
        AllowUpload(storage);
        AllowUrl(storage);
        var service = CreateService(new TrackingDbContext(options), storage);
        var userId = role switch
        {
            "author" => data.Author,
            "participant" => data.Participant,
            _ => data.GroupMember
        };

        var result = await service.UploadAsync(data.ExpenseId, userId, JpegStream(), Jpeg.Length, "r.jpg");

        Assert.Equal("image/jpeg", result.ContentType);
    }

    [Fact]
    public async Task Upload_ShouldDeleteOldObject_WhenReceiptIsReplaced()
    {
        var options = NewOptions();
        var data = Seed(options, withReceipt: true);
        var oldKey = $"receipts/{data.ExpenseId}/old.png";
        var storage = Storage();
        AllowUpload(storage);
        AllowUrl(storage);
        AllowDelete(storage);
        var service = CreateService(new TrackingDbContext(options), storage);

        await service.UploadAsync(data.ExpenseId, data.Author, JpegStream(), Jpeg.Length, "new.jpg");

        storage.Verify(x => x.DeleteAsync(oldKey, It.IsAny<CancellationToken>()), Times.Once);
        var saved = Reload(options, data.ExpenseId);
        Assert.NotEqual(oldKey, saved.ReceiptKey);
        Assert.EndsWith(".jpg", saved.ReceiptKey);
    }

    [Fact]
    public async Task Upload_ShouldDeleteNewObject_WhenSavingToDatabaseFails()
    {
        var options = NewOptions();
        var data = Seed(options);
        var storage = Storage();
        AllowUpload(storage);
        AllowDelete(storage);
        var service = CreateService(new TrackingDbContext(options) { FailSave = true }, storage);

        await Assert.ThrowsAsync<DbUpdateException>(
            () => service.UploadAsync(data.ExpenseId, data.Author, JpegStream(), Jpeg.Length, "r.jpg"));

        storage.Verify(x => x.DeleteAsync(
            It.Is<string>(k => k.StartsWith($"receipts/{data.ExpenseId}/")), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Null(Reload(options, data.ExpenseId).ReceiptKey);
    }

    [Fact]
    public async Task Upload_ShouldReturn503WithoutSaving_WhenStorageFails()
    {
        var options = NewOptions();
        var data = Seed(options);
        var storage = Storage();
        storage.Setup(x => x.UploadAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
               .ThrowsAsync(new ExternalServiceUnavailableException("storage down"));
        var db = new TrackingDbContext(options);
        var service = CreateService(db, storage);

        var ex = await Assert.ThrowsAsync<ExternalServiceUnavailableException>(
            () => service.UploadAsync(data.ExpenseId, data.Author, JpegStream(), Jpeg.Length, "r.jpg"));

        Assert.Equal(503, ex.StatusCode);
        Assert.Equal(0, db.SaveCalls);
        Assert.Null(Reload(options, data.ExpenseId).ReceiptKey);
    }

    [Fact]
    public async Task Upload_ShouldRejectFakeImage_WithoutCallingStorage()
    {
        var options = NewOptions();
        var data = Seed(options);
        var storage = Storage(); // без Setup: будь-який виклик впаде
        var service = CreateService(new TrackingDbContext(options), storage);
        var fake = new MemoryStream("not an image at all"u8.ToArray());

        await Assert.ThrowsAsync<BadRequestException>(
            () => service.UploadAsync(data.ExpenseId, data.Author, fake, fake.Length, "receipt.jpg"));

        storage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Upload_ShouldRejectEmptyFile()
    {
        var options = NewOptions();
        var data = Seed(options);
        var service = CreateService(new TrackingDbContext(options), Storage());

        await Assert.ThrowsAsync<BadRequestException>(
            () => service.UploadAsync(data.ExpenseId, data.Author, new MemoryStream(), 0, "r.jpg"));
    }

    // ---------- Access (403 / 404) ----------

    [Fact]
    public async Task AllActions_ShouldReturn403ForStranger_WithoutTouchingStorage()
    {
        var options = NewOptions();
        var data = Seed(options, withReceipt: true);
        var storage = Storage(); // без Setup
        var service = CreateService(new TrackingDbContext(options), storage);

        await Assert.ThrowsAsync<ForbiddenException>(
            () => service.UploadAsync(data.ExpenseId, data.Stranger, JpegStream(), Jpeg.Length, "r.jpg"));
        await Assert.ThrowsAsync<ForbiddenException>(
            () => service.GetAsync(data.ExpenseId, data.Stranger));
        await Assert.ThrowsAsync<ForbiddenException>(
            () => service.DeleteAsync(data.ExpenseId, data.Stranger));

        storage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AllActions_ShouldReturn404_WhenExpenseDoesNotExist()
    {
        var service = CreateService(new TrackingDbContext(NewOptions()), Storage());
        var missing = Guid.NewGuid();
        var user = Guid.NewGuid();

        await Assert.ThrowsAsync<NotFoundException>(
            () => service.UploadAsync(missing, user, JpegStream(), Jpeg.Length, "r.jpg"));
        await Assert.ThrowsAsync<NotFoundException>(() => service.GetAsync(missing, user));
        await Assert.ThrowsAsync<NotFoundException>(() => service.DeleteAsync(missing, user));
    }

    // ---------- Get ----------

    [Fact]
    public async Task Get_ShouldReturnPresignedUrlAndMetadata()
    {
        var options = NewOptions();
        var data = Seed(options, withReceipt: true);
        var storage = Storage();
        storage.Setup(x => x.GetDownloadUrl($"receipts/{data.ExpenseId}/old.png"))
               .Returns(new PresignedUrl("https://signed.example/old", DateTimeOffset.UtcNow.AddMinutes(15)));
        var service = CreateService(new TrackingDbContext(options), storage);

        var result = await service.GetAsync(data.ExpenseId, data.Participant);

        Assert.Equal("https://signed.example/old", result.Url);
        Assert.Equal("image/png", result.ContentType);
        Assert.Equal("old.png", result.FileName);
    }

    [Fact]
    public async Task Get_ShouldReturn404_WhenExpenseHasNoReceipt()
    {
        var options = NewOptions();
        var data = Seed(options);
        var service = CreateService(new TrackingDbContext(options), Storage());

        await Assert.ThrowsAsync<NotFoundException>(() => service.GetAsync(data.ExpenseId, data.Author));
    }

    // ---------- Delete ----------

    [Fact]
    public async Task Delete_ShouldRemoveObjectAndClearMetadata()
    {
        var options = NewOptions();
        var data = Seed(options, withReceipt: true);
        var storage = Storage();
        AllowDelete(storage);
        var service = CreateService(new TrackingDbContext(options), storage);

        await service.DeleteAsync(data.ExpenseId, data.Author);

        storage.Verify(x => x.DeleteAsync($"receipts/{data.ExpenseId}/old.png", It.IsAny<CancellationToken>()), Times.Once);
        var saved = Reload(options, data.ExpenseId);
        Assert.Null(saved.ReceiptKey);
        Assert.Null(saved.ReceiptContentType);
        Assert.Null(saved.ReceiptFileName);
    }

    [Fact]
    public async Task Delete_ShouldReturn503AndKeepDatabase_WhenStorageFails()
    {
        var options = NewOptions();
        var data = Seed(options, withReceipt: true);
        var storage = Storage();
        storage.Setup(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
               .ThrowsAsync(new ExternalServiceUnavailableException("storage down"));
        var db = new TrackingDbContext(options);
        var service = CreateService(db, storage);

        await Assert.ThrowsAsync<ExternalServiceUnavailableException>(
            () => service.DeleteAsync(data.ExpenseId, data.Author));

        Assert.Equal(0, db.SaveCalls);
        Assert.NotNull(Reload(options, data.ExpenseId).ReceiptKey);
    }

    [Fact]
    public async Task Delete_ShouldReturn404_WhenExpenseHasNoReceipt()
    {
        var options = NewOptions();
        var data = Seed(options);
        var storage = Storage();
        var service = CreateService(new TrackingDbContext(options), storage);

        await Assert.ThrowsAsync<NotFoundException>(() => service.DeleteAsync(data.ExpenseId, data.Author));

        storage.VerifyNoOtherCalls();
    }
}