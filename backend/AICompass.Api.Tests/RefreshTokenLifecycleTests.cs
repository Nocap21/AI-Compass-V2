using System.Security.Cryptography;
using System.Text.Json;
using AICompass.Api.Models;
using AICompass.Api.Services.RefreshTokens;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class RefreshTokenLifecycleTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Codec_GeneratesUniqueUrlSafe256BitTokensAndDeterministicSha256Hashes()
    {
        var codec = new RefreshTokenCodec();
        var generatedTokens = Enumerable.Range(0, 256).Select(_ => codec.Generate()).ToArray();

        Assert.Equal(256, generatedTokens.Select(token => token.RawToken).Distinct(StringComparer.Ordinal).Count());
        foreach (var generated in generatedTokens)
        {
            Assert.Matches("^[A-Za-z0-9_-]{43}$", generated.RawToken);
            var decoded = WebEncoders.Base64UrlDecode(generated.RawToken);
            Assert.Equal(RefreshTokenCodec.TokenMaterialLengthBytes, decoded.Length);
            Assert.Equal(RefreshTokenCodec.TokenHashLengthBytes, generated.TokenHash.Length);
            Assert.True(codec.TryHashToken(generated.RawToken, out var decodedHash));
            Assert.True(CryptographicOperations.FixedTimeEquals(generated.TokenHash, decodedHash));
            Assert.True(codec.TryHashToken(generated.RawToken, out var repeatedHash));
            Assert.True(CryptographicOperations.FixedTimeEquals(decodedHash, repeatedHash));
        }
    }

    [Fact]
    public async Task CreateFamily_SetsIndependentFamilyAndApprovedAbsoluteAndSlidingExpiry()
    {
        var fixture = CreateFixture();

        var first = await fixture.Service.CreateFamilyAsync("user-1");
        var second = await fixture.Service.CreateFamilyAsync("user-1");
        var rows = fixture.Store.Tokens;

        Assert.Equal(RefreshTokenOperationStatus.Succeeded, first.Status);
        Assert.Equal(RefreshTokenOperationStatus.Succeeded, second.Status);
        Assert.NotEqual(first.FamilyId, second.FamilyId);
        Assert.Equal(Start.AddDays(90), rows[0].FamilyExpiresAt);
        Assert.Equal(Start.AddDays(30), rows[0].ExpiresAt);
        Assert.Equal(rows[0].FamilyId, first.FamilyId);
        Assert.Equal(rows[1].FamilyId, second.FamilyId);
        Assert.Equal(32, rows[0].TokenHash.Length);
        Assert.DoesNotContain(first.RawToken!, typeof(RefreshToken).GetProperties()
            .Where(property => property.PropertyType == typeof(string))
            .Select(property => property.GetValue(rows[0]) as string));
        Assert.DoesNotContain(first.RawToken!, first.ToString());
        Assert.DoesNotContain(first.RawToken!, JsonSerializer.Serialize(first));
    }

    [Fact]
    public async Task Rotation_PreservesFamilyExpiryAndUsesSlidingExpiryUntilAbsoluteCap()
    {
        var fixture = CreateFixture();
        var created = await fixture.Service.CreateFamilyAsync("user-1");
        fixture.Clock.Set(Start.AddDays(10));

        var rotated = await fixture.Service.RotateAsync(created.RawToken);

        Assert.Equal(RefreshTokenOperationStatus.Succeeded, rotated.Status);
        var predecessor = fixture.Store.Tokens.Single(token => token.ConsumedAt is not null);
        var successor = fixture.Store.Tokens.Single(token => token.ConsumedAt is null && token.RevokedAt is null);
        Assert.Equal(fixture.Clock.GetUtcNow(), predecessor.ConsumedAt);
        Assert.Equal(successor.Id, predecessor.ReplacedByTokenId);
        Assert.Equal(predecessor.UserId, successor.UserId);
        Assert.Equal(predecessor.FamilyId, successor.FamilyId);
        Assert.Equal(predecessor.FamilyExpiresAt, successor.FamilyExpiresAt);
        Assert.Equal(fixture.Clock.GetUtcNow().AddDays(30), successor.ExpiresAt);

        fixture.Clock.Set(Start.AddDays(39));
        var secondRotation = await fixture.Service.RotateAsync(rotated.RawToken);
        Assert.Equal(RefreshTokenOperationStatus.Succeeded, secondRotation.Status);

        fixture.Clock.Set(Start.AddDays(68));
        var capped = await fixture.Service.RotateAsync(secondRotation.RawToken);
        var cappedSuccessor = fixture.Store.Tokens.Single(token =>
            token.ConsumedAt is null && token.RevokedAt is null);
        Assert.Equal(RefreshTokenOperationStatus.Succeeded, capped.Status);
        Assert.Equal(cappedSuccessor.FamilyExpiresAt, cappedSuccessor.ExpiresAt);
    }

    [Fact]
    public async Task Rotate_RejectsExpiredTokenAndExpiredFamily()
    {
        var tokenExpiredFixture = CreateFixture();
        var token = await tokenExpiredFixture.Service.CreateFamilyAsync("user-1");
        tokenExpiredFixture.Clock.Set(Start.AddDays(31));
        var expiredTokenResult = await tokenExpiredFixture.Service.RotateAsync(token.RawToken);
        Assert.Equal(RefreshTokenOperationStatus.InvalidToken, expiredTokenResult.Status);
        Assert.Single(tokenExpiredFixture.Store.Tokens);

        var familyExpiredFixture = CreateFixture();
        var familyToken = await familyExpiredFixture.Service.CreateFamilyAsync("user-1");
        familyExpiredFixture.Store.SetExpiry(familyToken.RawToken!, Start.AddDays(92), Start.AddDays(90));
        familyExpiredFixture.Clock.Set(Start.AddDays(91));
        var expiredFamilyResult = await familyExpiredFixture.Service.RotateAsync(familyToken.RawToken);
        Assert.Equal(RefreshTokenOperationStatus.InvalidToken, expiredFamilyResult.Status);
        Assert.Single(familyExpiredFixture.Store.Tokens);
    }

    [Fact]
    public async Task Rotate_RejectsFamilyWithInconsistentAbsoluteExpiry()
    {
        var fixture = CreateFixture();
        var created = await fixture.Service.CreateFamilyAsync("user-1");
        fixture.Store.AddInconsistentFamilyHistory(created.FamilyId!.Value, Start.AddDays(91));
        fixture.Clock.Set(Start.AddDays(2));

        var result = await fixture.Service.RotateAsync(created.RawToken);

        Assert.Equal(RefreshTokenOperationStatus.InvalidToken, result.Status);
        Assert.Equal(2, fixture.Store.Tokens.Count);
        Assert.DoesNotContain(fixture.Store.Tokens, token => token.ReplacedByTokenId is not null);
    }

    [Fact]
    public async Task Rotate_RejectsMalformedUnknownAndRevokedTokens()
    {
        var fixture = CreateFixture();

        Assert.Equal(RefreshTokenOperationStatus.InvalidToken, (await fixture.Service.RotateAsync("not a token")).Status);
        Assert.Equal(RefreshTokenOperationStatus.InvalidToken, (await fixture.Service.RotateAsync(fixture.Codec.Generate().RawToken)).Status);

        var created = await fixture.Service.CreateFamilyAsync("user-1");
        fixture.Store.SetRevoked(created.RawToken!, fixture.Clock.GetUtcNow());
        Assert.Equal(RefreshTokenOperationStatus.InvalidToken, (await fixture.Service.RotateAsync(created.RawToken)).Status);
        Assert.Single(fixture.Store.Tokens);
    }

    [Fact]
    public async Task Reuse_RevokesOnlyTheConsumedTokenFamilyAndPreservesHistory()
    {
        var fixture = CreateFixture();
        var firstFamily = await fixture.Service.CreateFamilyAsync("user-1");
        var otherFamily = await fixture.Service.CreateFamilyAsync("user-1");
        var rotated = await fixture.Service.RotateAsync(firstFamily.RawToken);
        Assert.Equal(RefreshTokenOperationStatus.Succeeded, rotated.Status);

        var reuseResult = await fixture.Service.RotateAsync(firstFamily.RawToken);

        Assert.Equal(RefreshTokenOperationStatus.ReuseDetected, reuseResult.Status);
        Assert.Null(reuseResult.RawToken);
        var rows = fixture.Store.Tokens;
        Assert.Equal(3, rows.Count);
        Assert.Contains(rows, token => token.FamilyId == firstFamily.FamilyId && token.ConsumedAt is not null);
        Assert.Contains(rows, token => token.FamilyId == firstFamily.FamilyId && token.RevokedAt is not null);
        Assert.Contains(rows, token => token.FamilyId == otherFamily.FamilyId && token.RevokedAt is null && token.ConsumedAt is null);
    }

    [Fact]
    public async Task RevokeFamily_IsScopedToTheSpecifiedUserAndFamily()
    {
        var fixture = CreateFixture();
        var first = await fixture.Service.CreateFamilyAsync("user-1");
        var second = await fixture.Service.CreateFamilyAsync("user-1");
        var otherUser = await fixture.Service.CreateFamilyAsync("user-2");

        Assert.True(await fixture.Service.RevokeFamilyAsync("user-1", first.FamilyId!.Value, "Logout"));

        Assert.Contains(fixture.Store.Tokens, token => token.FamilyId == first.FamilyId && token.RevokedAt is not null);
        Assert.Contains(fixture.Store.Tokens, token => token.FamilyId == second.FamilyId && token.RevokedAt is null);
        Assert.Contains(fixture.Store.Tokens, token => token.FamilyId == otherUser.FamilyId && token.RevokedAt is null);
    }

    [Fact]
    public async Task Logout_RevokesOnlyThePresentedTokenFamily()
    {
        var fixture = CreateFixture();
        var target = await fixture.Service.CreateFamilyAsync("user-1");
        var otherSameUser = await fixture.Service.CreateFamilyAsync("user-1");
        var otherUser = await fixture.Service.CreateFamilyAsync("user-2");

        await fixture.Service.LogoutAsync(target.RawToken);

        Assert.Contains(fixture.Store.Tokens, token => token.FamilyId == target.FamilyId && token.RevokedAt is not null);
        Assert.Contains(fixture.Store.Tokens, token => token.FamilyId == otherSameUser.FamilyId && token.RevokedAt is null);
        Assert.Contains(fixture.Store.Tokens, token => token.FamilyId == otherUser.FamilyId && token.RevokedAt is null);
    }

    [Fact]
    public async Task Logout_ConsumedPredecessorRevokesActiveSuccessorFamily()
    {
        var fixture = CreateFixture();
        var original = await fixture.Service.CreateFamilyAsync("user-1");
        var successor = await fixture.Service.RotateAsync(original.RawToken);

        await fixture.Service.LogoutAsync(original.RawToken);

        Assert.Contains(fixture.Store.Tokens, token => token.FamilyId == original.FamilyId && token.ConsumedAt is not null);
        Assert.Contains(fixture.Store.Tokens, token => token.FamilyId == successor.FamilyId && token.RevokedAt is not null);
    }

    [Fact]
    public async Task Logout_ExpiredStoredPredecessorRevokesRemainingActiveFamilyTokens()
    {
        var fixture = CreateFixture();
        var original = await fixture.Service.CreateFamilyAsync("user-1");
        var successor = await fixture.Service.RotateAsync(original.RawToken);
        fixture.Store.SetExpiry(original.RawToken!, Start.AddDays(-1), Start.AddDays(60));

        await fixture.Service.LogoutAsync(original.RawToken);

        Assert.Contains(fixture.Store.Tokens, token => token.FamilyId == successor.FamilyId && token.RevokedAt is not null);
    }

    [Fact]
    public async Task Logout_MalformedUnknownAndAlreadyRevokedTokensAreIdempotent()
    {
        var fixture = CreateFixture();
        var other = await fixture.Service.CreateFamilyAsync("user-1");
        var revoked = await fixture.Service.CreateFamilyAsync("user-1");
        fixture.Store.SetRevoked(revoked.RawToken!, Start.AddMinutes(-1));

        await fixture.Service.LogoutAsync(null);
        await fixture.Service.LogoutAsync("not a token");
        await fixture.Service.LogoutAsync(fixture.Codec.Generate().RawToken);
        await fixture.Service.LogoutAsync(revoked.RawToken);

        Assert.Contains(fixture.Store.Tokens, token => token.FamilyId == other.FamilyId && token.RevokedAt is null);
        Assert.Contains(fixture.Store.Tokens, token => token.FamilyId == revoked.FamilyId && token.RevokedAt is not null);
    }

    [Fact]
    public async Task RotationPersistenceFailureDoesNotReturnSuccessOrChangeTheFamily()
    {
        var fixture = CreateFixture();
        var created = await fixture.Service.CreateFamilyAsync("user-1");
        fixture.Store.FailNextRotation = true;
        fixture.Clock.Set(Start.AddDays(2));

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.RotateAsync(created.RawToken));

        var row = Assert.Single(fixture.Store.Tokens);
        Assert.Null(row.ConsumedAt);
        Assert.Null(row.ReplacedByTokenId);
        Assert.Null(row.RevokedAt);
    }

    [Fact]
    public async Task ConcurrentRotation_AllowsOneSuccessThenConservativelyRevokesFamilyOnReuseRace()
    {
        var fixture = CreateFixture();
        var created = await fixture.Service.CreateFamilyAsync("user-1");
        fixture.Store.SynchronizeNextTwoReads();
        fixture.Clock.Set(Start.AddDays(2));

        var results = await Task.WhenAll(
            fixture.Service.RotateAsync(created.RawToken),
            fixture.Service.RotateAsync(created.RawToken));

        Assert.Single(results, result => result.Status == RefreshTokenOperationStatus.Succeeded);
        Assert.Single(results, result => result.Status == RefreshTokenOperationStatus.ReuseDetected);
        Assert.Equal(2, fixture.Store.Tokens.Count);
        Assert.All(fixture.Store.Tokens, token => Assert.True(token.ConsumedAt is not null || token.RevokedAt is not null));
    }

    [Fact]
    public async Task RevokeAllForUser_RevokesMultipleActiveFamiliesWithoutAffectingOtherUsersOrConsumedHistory()
    {
        var fixture = CreateFixture();
        var family1 = await fixture.Service.CreateFamilyAsync("user-1");
        var family2 = await fixture.Service.CreateFamilyAsync("user-1");
        var otherUserFamily = await fixture.Service.CreateFamilyAsync("user-2");
        fixture.Clock.Set(Start.AddHours(1));
        var rotatedFamily1 = await fixture.Service.RotateAsync(family1.RawToken);
        Assert.Equal(RefreshTokenOperationStatus.Succeeded, rotatedFamily1.Status);

        fixture.Clock.Set(Start.AddHours(2));
        var revokedCount = await fixture.Service.RevokeAllForUserAsync("user-1", "PasswordReset");

        Assert.Equal(2, revokedCount);
        var user1Tokens = fixture.Store.Tokens.Where(token => token.UserId == "user-1").ToArray();
        Assert.Equal(3, user1Tokens.Length);
        var consumedPredecessor = Assert.Single(user1Tokens, token => token.ConsumedAt is not null);
        Assert.Null(consumedPredecessor.RevokedAt);
        Assert.Null(consumedPredecessor.RevocationReason);
        Assert.All(
            user1Tokens.Where(token => token.ConsumedAt is null),
            token =>
            {
                Assert.Equal(Start.AddHours(2), token.RevokedAt);
                Assert.Equal("PasswordReset", token.RevocationReason);
            });

        Assert.Equal(RefreshTokenOperationStatus.InvalidToken, (await fixture.Service.RotateAsync(rotatedFamily1.RawToken)).Status);
        Assert.Equal(RefreshTokenOperationStatus.InvalidToken, (await fixture.Service.RotateAsync(family2.RawToken)).Status);

        var otherUserRotation = await fixture.Service.RotateAsync(otherUserFamily.RawToken);
        Assert.Equal(RefreshTokenOperationStatus.Succeeded, otherUserRotation.Status);
    }

    [Fact]
    public async Task RevokeAllForUser_ReturnsZeroWhenUserHasNoActiveTokens()
    {
        var fixture = CreateFixture();
        var revokedCount = await fixture.Service.RevokeAllForUserAsync("user-without-sessions", "PasswordReset");
        Assert.Equal(0, revokedCount);
    }

    private static Fixture CreateFixture()
    {
        var clock = new MutableTimeProvider(Start);
        var codec = new RefreshTokenCodec();
        var store = new InMemoryRefreshTokenStore();
        return new Fixture(clock, codec, store, new RefreshTokenService(store, codec, clock));
    }

    private sealed record Fixture(
        MutableTimeProvider Clock,
        RefreshTokenCodec Codec,
        InMemoryRefreshTokenStore Store,
        RefreshTokenService Service);

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;

        public override DateTimeOffset GetUtcNow() => current;

        public void Set(DateTimeOffset value) => current = value;
    }

    private sealed class InMemoryRefreshTokenStore : IRefreshTokenStore
    {
        private readonly object sync = new();
        private readonly List<RefreshToken> tokens = [];
        private TaskCompletionSource<bool>? readBarrier;
        private int barrierReaders;
        private int rowVersion;

        public bool FailNextRotation { get; set; }

        public IReadOnlyList<RefreshToken> Tokens
        {
            get
            {
                lock (sync)
                {
                    return tokens.Select(Clone).ToArray();
                }
            }
        }

        public void SynchronizeNextTwoReads()
        {
            lock (sync)
            {
                readBarrier = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                barrierReaders = 0;
            }
        }

        public void SetExpiry(string rawToken, DateTimeOffset tokenExpiresAt, DateTimeOffset familyExpiresAt)
        {
            var codec = new RefreshTokenCodec();
            Assert.True(codec.TryHashToken(rawToken, out var hash));
            lock (sync)
            {
                var row = tokens.Single(token => CryptographicOperations.FixedTimeEquals(token.TokenHash, hash));
                row.ExpiresAt = tokenExpiresAt;
                row.FamilyExpiresAt = familyExpiresAt;
            }
        }

        public void SetRevoked(string rawToken, DateTimeOffset at)
        {
            var codec = new RefreshTokenCodec();
            Assert.True(codec.TryHashToken(rawToken, out var hash));
            lock (sync)
            {
                var row = tokens.Single(token => CryptographicOperations.FixedTimeEquals(token.TokenHash, hash));
                row.RevokedAt = at;
            }
        }

        public void AddInconsistentFamilyHistory(Guid familyId, DateTimeOffset familyExpiresAt)
        {
            var generated = new RefreshTokenCodec().Generate();
            lock (sync)
            {
                var source = tokens.Single(token => token.FamilyId == familyId);
                tokens.Add(new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = source.UserId,
                    TokenHash = generated.TokenHash,
                    FamilyId = familyId,
                    CreatedAt = source.CreatedAt,
                    FamilyExpiresAt = familyExpiresAt,
                    ExpiresAt = source.ExpiresAt,
                    ConsumedAt = source.CreatedAt,
                    RowVersion = NextRowVersion(),
                });
            }
        }

        public Task AddAsync(RefreshToken token, CancellationToken cancellationToken)
        {
            lock (sync)
            {
                token.RowVersion = NextRowVersion();
                tokens.Add(Clone(token));
            }

            return Task.CompletedTask;
        }

        public async Task<RefreshToken?> FindByTokenHashAsync(byte[] tokenHash, CancellationToken cancellationToken)
        {
            RefreshToken? found;
            Task? waitForReaders = null;
            lock (sync)
            {
                found = tokens.SingleOrDefault(token => CryptographicOperations.FixedTimeEquals(token.TokenHash, tokenHash));
                if (readBarrier is not null && barrierReaders < 2)
                {
                    barrierReaders++;
                    waitForReaders = readBarrier.Task;
                    if (barrierReaders == 2)
                    {
                        readBarrier.TrySetResult(true);
                        readBarrier = null;
                    }
                }
            }

            if (waitForReaders is not null)
            {
                await waitForReaders.WaitAsync(cancellationToken);
            }

            return found is null ? null : Clone(found);
        }

        public Task<bool> IsFamilyConsistentAsync(
            string userId,
            Guid familyId,
            DateTimeOffset familyExpiresAt,
            CancellationToken cancellationToken)
        {
            lock (sync)
            {
                return Task.FromResult(tokens
                    .Where(token => token.FamilyId == familyId)
                    .All(token => token.UserId == userId && token.FamilyExpiresAt == familyExpiresAt));
            }
        }

        public Task<RefreshTokenRotationWriteStatus> TryConsumeAndAddSuccessorAsync(
            Guid predecessorId,
            byte[] expectedRowVersion,
            RefreshToken successor,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            lock (sync)
            {
                var index = tokens.FindIndex(token => token.Id == predecessorId);
                if (index < 0)
                {
                    return Task.FromResult(RefreshTokenRotationWriteStatus.ConcurrencyConflict);
                }

                var predecessor = tokens[index];
                if (!CryptographicOperations.FixedTimeEquals(predecessor.RowVersion, expectedRowVersion) ||
                    predecessor.ConsumedAt is not null ||
                    predecessor.RevokedAt is not null ||
                    predecessor.ExpiresAt <= now ||
                    predecessor.FamilyExpiresAt <= now)
                {
                    return Task.FromResult(RefreshTokenRotationWriteStatus.ConcurrencyConflict);
                }

                if (FailNextRotation)
                {
                    FailNextRotation = false;
                    throw new InvalidOperationException("Simulated atomic persistence failure.");
                }

                predecessor = Clone(predecessor);
                predecessor.ConsumedAt = now;
                predecessor.ReplacedByTokenId = successor.Id;
                predecessor.RowVersion = NextRowVersion();
                successor.RowVersion = NextRowVersion();
                tokens[index] = predecessor;
                tokens.Add(Clone(successor));
                return Task.FromResult(RefreshTokenRotationWriteStatus.Rotated);
            }
        }

        public Task<int> RevokeActiveFamilyAsync(
            string userId,
            Guid familyId,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken) =>
            RevokeActiveTokensAsync(
                token => token.UserId == userId && token.FamilyId == familyId,
                now,
                reason);

        public Task<int> RevokeAllForUserAsync(
            string userId,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken) =>
            RevokeActiveTokensAsync(
                token => token.UserId == userId,
                now,
                reason);

        private Task<int> RevokeActiveTokensAsync(
            Func<RefreshToken, bool> predicate,
            DateTimeOffset now,
            string reason)
        {
            lock (sync)
            {
                var activeTokens = tokens.Where(token =>
                    predicate(token) &&
                    token.ConsumedAt is null &&
                    token.RevokedAt is null).ToArray();

                foreach (var token in activeTokens)
                {
                    token.RevokedAt = now;
                    token.RevocationReason = reason;
                    token.RowVersion = NextRowVersion();
                }

                return Task.FromResult(activeTokens.Length);
            }
        }

        private byte[] NextRowVersion() => BitConverter.GetBytes(Interlocked.Increment(ref rowVersion));

        private static RefreshToken Clone(RefreshToken token) => new()
        {
            Id = token.Id,
            UserId = token.UserId,
            TokenHash = token.TokenHash.ToArray(),
            FamilyId = token.FamilyId,
            CreatedAt = token.CreatedAt,
            FamilyExpiresAt = token.FamilyExpiresAt,
            ExpiresAt = token.ExpiresAt,
            ConsumedAt = token.ConsumedAt,
            RevokedAt = token.RevokedAt,
            ReplacedByTokenId = token.ReplacedByTokenId,
            RevocationReason = token.RevocationReason,
            RowVersion = token.RowVersion.ToArray(),
        };
    }
}
