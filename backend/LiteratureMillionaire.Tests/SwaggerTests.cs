using System.Net;
using System.Text.Json;
using LiteratureMillionaire.API.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LiteratureMillionaire.Tests;

public class SwaggerTests
{
    [Fact]
    public async Task Swagger_ui_and_openapi_json_are_served_in_development()
    {
        await using var factory = new DevelopmentSwaggerFactory();
        using var client = factory.CreateClient();

        using var uiResponse = await client.GetAsync("/swagger/index.html");
        var uiBody = await uiResponse.Content.ReadAsStringAsync();
        Assert.True(uiResponse.StatusCode == HttpStatusCode.OK,
            $"UI returned {(int)uiResponse.StatusCode}: {uiBody}");

        using var jsonResponse = await client.GetAsync("/swagger/v1/swagger.json");
        var jsonBody = await jsonResponse.Content.ReadAsStringAsync();
        Assert.True(jsonResponse.StatusCode == HttpStatusCode.OK,
            $"JSON returned {(int)jsonResponse.StatusCode}: {jsonBody}");

        using var doc = JsonDocument.Parse(jsonBody);
        var paths = doc.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/admin/questions/import", out _));
        Assert.True(paths.TryGetProperty("/api/admin/uploads", out _));
    }

    private sealed class DevelopmentSwaggerFactory : WebApplicationFactory<Program>, IAsyncDisposable
    {
        private readonly SqliteConnection _connection = new("DataSource=:memory:");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            _connection.Open();
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
                services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
            });
        }

        public new async ValueTask DisposeAsync()
        {
            Dispose();
            await _connection.DisposeAsync();
        }
    }
}
