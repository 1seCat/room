using Komnata.Infrastructure.Configuration;
using Komnata.Infrastructure.Security;
using Microsoft.Extensions.Options;
using Xunit;

namespace Komnata.UnitTests;

public sealed class PasswordHasherTests
{
    private readonly Pbkdf2PasswordHasher _hasher = new(Options.Create(new PasswordHashingOptions { Iterations = 1_000 }));

    [Fact]
    public void Hash_DoesNotContainPasswordAndUsesDocumentedFormat()
    {
        var encoded = _hasher.Hash("Pr7$kLm9#xQz!");

        Assert.StartsWith("pbkdf2-sha256$1000$", encoded);
        Assert.DoesNotContain("Pr7", encoded, StringComparison.Ordinal);
    }

    [Fact]
    public void Hash_UsesRandomSalt()
    {
        Assert.NotEqual(_hasher.Hash("same-password"), _hasher.Hash("same-password"));
    }

    [Fact]
    public void Verify_AcceptsCorrectPassword()
    {
        var encoded = _hasher.Hash("Pr7$kLm9#xQz!");

        Assert.True(_hasher.Verify("Pr7$kLm9#xQz!", encoded));
    }

    [Fact]
    public void Verify_RejectsWrongPassword()
    {
        var encoded = _hasher.Hash("Pr7$kLm9#xQz!");

        Assert.False(_hasher.Verify("Pr7$kLm9#xQz?", encoded));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("pbkdf2-sha256$x$salt$key")]
    [InlineData("bcrypt$1000$salt$key")]
    [InlineData("pbkdf2-sha256$1000$!!!$???")]
    public void Verify_RejectsMalformedHashWithoutThrowing(string encoded)
    {
        Assert.False(_hasher.Verify("any-password", encoded));
    }

    [Fact]
    public void Verify_UsesIterationCountStoredInHash()
    {
        var legacy = new Pbkdf2PasswordHasher(Options.Create(new PasswordHashingOptions { Iterations = 2_000 }));
        var encoded = legacy.Hash("Pr7$kLm9#xQz!");

        Assert.StartsWith("pbkdf2-sha256$2000$", encoded);
        Assert.True(_hasher.Verify("Pr7$kLm9#xQz!", encoded));
    }

    [Fact]
    public void DummyHash_IsVerifiableAndStable()
    {
        Assert.False(_hasher.Verify("any-password", _hasher.DummyHash));
        Assert.Same(_hasher.DummyHash, _hasher.DummyHash);
    }
}

public sealed class PasswordBreachCheckerTests
{
    private readonly CompositePasswordBreachChecker _checker = new([new CommonPasswordChecker()]);

    [Theory]
    [InlineData("passwordpassword")]
    [InlineData("qwertyuiop123")]
    [InlineData("1q2w3e4r5t6y")]
    [InlineData("111111111111")]
    [InlineData("PASSWORDPASSWORD")]
    public async Task CheckAsync_RejectsCommonPasswords(string password)
    {
        var rejection = await _checker.CheckAsync(password, CancellationToken.None);

        Assert.NotNull(rejection);
        Assert.False(string.IsNullOrWhiteSpace(rejection.Reason));
    }

    [Fact]
    public async Task CheckAsync_AcceptsUniquePassword()
    {
        var rejection = await _checker.CheckAsync("ТёмныйЛес2026!Pr7$kLm9", CancellationToken.None);

        Assert.Null(rejection);
    }
}
