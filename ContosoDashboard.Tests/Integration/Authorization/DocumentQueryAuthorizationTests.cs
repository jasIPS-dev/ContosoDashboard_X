using ContosoDashboard.Models;
using ContosoDashboard.Services;
using ContosoDashboard.Tests.Integration.Services;

namespace ContosoDashboard.Tests.Integration.Authorization;

public sealed class DocumentQueryAuthorizationTests
{
    [Fact]
    public async Task Mine_ReturnsOnlyDocumentsOwnedByCurrentUser()
    {
        await using var fixture = await QueryFixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var service = QueryFixture.CreateService(context, 4, UserRole.Employee, "Engineering");

        var results = await service.SearchAsync(
            new DocumentQuery { View = DocumentView.Mine },
            TestContext.Current.CancellationToken);

        Assert.Equal(
            ["Owner Personal", "Owner Project", "Quarterly Plan"],
            results.Select(result => result.Title).Order());
    }

    [Fact]
    public async Task Project_ReturnsMembershipAndManagerDocumentsButNotUnrelatedProjects()
    {
        await using var fixture = await QueryFixture.CreateAsync();
        await using var memberContext = fixture.CreateContext();
        var memberService = QueryFixture.CreateService(memberContext, 4, UserRole.Employee, "Engineering");

        var memberResults = await memberService.SearchAsync(
            new DocumentQuery { View = DocumentView.Project },
            TestContext.Current.CancellationToken);

        Assert.Contains(memberResults, result => result.Title == "Manager Project");
        Assert.DoesNotContain(memberResults, result => result.Title == "Unrelated Project");

        await using var managerContext = fixture.CreateContext();
        var managerService = QueryFixture.CreateService(managerContext, 2, UserRole.ProjectManager, "Engineering");
        var managerResults = await managerService.SearchAsync(
            new DocumentQuery { View = DocumentView.Project },
            TestContext.Current.CancellationToken);

        Assert.Contains(managerResults, result => result.Title == "Owner Project");
        Assert.Contains(managerResults, result => result.Title == "Manager Project");
        Assert.DoesNotContain(managerResults, result => result.Title == "Unrelated Project");
    }

    [Fact]
    public async Task Shared_ReturnsDirectAndCurrentDepartmentSharesOnly()
    {
        await using var fixture = await QueryFixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var service = QueryFixture.CreateService(context, 4, UserRole.Employee, "Engineering");

        var results = await service.SearchAsync(
            new DocumentQuery { View = DocumentView.Shared },
            TestContext.Current.CancellationToken);

        Assert.Contains(results, result => result.Title == "Direct Share");
        Assert.Contains(results, result => result.Title == "Department Share");
        Assert.DoesNotContain(results, result => result.Title == "Other Department Share");
        Assert.All(results, result =>
        {
            Assert.False(result.CanEditMetadata);
            Assert.False(result.CanDelete);
            Assert.False(result.CanShare);
        });
    }

    [Fact]
    public async Task TeamLead_SeesDocumentsUploadedByUsersInOwnDepartment()
    {
        await using var fixture = await QueryFixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var service = QueryFixture.CreateService(context, 3, UserRole.TeamLead, "Engineering");

        var results = await service.SearchAsync(
            new DocumentQuery { View = DocumentView.Project },
            TestContext.Current.CancellationToken);

        var teamDocument = Assert.Single(results, result => result.Title == "Owner Project");
        Assert.True(teamDocument.CanEditMetadata);
        Assert.False(teamDocument.CanReplace);
        Assert.False(teamDocument.CanDelete);
        Assert.DoesNotContain(results, result => result.Title == "Unrelated Project");
    }

    [Fact]
    public async Task Administrator_SeesAllProjectDocuments()
    {
        await using var fixture = await QueryFixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var service = QueryFixture.CreateService(context, 1, UserRole.Administrator, "IT");

        var results = await service.SearchAsync(
            new DocumentQuery { View = DocumentView.Project },
            TestContext.Current.CancellationToken);

        Assert.Contains(results, result => result.Title == "Owner Project");
        Assert.Contains(results, result => result.Title == "Unrelated Project");
    }
}