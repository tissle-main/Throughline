namespace Throughline.GitHub;

public sealed record GitHubUser(string Login, string? Name);

/// <summary>A repository the signed-in person can open through the app; <see cref="CanPush"/> — they may create a branch in it.</summary>
public sealed record GitHubRepository(string FullName, string DefaultBranch, bool CanPush);

/// <summary>A file of a document: its path in the document folder and its text.</summary>
public sealed record DocumentFile(string Path, string Text);

/// <summary>A file to write (<see cref="Text"/>) or to delete (null), by its path in the document folder.</summary>
public sealed record FileChange(string Path, string? Text);

/// <summary>A document read from a branch: where it lies and the commit it was read at, so the changes are proposed against that commit.</summary>
/// <param name="Folder">The folder of the document in the repository, "" for the root.</param>
public sealed record RepositoryDocument(string Repository, string Branch, string Commit, string Folder, IReadOnlyList<DocumentFile> Files)
{
    /// <summary>The path of a document file in the repository.</summary>
    public string PathOf(string file) => Folder.Length == 0 ? file : $"{Folder}/{file}";
}

/// <summary>A pull request proposed from the site: its branch and the last commit written to it.</summary>
public sealed record Proposal(int Number, string Url, string Branch, string Commit);

/// <summary>GitHub refused a request; the message is for people.</summary>
public sealed class GitHubException(string message, int status = 0) : Exception(message)
{
    public int Status { get; } = status;
}
