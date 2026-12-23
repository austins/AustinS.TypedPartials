using TUnit.AspNetCore;

namespace AustinS.TypedPartials.Tests.Integration;

internal sealed class RenderingTests : WebApplicationTest<ExampleWebAppFactory, Program>
{
    [Test]
    public async Task Render_AlertsAndModelLessPartials_PreservesValidationAndLinks(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Factory.CreateClient();

        // Act
        var html = await client.GetStringAsync(new Uri("/", UriKind.Relative), cancellationToken);

        // Assert
        await Assert.That(html).Contains("<p>Hello from Razor Pages</p>");
        await Assert.That(html).Contains("<li>Example validation message</li>");
        await Assert.That(html).Contains("<a href=\"/example\">Controller</a>");
        await Assert.That(html).Contains("<footer>Admin area</footer>");
    }

    [Test]
    [Arguments("/?handler=Alert", "Hello from a page handler")]
    [Arguments("/example", "Hello from MVC")]
    public async Task Render_PartialResult_ReturnsOnlyRequestedFragment(
        string url,
        string message,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Factory.CreateClient();

        // Act
        var html = await client.GetStringAsync(new Uri(url, UriKind.Relative), cancellationToken);

        // Assert
        await Assert.That(html.Trim()).IsEqualTo($"<p>{message}</p>");
    }

    [Test]
    public async Task Render_Books_RendersTypedAndNullableValues(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Factory.CreateClient();

        // Act
        var html = await client.GetStringAsync(new Uri("/books", UriKind.Relative), cancellationToken);

        // Assert
        await Assert.That(html).Contains("<h2>Development</h2>");
        await Assert.That(html).Contains("<h3>Razor &amp; C#</h3>");
        await Assert.That(html).Contains("<p>Second edition</p>");
        await Assert.That(html).Contains("<p>Format: Print</p>");
        await Assert.That(html).Contains("<p>240 pages</p>");
        await Assert.That(html).Contains("<p>Keywords: Razor, MVC</p>");
        await Assert.That(html).Contains("<p>Unpaginated</p>");
        await Assert.That(html).Contains("<p>Rating: 4 / 5</p>");
        await Assert.That(html).Contains("<p>C#: 2</p>");
        await Assert.That(html).Contains("<footer>Development: Local catalog (2 books)</footer>");
        await Assert.That(html).Contains("<p>Source: Local catalog</p>");
        await Assert.That(html).Contains("<p>Catalog ID: 42</p>");
    }
}

internal sealed class ExampleWebAppFactory : TestWebApplicationFactory<Program>;
