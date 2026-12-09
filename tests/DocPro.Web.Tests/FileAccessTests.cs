using System.Security.Claims;
using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using NSubstitute;

namespace DocPro.Web.Tests;

/// <summary>
/// Spec §5.3: <c>/files/{id}</c> has no project in its URL, so the file decides — and the user must
/// be allowed into that project before a byte is read, or the answer is the same 404 as a missing file.
/// </summary>
public sealed class FileAccessTests
{
    private static readonly ClaimsPrincipal User = new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "cat")], "test"));

    private readonly IDocumentService _documents = Substitute.For<IDocumentService>();
    private readonly IProjectAccess _access = Substitute.For<IProjectAccess>();
    private readonly IProjectContext _projectContext = Substitute.For<IProjectContext>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DocumentFile File(int id) => new()
    {
        Id = id,
        DocumentId = 1,
        StorageProvider = "LocalDisk",
        RelativePath = "2026/1.jpg",
        FileName = "1.jpg",
        MimeType = "image/jpeg",
    };

    [Fact]
    public async Task A_file_in_a_project_the_user_cannot_open_is_not_found()
    {
        _documents.FindFileAcrossProjectsAsync(5, Arg.Any<CancellationToken>()).Returns(new ProjectFile(File(5), 9));
        _access.CanAccessAsync(User, 9, Arg.Any<CancellationToken>()).Returns(false);

        var file = await ProjectFileAccess.FindServableAsync(5, User, _documents, _access, _projectContext, Ct);

        Assert.Null(file);
        _projectContext.DidNotReceive().Set(Arg.Any<int>());
    }

    [Fact]
    public async Task A_file_in_an_accessible_project_switches_the_request_to_that_project()
    {
        _documents.FindFileAcrossProjectsAsync(5, Arg.Any<CancellationToken>()).Returns(new ProjectFile(File(5), 9));
        _access.CanAccessAsync(User, 9, Arg.Any<CancellationToken>()).Returns(true);

        var file = await ProjectFileAccess.FindServableAsync(5, User, _documents, _access, _projectContext, Ct);

        Assert.Equal(5, file?.Id);
        _projectContext.Received(1).Set(9);
    }

    [Fact]
    public async Task A_missing_file_is_not_found_without_asking_about_access()
    {
        _documents.FindFileAcrossProjectsAsync(5, Arg.Any<CancellationToken>()).Returns((ProjectFile?)null);

        Assert.Null(await ProjectFileAccess.FindServableAsync(5, User, _documents, _access, _projectContext, Ct));
        await _access.DidNotReceive().CanAccessAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }
}
