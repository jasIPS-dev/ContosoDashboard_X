using ContosoDashboard.Data;
using ContosoDashboard.Models;
using Microsoft.EntityFrameworkCore;

namespace ContosoDashboard.Tests.Integration;

public sealed class DocumentDatabaseFixture : IAsyncDisposable
{
    private readonly string _databaseName = $"ContosoDashboardTests_{Guid.NewGuid():N}";

    public string ConnectionString =>
        $"Server=(localdb)\\mssqllocaldb;Database={_databaseName};Trusted_Connection=True;MultipleActiveResultSets=true";

    public ApplicationDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(ConnectionString)
            .Options;
        return new ApplicationDbContext(options);
    }

    public async Task InitializeAsync()
    {
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await using var context = CreateContext();
        await context.Database.EnsureDeletedAsync();
    }
}

public static class DocumentTestData
{
    public static User CreateUser(
        int userId,
        UserRole role = UserRole.Employee,
        string department = "Engineering") => new()
    {
        UserId = userId,
        Email = $"user{userId}@contoso.test",
        DisplayName = $"Test User {userId}",
        Department = department,
        Role = role,
        JobTitle = role.ToString()
    };

    public static Project CreateProject(int projectId, int managerUserId) => new()
    {
        ProjectId = projectId,
        Name = $"Test Project {projectId}",
        ProjectManagerId = managerUserId,
        Status = ProjectStatus.Active
    };
}