using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using AICompass.Api.Contracts;
using AICompass.Api.Controllers;
using AICompass.Api.Data;
using AICompass.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class BookmarkAndCollectionModelTests
{
    [Fact]
    public void Entities_DefaultToUtcTimestampsAndEmptyCollections()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        var bookmark = new Bookmark();
        var collection = new Collection();
        var item = new CollectionItem();
        var after = DateTimeOffset.UtcNow.AddSeconds(1);

        Assert.InRange(bookmark.CreatedAt, before, after);
        Assert.Equal(TimeSpan.Zero, bookmark.CreatedAt.Offset);

        Assert.InRange(collection.CreatedAt, before, after);
        Assert.InRange(collection.UpdatedAt, before, after);
        Assert.Equal(TimeSpan.Zero, collection.CreatedAt.Offset);
        Assert.Empty(collection.Items);

        Assert.InRange(item.AddedAt, before, after);
        Assert.Equal(TimeSpan.Zero, item.AddedAt.Offset);
    }

    [Fact]
    public void Controllers_RequireAuthorizationAndContractsExcludeUserId()
    {
        Assert.NotNull(typeof(BookmarksController).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true).SingleOrDefault());
        Assert.NotNull(typeof(CollectionsController).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true).SingleOrDefault());

        Assert.Null(typeof(BookmarkImportRequest).GetProperty("UserId"));
        Assert.Null(typeof(CollectionUpsertRequest).GetProperty("UserId"));
    }

    [Fact]
    public async Task CollectionsController_RejectsEmptyOrOverlongNameAndDescription()
    {
        var options = new DbContextOptionsBuilder<AICompassDbContext>()
            .UseSqlServer("Server=.;Database=Unused;Trusted_Connection=True;")
            .Options;
        await using var dbContext = new AICompassDbContext(options);
        var controller = CreateCollectionsController(dbContext, "user-1");

        var emptyResult = await controller.Create(new CollectionUpsertRequest("   ", null), CancellationToken.None);
        var badRequest = Assert.IsType<ObjectResult>(emptyResult.Result);
        var problem = Assert.IsType<ValidationProblemDetails>(badRequest.Value);
        Assert.True(problem.Errors.ContainsKey("Name"));

        controller.ModelState.Clear();
        var longName = new string('a', Collection.NameMaxLength + 1);
        var longDesc = new string('b', Collection.DescriptionMaxLength + 1);
        var overlongResult = await controller.Create(new CollectionUpsertRequest(longName, longDesc), CancellationToken.None);
        var overlongBadRequest = Assert.IsType<ObjectResult>(overlongResult.Result);
        var overlongProblem = Assert.IsType<ValidationProblemDetails>(overlongBadRequest.Value);
        Assert.True(overlongProblem.Errors.ContainsKey("Name"));
        Assert.True(overlongProblem.Errors.ContainsKey("Description"));
    }

    [Fact]
    public async Task BookmarksController_RejectsNullOrOversizedImportBatch()
    {
        var options = new DbContextOptionsBuilder<AICompassDbContext>()
            .UseSqlServer("Server=.;Database=Unused;Trusted_Connection=True;")
            .Options;
        await using var dbContext = new AICompassDbContext(options);
        var controller = CreateBookmarksController(dbContext, "user-1");

        var nullResult = await controller.Import(new BookmarkImportRequest(null!), CancellationToken.None);
        var badRequest = Assert.IsType<ObjectResult>(nullResult.Result);
        var problem = Assert.IsType<ValidationProblemDetails>(badRequest.Value);
        Assert.True(problem.Errors.ContainsKey("Slugs"));

        controller.ModelState.Clear();
        var oversized = Enumerable.Range(1, 201).Select(index => $"tool-{index}").ToArray();
        var oversizedResult = await controller.Import(new BookmarkImportRequest(oversized), CancellationToken.None);
        var oversizedBadRequest = Assert.IsType<ObjectResult>(oversizedResult.Result);
        var oversizedProblem = Assert.IsType<ValidationProblemDetails>(oversizedBadRequest.Value);
        Assert.True(oversizedProblem.Errors.ContainsKey("Slugs"));
    }

    private static CollectionsController CreateCollectionsController(AICompassDbContext dbContext, string userId)
    {
        var controller = new CollectionsController(
            dbContext,
            TimeProvider.System,
            NullLogger<CollectionsController>.Instance);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(JwtRegisteredClaimNames.Sub, userId),
                ], "Bearer")),
            },
        };
        return controller;
    }

    private static BookmarksController CreateBookmarksController(AICompassDbContext dbContext, string userId)
    {
        var controller = new BookmarksController(
            dbContext,
            TimeProvider.System,
            NullLogger<BookmarksController>.Instance);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(JwtRegisteredClaimNames.Sub, userId),
                ], "Bearer")),
            },
        };
        return controller;
    }
}
