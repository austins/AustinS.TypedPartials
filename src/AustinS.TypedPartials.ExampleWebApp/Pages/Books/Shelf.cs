namespace AustinS.TypedPartials.ExampleWebApp.Pages.Books;

internal sealed record Shelf<T>(string Title, IReadOnlyList<T> Items);

internal sealed record Book(string Title, string? Subtitle, BookFormat Format, int? Pages, string[] Keywords);
