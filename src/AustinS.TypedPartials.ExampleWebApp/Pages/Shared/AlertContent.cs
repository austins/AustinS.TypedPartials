namespace AustinS.TypedPartials.ExampleWebApp.Pages.Shared;

internal union AlertContent(string, ValidationAlert);

internal sealed record ValidationAlert;
