using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class OpenApiIntegrationTests
{
    private AppWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new AppWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [TestMethod]
    public async Task GetOpenApiDocument_ReturnsValidJson()
    {
        var response = await _client.GetAsync("/api/openapi/v1.json");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var content = await response.Content.ReadAsStringAsync();
        Assert.IsFalse(string.IsNullOrWhiteSpace(content));
        StringAssert.Contains(content, "Coach");
        StringAssert.Contains(content, "/habits");
        StringAssert.Contains(content, "/goals");
        StringAssert.Contains(content, "/today");
        StringAssert.Contains(content, "/auth");
        StringAssert.Contains(content, "/account");
        StringAssert.Contains(content, "securitySchemes");
        StringAssert.Contains(content, "Bearer");
    }

    [TestMethod]
    public async Task OpenApiAndScalar_InProductionEnvironment_ReturnNotFoundWithoutSpaFallback()
    {
        var tempWebRoot = Path.Combine(
            Path.GetTempPath(),
            "App_ProdOpenApi_" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(tempWebRoot);
        await File.WriteAllTextAsync(
            Path.Combine(tempWebRoot, "index.html"),
            "<!doctype html><html><body>SPA</body></html>"
        );

        try
        {
            using var prodFactory = _factory.WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.UseWebRoot(tempWebRoot);
                builder.UseSetting(
                    "Authentication:Jwt:Secret",
                    "K9vP2mX8qR4tW7zN1bC5fJ0hL3yD6gS9uA4eM8rT2wQ="
                );
            });
            using var prodClient = prodFactory.CreateClient();

            var openApiResponse = await prodClient.GetAsync("/api/openapi/v1.json");
            Assert.AreEqual(HttpStatusCode.NotFound, openApiResponse.StatusCode);

            var scalarResponse = await prodClient.GetAsync("/api/scalar");
            Assert.AreEqual(HttpStatusCode.NotFound, scalarResponse.StatusCode);
        }
        finally
        {
            if (Directory.Exists(tempWebRoot))
            {
                Directory.Delete(tempWebRoot, recursive: true);
            }
        }
    }

    [TestMethod]
    public async Task ScalarUi_WhenExplicitlyEnabled_DoesNotLeakOidcClientSecret()
    {
        const string secretSentinel = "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";
        using var enabledFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting(
                "Authentication:Jwt:Secret",
                "K9vP2mX8qR4tW7zN1bC5fJ0hL3yD6gS9uA4eM8rT2wQ="
            );
            builder.UseSetting("OpenApi:Enabled", "true");
            builder.UseSetting("Authentication:Oidc:Enabled", "true");
            builder.UseSetting("Authentication:Oidc:ClientId", "public-client-id");
            builder.UseSetting("Authentication:Oidc:ClientSecret", secretSentinel);
            builder.UseSetting(
                "Authentication:Oidc:AuthorizationEndpoint",
                "https://idp.example.com/auth"
            );
            builder.UseSetting(
                "Authentication:Oidc:TokenEndpoint",
                "https://idp.example.com/token"
            );
        });
        using var client = enabledFactory.CreateClient();

        var openApiResponse = await client.GetAsync("/api/openapi/v1.json");
        Assert.AreEqual(HttpStatusCode.OK, openApiResponse.StatusCode);

        var scalarResponse = await client.GetAsync("/api/scalar");
        Assert.AreEqual(HttpStatusCode.OK, scalarResponse.StatusCode);

        var scalarHtml = await scalarResponse.Content.ReadAsStringAsync();
        Assert.IsFalse(
            scalarHtml.Contains(secretSentinel, StringComparison.Ordinal),
            "Scalar HTML must never embed the confidential OIDC client secret."
        );
    }

    [TestMethod]
    public void ProductionStartup_WithPlaceholderJwtSecret_ThrowsInvalidOperationException()
    {
        using var unsafeFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting(
                "Authentication:Jwt:Secret",
                "Coach_Default_Production_Secret_Must_Be_Overridden_Via_Env_Var!#$"
            );
        });

        Assert.Throws<InvalidOperationException>(() =>
        {
            using var _ = unsafeFactory.CreateClient();
        });
    }
}
