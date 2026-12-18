namespace Samples.Shared.Lab;

public sealed record UserWithPosts(int Id, string Name, IReadOnlyList<string> Posts);
