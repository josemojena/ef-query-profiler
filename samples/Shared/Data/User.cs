namespace Samples.Shared.Data;

public sealed class User
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public List<Post> Posts { get; } = [];
}
