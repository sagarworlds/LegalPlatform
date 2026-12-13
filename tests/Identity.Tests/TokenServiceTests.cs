using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using IdentityService.Domain;
using IdentityService.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Xunit;

namespace Identity.Tests;

public class TokenServiceTests
{
    private const string TestSecret = "super_secret_key_which_is_at_least_32_characters_long_for_security";
    private const string TestIssuer = "LegalPlatform.Identity";
    private const string TestAudience = "LegalPlatform.Clients";

    private readonly Mock<IConfiguration> _configMock;
    private readonly TokenService _tokenService;

    public TokenServiceTests()
    {
        _configMock = new Mock<IConfiguration>();

        _configMock.Setup(c => c["JwtSettings:Secret"]).Returns(TestSecret);
        _configMock.Setup(c => c["JwtSettings:ExpiryInMinutes"]).Returns("60");
        _configMock.Setup(c => c["JwtSettings:Issuer"]).Returns(TestIssuer);
        _configMock.Setup(c => c["JwtSettings:Audience"]).Returns(TestAudience);

        _tokenService = new TokenService(_configMock.Object);
    }

    [Fact]
    public void GenerateAccessToken_ShouldReturnValidJwtToken()
    {
        // Arrange
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "attorney@firm.com",
            UserName = "attorney@firm.com",
            FirstName = "Jane",
            LastName = "Doe",
            OrganizationId = Guid.NewGuid()
        };
        var roles = new List<string> { "Attorney" };

        // Act
        var token = _tokenService.GenerateAccessToken(user, roles);

        // Assert
        token.Should().NotBeNullOrEmpty();
        var handler = new JwtSecurityTokenHandler();
        var jwtToken = handler.ReadJwtToken(token);

        jwtToken.Issuer.Should().Be(TestIssuer);
        jwtToken.Audiences.Should().Contain(TestAudience);
        jwtToken.Claims.Should().Contain(c => c.Type == "nameid" && c.Value == user.Id.ToString());
        jwtToken.Claims.Should().Contain(c => c.Type == "email" && c.Value == user.Email);
        jwtToken.Claims.Should().Contain(c => c.Type == "role" && c.Value == "Attorney");
        jwtToken.Claims.Should().Contain(c => c.Type == "organizationId" && c.Value == user.OrganizationId.ToString());
    }

    [Fact]
    public void GenerateRefreshToken_ShouldReturnUnique64ByteBase64Tokens()
    {
        var token1 = _tokenService.GenerateRefreshToken();
        var token2 = _tokenService.GenerateRefreshToken();

        token1.Should().NotBeNullOrEmpty();
        token2.Should().NotBeNullOrEmpty();
        token1.Should().NotBe(token2);

        Convert.FromBase64String(token1).Length.Should().Be(64);
        Convert.FromBase64String(token2).Length.Should().Be(64);
    }

    [Fact]
    public void GetPrincipalFromExpiredToken_ShouldSucceed_ForExpiredHmacSha256Token()
    {
        var userId = Guid.NewGuid().ToString();
        var expiredToken = CreateSignedToken(
            TestSecret,
            SecurityAlgorithms.HmacSha256,
            expires: DateTime.UtcNow.AddHours(-1),
            userId: userId,
            email: "attorney@firm.com");

        var principal = _tokenService.GetPrincipalFromExpiredToken(expiredToken);

        principal.Should().NotBeNull();
        principal.FindFirstValue(ClaimTypes.NameIdentifier).Should().Be(userId);
        principal.FindFirstValue(ClaimTypes.Email).Should().Be("attorney@firm.com");
    }

    [Fact]
    public void GetPrincipalFromExpiredToken_ShouldThrowSecurityTokenException_ForTamperedToken()
    {
        var validToken = CreateSignedToken(
            TestSecret,
            SecurityAlgorithms.HmacSha256,
            expires: DateTime.UtcNow.AddMinutes(-5),
            userId: Guid.NewGuid().ToString(),
            email: "attorney@firm.com");

        var parts = validToken.Split('.');
        var tamperedSig = parts[2][0] == 'a' ? "b" + parts[2][1..] : "a" + parts[2][1..];
        var tamperedToken = $"{parts[0]}.{parts[1]}.{tamperedSig}";

        Action act = () => _tokenService.GetPrincipalFromExpiredToken(tamperedToken);

        act.Should().Throw<SecurityTokenException>();
    }

    [Fact]
    public void GetPrincipalFromExpiredToken_ShouldThrowSecurityTokenException_ForWrongAlgorithm()
    {
        var wrongAlgToken = CreateSignedToken(
            TestSecret,
            SecurityAlgorithms.HmacSha512,
            expires: DateTime.UtcNow.AddMinutes(-5),
            userId: Guid.NewGuid().ToString(),
            email: "attorney@firm.com");

        Action act = () => _tokenService.GetPrincipalFromExpiredToken(wrongAlgToken);

        act.Should().Throw<SecurityTokenException>()
            .WithMessage("*algorithm*");
    }

    private static string CreateSignedToken(
        string secret,
        string algorithm,
        DateTime expires,
        string userId,
        string email)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var credentials = new SigningCredentials(key, algorithm);
        var token = new JwtSecurityToken(
            issuer: TestIssuer,
            audience: TestAudience,
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, userId),
                new Claim(ClaimTypes.Email, email)
            ],
            notBefore: expires.AddHours(-1),
            expires: expires,
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
