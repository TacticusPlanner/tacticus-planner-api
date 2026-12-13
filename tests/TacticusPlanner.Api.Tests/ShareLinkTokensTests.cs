using System.Net;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using TacticusPlanner.Api.Features.ShareLinks;
using TacticusPlanner.Domain.ShareLinks;

namespace TacticusPlanner.Api.Tests;

/// <summary><c>share-links</c>: token shape and hash, kind route segments, and the client IP the public read limit
/// counts by.</summary>
public sealed class ShareLinkTokensTests
{
    [Fact]
    public void AMintedTokenIs22Base64UrlCharactersAndWellFormed()
    {
        var tokens = Enumerable.Range(0, 200).Select(_ => ShareLinkTokens.Mint()).ToList();

        Assert.All(tokens, token =>
        {
            Assert.Equal(ShareLinkTokens.Length, token.Length);
            Assert.True(ShareLinkTokens.IsWellFormed(token), token);
        });
        Assert.Equal(tokens.Count, tokens.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAA")] // 21 characters
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAA")] // 23 characters
    [InlineData("AAAAAAAAAAAAAAAAAAAA+/")] // base64, not base64url
    [InlineData("AAAAAAAAAAAAAAAAAAAA==")] // padded
    [InlineData("AAAAAAAAAAAAAAAAAAAAA.")]
    public void AMalformedTokenIsRejected(string? token) => Assert.False(ShareLinkTokens.IsWellFormed(token));

    [Fact]
    public void TheHashIsTheTokensSha256()
    {
        // SHA-256("abc").
        Assert.Equal(
            Convert.FromHexString("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"),
            ShareLinkTokenHash.Of("abc").Value);
        Assert.Equal(ShareLinkTokenHash.Of("abc"), ShareLinkTokenHash.Of("abc"));
        Assert.NotEqual(ShareLinkTokenHash.Of("abc"), ShareLinkTokenHash.Of("abd"));
    }

    [Fact]
    public void AHashMustBe32Bytes() =>
        Assert.Throws<ArgumentException>(() => ShareLinkTokenHash.From(new byte[31]));

    [Fact]
    public void IssuingSetsTheTokenItsHashAndTheIssueTimeTogether()
    {
        var link = new ShareLink();
        var now = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

        link.Issue("abc", now);

        Assert.Equal("abc", link.Token);
        Assert.Equal(ShareLinkTokenHash.Of("abc"), link.TokenHash);
        Assert.Equal(now, link.IssuedAt);
    }

    [Theory]
    [InlineData("roster", ShareLinkKind.Roster)]
    [InlineData("Roster", null)]
    [InlineData("rosters", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void KindsAreNamedByTheirRouteSegment(string? segment, ShareLinkKind? kind) =>
        Assert.Equal(kind, ShareLinkKinds.FromSegment(segment));

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("198.51.100.1, 203.0.113.7", "203.0.113.7")]
    [InlineData("198.51.100.1,203.0.113.7:51234", "203.0.113.7")]
    [InlineData("[2001:db8::1]:443", "2001:db8::1")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData(" , ", null)]
    public void TheClientIpIsTheRightmostForwardedForEntry(string header, string? expected) =>
        Assert.Equal(expected, PublicShareReads.RightmostForwardedFor(new StringValues(header)));

    [Fact]
    public void TheLastForwardedForHeaderWins() =>
        Assert.Equal("203.0.113.7", PublicShareReads.RightmostForwardedFor(new StringValues(["198.51.100.1", "203.0.113.7"])));

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2::/64")]
    public void AClientIsAnIpv4AddressOrAnIpv6Slash64(string address, string expected) =>
        Assert.Equal(expected, PublicShareReadLimiter.ClientKey(IPAddress.Parse(address)));

    [Fact]
    public void TheLimitIsPerClientAndSaysWhenToRetry()
    {
        using var limiter = new PublicShareReadLimiter(Options.Create(new ShareLinkOptions { PublicReadsPerMinute = 2 }));
        var host = PublicShareReadLimiter.ClientKey(IPAddress.Parse("2001:db8:1:2::1"));
        var sameHost = PublicShareReadLimiter.ClientKey(IPAddress.Parse("2001:db8:1:2::ffff"));

        Assert.Null(limiter.TryAcquire(host));
        Assert.Null(limiter.TryAcquire(sameHost));
        Assert.InRange(limiter.TryAcquire(host) ?? 0, 1, 60);
        Assert.Null(limiter.TryAcquire("198.51.100.9"));
    }
}
