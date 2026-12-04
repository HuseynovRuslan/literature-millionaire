using LiteratureMillionaire.API.Dtos;

namespace LiteratureMillionaire.API.Services;

public interface IBookService
{
    /// <summary>All books (active and inactive), ordered by title, for admin pickers.</summary>
    Task<IReadOnlyList<BookListItemDto>> GetAllAsync(CancellationToken ct = default);

    /// <summary>Active books with cover art and synopsis for the reader catalogue.</summary>
    Task<IReadOnlyList<BookCatalogItemDto>> GetActiveCatalogAsync(CancellationToken ct = default);
}
