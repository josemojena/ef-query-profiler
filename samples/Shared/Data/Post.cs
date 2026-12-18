namespace Samples.Shared.Data;

public sealed class Post
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public int AuthorId { get; set; }
    public User Author { get; set; } = null!;
}
