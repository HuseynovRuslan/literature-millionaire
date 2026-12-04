namespace LiteratureMillionaire.API.Dtos;

/// <summary>Public active book entry for the reading shelf in the mobile and web apps.</summary>
public sealed record BookCatalogItemDto(
    int Id,
    string Title,
    string Author,
    string Description,
    string CoverImageUrl);
